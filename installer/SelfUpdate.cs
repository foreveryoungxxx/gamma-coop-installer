using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace GammaCoop
{
    // the host's / solo player's own update: the app files come from the public GitHub repo (branch main), not from a build file.
    // Check() reads installer\version.txt from raw.githubusercontent.com; Apply() downloads the repo zip and swaps the app files with Coop.UpdateApp
    // (same replace rules, same exe rebuild). A friend must not use it: friends update from the host's build so that versions match.
    public static class SelfUpdate
    {
        public const string VersionUrl = "https://raw.githubusercontent.com/foreveryoungxxx/gamma-coop-installer/main/installer/version.txt";
        public const string ZipUrl = "https://codeload.github.com/foreveryoungxxx/gamma-coop-installer/zip/refs/heads/main";
        const long MaxZip = 100L * 1024 * 1024;

        public class CheckResult { public string Current = "?", Latest = "", Error = ""; public bool Newer; }
        public class ApplyResult { public bool Ok; public string Message = ""; public string RestartBat = ""; }

        // "Alpha 3" -> (rank 0, 3); "Beta 1" -> (1, 1); "Release"/"1.0" -> rank 2. false = cannot be compared
        public static bool TryParseVersion(string v, out int rank, out int n)
        {
            rank = 0; n = 0;
            if (v == null) return false;
            string[] p = v.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 2) return false;
            string st = p[0].ToLowerInvariant();
            if (st == "alpha") rank = 0; else if (st == "beta") rank = 1; else if (st == "release") rank = 2; else return false;
            return int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out n);
        }

        // true only when both parse and latest is strictly newer
        public static bool IsNewer(string latest, string current)
        {
            int r1, n1, r2, n2;
            if (!TryParseVersion(latest, out r1, out n1) || !TryParseVersion(current, out r2, out n2)) return false;
            return r1 != r2 ? r1 > r2 : n1 > n2;
        }

        // friend = installed from someone else's build and never saved a build here: the UI must offer the host's build, not GitHub
        public static bool ShouldUseHost(string root)
        {
            try
            {
                if (File.Exists(Path.Combine(root, @"GAMMA Coop\last_saved_build.txt"))) return false;
                InstalledInfo ii = Coop.ReadInstalled(root);
                if (ii == null) return false;
                return ii.Source.Length > 0 && !string.Equals(ii.Source, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        public static CheckResult Check(string appDir) { return Check(appDir, VersionUrl); }

        // versionSrc: https URL or a local file path (tests)
        public static CheckResult Check(string appDir, string versionSrc)
        {
            CheckResult r = new CheckResult();
            r.Current = Coop.AppVersion(appDir);
            try
            {
                r.Latest = ReadVersion(versionSrc);
                r.Newer = IsNewer(r.Latest, r.Current);
            }
            catch (Exception e) { r.Error = e.Message; }
            return r;
        }

        static string ReadVersion(string src)
        {
            byte[] b;
            if (IsUrl(src)) b = FetchBytes(src, 8000);
            else b = File.ReadAllBytes(src);
            foreach (string l in Encoding.UTF8.GetString(b).TrimStart('﻿').Replace("\r", "").Split('\n'))
                if (l.Trim().Length > 0) return l.Trim();
            throw new Exception("пустой version.txt");
        }

        static bool IsUrl(string s) { return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase); }

        static HttpWebRequest Req(string url, int timeoutMs)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Timeout = timeoutMs; rq.ReadWriteTimeout = Math.Max(timeoutMs, 15000);
            rq.UserAgent = "GAMMA-Coop/" + Coop.UaVersion();
            return rq;
        }

        static byte[] FetchBytes(string url, int timeoutMs)
        {
            using (WebResponse w = Req(url, timeoutMs).GetResponse())
            using (Stream s = w.GetResponseStream())
            using (MemoryStream m = new MemoryStream())
            {
                byte[] buf = new byte[4096]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > 65536) throw new Exception("version.txt слишком большой"); }
                return m.ToArray();
            }
        }

        // url or local path -> file `dest`; prog(0..1); returns false when cancelled
        static bool Download(string src, string dest, Action<double> prog, Func<bool> cancelled)
        {
            byte[] buf = new byte[81920];
            if (!IsUrl(src))
            {
                File.Copy(src, dest, true);
                if (new FileInfo(dest).Length > MaxZip) throw new Exception("архив больше 100 МБ");
                prog(1); return true;
            }
            using (WebResponse w = Req(src, 15000).GetResponse())
            using (Stream s = w.GetResponseStream())
            using (FileStream o = File.Create(dest))
            {
                long total = w.ContentLength, got = 0; int n;
                if (total > MaxZip) throw new Exception("архив больше 100 МБ");
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (cancelled != null && cancelled()) return false;
                    got += n;
                    if (got > MaxZip) throw new Exception("архив больше 100 МБ");
                    o.Write(buf, 0, n);
                    if (total > 0) prog((double)got / total);
                }
            }
            return true;
        }

        public static ApplyResult Apply(string appDir, string root, Action<string, double> prog, Func<bool> cancelled)
        {
            return Apply(appDir, root, prog, cancelled, ZipUrl, VersionUrl, Process.GetCurrentProcess().Id);
        }

        // zipSrc / versionSrc: https URL or local path (tests); waitPid: the process the restart .bat waits for
        public static ApplyResult Apply(string appDir, string root, Action<string, double> prog, Func<bool> cancelled, string zipSrc, string versionSrc, int waitPid)
        {
            ApplyResult res = new ApplyResult();
            if (prog == null) prog = delegate (string a, double b) { };
            string coop = Path.Combine(root, "GAMMA Coop");
            string incoming = Path.Combine(coop, "incoming");
            string part = Path.Combine(incoming, "selfupdate.zip.part"), zip = Path.Combine(incoming, "selfupdate.zip");
            string tmp = Path.Combine(coop, "app_self_" + Guid.NewGuid().ToString("N"));
            Action<string> log = delegate (string s) { try { Directory.CreateDirectory(Path.Combine(appDir, "logs")); File.AppendAllText(Path.Combine(appDir, @"logs\selfupdate.log"), DateTime.Now.ToString("s") + " " + s + "\r\n", new UTF8Encoding(false)); } catch (Exception) { } };
            try
            {
                prog("Проверяю версию на GitHub", 0);
                string latest = ReadVersion(versionSrc);
                Safety.GuardWrite(root, part);
                Directory.CreateDirectory(incoming);
                if (File.Exists(part)) File.Delete(part);
                prog("Скачиваю обновление", 0.02);
                if (!Download(zipSrc, part, delegate (double f) { prog("Скачиваю обновление", 0.02 + 0.6 * f); }, cancelled))
                {
                    try { File.Delete(part); } catch (Exception) { }
                    res.Message = "Отменено"; return res;
                }
                if (File.Exists(zip)) File.Delete(zip);
                File.Move(part, zip);

                prog("Проверяю архив", 0.63);
                string top = null;
                using (ZipArchive z = ZipFile.OpenRead(zip))
                {
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        if (n.StartsWith("/") || n.IndexOf(':') >= 0 || Array.IndexOf(n.Split('/'), "..") >= 0) throw new Exception("в архиве недопустимый путь: " + e.FullName);
                        int sl = n.IndexOf('/');
                        string t = sl > 0 ? n.Substring(0, sl + 1) : "";
                        if (t.Length == 0) throw new Exception("в архиве файл вне папки репозитория: " + e.FullName);
                        if (top == null) top = t; else if (top != t) throw new Exception("в архиве несколько корневых папок");
                    }
                    if (top == null) throw new Exception("пустой архив");
                    ZipArchiveEntry ve = z.GetEntry(top + "installer/version.txt");
                    if (ve == null || z.GetEntry(top + "installer/gamma_coop.ps1") == null) throw new Exception("в архиве нет installer\\version.txt или gamma_coop.ps1");
                    string zv;
                    using (StreamReader sr = new StreamReader(ve.Open(), Encoding.UTF8)) zv = sr.ReadToEnd();
                    zv = zv.TrimStart('﻿').Replace("\r", "").Trim();
                    if (zv != latest) throw new Exception("версия в архиве (" + zv + ") не совпала с последней (" + latest + ")");

                    // the repo layout -> the app layout (installer\*, the .bat files and README.txt beside it) in a temp folder
                    prog("Распаковываю", 0.68);
                    Directory.CreateDirectory(tmp);
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string rel = e.FullName.Replace('\\', '/').Substring(top.Length);
                        if (rel.Length == 0 || rel.EndsWith("/")) continue;
                        bool inInst = rel.StartsWith("installer/", StringComparison.OrdinalIgnoreCase);
                        bool beside = rel.IndexOf('/') < 0 && (rel.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || string.Equals(rel, "README.txt", StringComparison.OrdinalIgnoreCase));
                        if (!inInst && !beside) continue;
                        string dest = Path.GetFullPath(Path.Combine(tmp, rel.Replace('/', '\\')));
                        if (!dest.StartsWith(tmp + "\\", StringComparison.OrdinalIgnoreCase)) throw new Exception("в архиве недопустимый путь: " + e.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using (Stream s = e.Open()) using (FileStream o = File.Create(dest)) s.CopyTo(o);
                    }
                }
                if (cancelled != null && cancelled()) { res.Message = "Отменено"; return res; }

                // a build-file-shaped zip (manifest.json with appHash + app/…), so Coop.UpdateApp does the swap and the exe rebuild
                prog("Заменяю файлы приложения", 0.75);
                string newInst = Path.Combine(tmp, "installer");
                string hash = Coop.AppHash(newInst);
                string bz = Path.Combine(tmp, "selfupdate_build.zip");
                using (ZipArchive o = ZipFile.Open(bz, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry me = o.CreateEntry("manifest.json");
                    using (StreamWriter w = new StreamWriter(me.Open(), new UTF8Encoding(false))) w.Write("{\"appHash\":\"" + hash + "\"}");
                    foreach (string[] f in Coop.AppFiles(newInst)) o.CreateEntryFromFile(f[0], "app/" + f[1].Replace('\\', '/'));
                }
                int r = Coop.UpdateApp(bz, appDir, root, Path.Combine(root, "GAMMA Coop.exe"), 10, log);
                if (r == -1) { res.Message = "Обновление не удалось (старое приложение осталось, подробности в logs\\selfupdate.log)"; return res; }
                if (r == 0) { res.Message = "Нечего обновлять: файлы уже совпадают (или это копия разработчика вне GAMMA Coop\\app)"; return res; }
                res.Ok = true;
                res.Message = r == 1 ? "Обновлено до " + latest : "Файлы обновлены до " + latest + ", но GAMMA Coop.exe занят — он обновится при следующем запуске";
                res.RestartBat = WriteRestartBat(appDir, waitPid);
                prog("Готово", 1);
                return res;
            }
            catch (Exception e)
            {
                log("selfupdate: " + e);
                res.Ok = false; res.Message = "Не удалось обновить: " + e.Message;
                return res;
            }
            finally
            {
                try { if (File.Exists(part)) File.Delete(part); } catch (Exception) { }
                try { if (Directory.Exists(tmp)) Safety.DeleteDir(root, tmp); } catch (Exception) { }
            }
        }

        // waits until process waitPid is gone, then starts the app's "GAMMA Coop.bat" (it lies beside installer\)
        static string WriteRestartBat(string appDir, int waitPid)
        {
            string bat = Path.Combine(Path.GetTempPath(), "gc_restart_" + Guid.NewGuid().ToString("N") + ".bat");
            string start = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(appDir).TrimEnd('\\')), "GAMMA Coop.bat");
            string pid = waitPid.ToString(CultureInfo.InvariantCulture);
            string txt = "@echo off\r\nchcp 65001 >nul\r\n:wait\r\ntasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul\r\nif not errorlevel 1 (\r\n  ping -n 2 127.0.0.1 >nul\r\n  goto wait\r\n)\r\nstart \"\" \"" + start + "\"\r\n(goto) 2>nul & del \"%~f0\"\r\n";
            File.WriteAllText(bat, txt, new UTF8Encoding(false));
            return bat;
        }
    }
}
