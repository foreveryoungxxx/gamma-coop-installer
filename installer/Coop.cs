using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    public class PackInfo
    {
        public string Path, Build, Xrrazom, Created, Where = "";
        public string AppVersion = "";   // the host's installer version (manifest appVersion); empty in old builds
        public string BuildId = "", Source = "", Profile = "";
        public int Format = 1;
        public bool HasKeybinds, HasFiles;   // HasFiles: format 3, the build carries the host's file list (files.manifest)
        public long Size;
        public DateTime CreatedUtc, FileTimeUtc;
        public List<string> Mods = new List<string>();
        public Dictionary<string, string> Gamma = new Dictionary<string, string>();
        public string Date { get { return CreatedUtc.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture); } }
        public string When { get { return CreatedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture); } }
    }

    // a build file whose every checksum and path has been verified; nothing on disk has been touched yet
    public class PackPlan
    {
        public PackInfo Info;
        public List<string> Paths = new List<string>(), Shas = new List<string>();
        public List<long> Sizes = new List<long>();
        public Dictionary<string, string> ShaByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public long Total;
        public List<string> Mods = new List<string>();
        public HashSet<string> Omitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // light zip: paths left out of the zip (they must already be on disk, identical)
    }

    // what applying a plan would change (shown before anything is applied)
    public class PackDiff
    {
        public bool Same;
        public string LocalBuildId = "";
        public List<string> Add = new List<string>(), Update = new List<string>(), Keep = new List<string>(), Remove = new List<string>();
        public bool BinChanged, GdChanged;
        public List<string> GammaDiff = new List<string>();   // repos whose commit differs from the sender's
    }

    public class InstalledInfo
    {
        public string BuildId = "", Source = "", Created = "";
        public List<string> Mods = new List<string>();
        public Dictionary<string, string> Gamma = new Dictionary<string, string>();
        public bool HasMods;
        public DateTime AppliedAt = DateTime.MinValue;
    }

    // "build file from the host": building the zip (make_pack.ps1 / [3] Сохранить сборку) and putting it into a game (stage / [2] Загрузить сборку)
    public static partial class Coop
    {
        public const string PackName = "GAMMA_Coop_pack.zip";          // old name, still accepted
        public const string BuildPrefix = "GAMMA_Coop_build_";
        // label written to manifest.json / installed.json / progress.json ("build"); informational only, never compared
        public const string BuildName = "GAMMA Coop";
        public const string XrrazomVer = "1.5";
        public const string GammaVer = "0.9.5";   // the GAMMA modpack version we install (not the installer's)

        // the installer's own version: the single line of installer\version.txt ("Alpha 1"); "?" if it is missing
        public static string AppVersion(string appDir)
        {
            try
            {
                if (appDir == null) return "?";
                string f = System.IO.Path.Combine(appDir, "version.txt");
                if (!File.Exists(f)) return "?";
                foreach (string l in File.ReadAllText(f, Encoding.UTF8).Replace("\r", "").Split('\n'))
                    if (l.Trim().Length > 0) return l.Trim();
            }
            catch (Exception) { }
            return "?";
        }

        public static string CurrentVersion { get { return AppVersion(Finder.AppDir); } }

        // for User-Agent headers: no spaces
        public static string UaVersion() { return CurrentVersion.Replace(" ", ""); }
        public static readonly string[] Repos = { "Stalker_GAMMA", "gamma_large_files_v2", "teivaz_anomaly_gunslinger" };
        // only for old format=1 packs: they have no mod list inside
        public static readonly string[] ModNames = { "xrRazom Co-op", "Faction-Based Voiced Actor", "Discord RPC", "GAMMA Coop - Silent Inspect Voice" };
        public static readonly string[] BinFiles = {
            "AnomalyDX8.exe", "AnomalyDX8AVX.exe", "AnomalyDX9.exe", "AnomalyDX9AVX.exe",
            "AnomalyDX10.exe", "AnomalyDX10AVX.exe", "AnomalyDX11.exe", "AnomalyDX11AVX.exe",
            "GameNetworkingSockets.dll", "steam_api64.dll", "steam_appid.txt" };

        public static string NewBuildName() { return NewBuildName(null); }

        // GAMMA_Coop_build_<profile>_<date>.zip: the profile name makes builds easy to tell apart (the prefix is what finders look for)
        public static string NewBuildName(string profile)
        {
            string tag = "";
            if (!string.IsNullOrEmpty(profile))
            {
                StringBuilder sb = new StringBuilder();
                foreach (char c in profile.Trim()) sb.Append(Array.IndexOf(System.IO.Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
                tag = sb.ToString().Trim('.', ' ');
                if (tag.Length > 60) tag = tag.Substring(0, 60).Trim();
                if (tag.Length > 0) tag += "_";
            }
            return BuildPrefix + tag + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".zip";
        }
        public static string BuildsDir(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\builds"); }
        public static string InstalledJson(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\installed.json"); }

        static string Hex(byte[] b)
        {
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        static string Sha(Stream s)
        {
            using (SHA256 h = SHA256.Create()) return Hex(h.ComputeHash(s));
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object o;
            if (d.TryGetValue(k, out o) && o != null) return o.ToString();
            return "";
        }

        static JavaScriptSerializer Ser()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s;
        }

        static Dictionary<string, object> ReadJson(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                return Ser().DeserializeObject(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (Exception) { return null; }
        }

        static bool ValidName(string n)
        {
            return n != null && n.Length > 0 && n != "." && n != ".." && n.IndexOfAny(new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) < 0;
        }

        // ------------------------------------------------------------ reading a build file
        static Dictionary<string, object> ReadManifest(ZipArchive z)
        {
            ZipArchiveEntry e = z.GetEntry("manifest.json");
            if (e == null) throw new Exception("в файле нет manifest.json");
            string txt;
            using (StreamReader r = new StreamReader(e.Open(), new UTF8Encoding(false), true)) txt = r.ReadToEnd();
            Dictionary<string, object> d = Ser().DeserializeObject(txt) as Dictionary<string, object>;
            if (d == null) throw new Exception("manifest.json повреждён");
            return d;
        }

        static PackInfo InfoFrom(string zipPath, Dictionary<string, object> d)
        {
            PackInfo p = new PackInfo();
            p.Path = zipPath; p.Build = Str(d, "build"); p.Xrrazom = Str(d, "xrrazom"); p.Created = Str(d, "created"); p.AppVersion = Str(d, "appVersion");
            p.HasKeybinds = Str(d, "hasKeybinds").ToLowerInvariant() == "true";
            p.BuildId = Str(d, "buildId"); p.Source = Str(d, "sourceComputer"); p.Profile = Str(d, "profile");
            int.TryParse(Str(d, "format"), NumberStyles.Integer, CultureInfo.InvariantCulture, out p.Format);
            if (p.Format < 1) p.Format = 1;
            try { p.Size = new FileInfo(zipPath).Length; } catch (Exception) { }
            if (!DateTime.TryParse(p.Created, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out p.CreatedUtc))
                p.CreatedUtc = File.GetLastWriteTimeUtc(zipPath);
            IEnumerable ml = d.ContainsKey("mods") ? d["mods"] as IEnumerable : null;
            if (p.Format >= 2 && ml != null) { foreach (object o in ml) if (o != null) p.Mods.Add(o.ToString()); }
            else p.Mods.AddRange(ModNames);
            Dictionary<string, object> gd = d.ContainsKey("gamma") ? d["gamma"] as Dictionary<string, object> : null;
            if (gd != null) foreach (KeyValuePair<string, object> kv in gd) if (kv.Value != null) p.Gamma[kv.Key] = kv.Value.ToString();
            return p;
        }

        // null if the file is missing or is not a valid build
        public static PackInfo Probe(string zipPath)
        {
            try
            {
                if (!File.Exists(zipPath)) return null;
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                {
                    PackInfo pi = InfoFrom(zipPath, ReadManifest(z));
                    pi.HasFiles = z.GetEntry(Integrity.ManifestEntry) != null;
                    return pi;
                }
            }
            catch (Exception) { return null; }
        }

        // the newest build file found anywhere (Downloads, LocalSend, Desktop, beside the installer, inside the game folder)
        public static PackInfo Newest(string beside, string root)
        {
            List<PackInfo> l = Finder.FindBuildFiles(root, beside);
            return l.Count > 0 ? l[0] : null;
        }

        public static void ExtractEntry(string zipPath, string entry, string dest)
        {
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry e = z.GetEntry(entry);
                if (e == null) throw new Exception("в сборке нет " + entry);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                WriteEntry(e, dest, null);
            }
        }

        // the passport of the sender (pinned commits, cli) + his mod lists, as a passport folder for the engine
        public static void ExtractPassport(string zipPath, string destDir, string fallbackDir)
        {
            Directory.CreateDirectory(destDir);
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                Dictionary<string, object> man = ReadManifest(z);
                Dictionary<string, object> pd = man.ContainsKey("passport") ? man["passport"] as Dictionary<string, object> : null;
                if (pd == null) pd = ReadJson(System.IO.Path.Combine(fallbackDir, "passport.json"));
                if (pd == null) throw new Exception("нет passport.json");
                File.WriteAllText(System.IO.Path.Combine(destDir, "passport.json"), Ser().Serialize(pd), new UTF8Encoding(false));
                ZipArchiveEntry ml = z.GetEntry("profile/modlist.txt");
                if (ml == null) throw new Exception("в сборке нет profile/modlist.txt");
                WriteEntry(ml, System.IO.Path.Combine(destDir, "modlist.txt"), null);
                ZipArchiveEntry mm = z.GetEntry("passport/modpack_maker_list.txt");
                if (mm != null) WriteEntry(mm, System.IO.Path.Combine(destDir, "modpack_maker_list.txt"), null);
                else File.Copy(System.IO.Path.Combine(fallbackDir, "modpack_maker_list.txt"), System.IO.Path.Combine(destDir, "modpack_maker_list.txt"), true);
            }
        }

        // expectSha != null: the content is hashed while it is written and must match
        static void WriteEntry(ZipArchiveEntry e, string dest, string expectSha)
        {
            using (Stream s = e.Open())
            using (FileStream f = new FileStream(dest, FileMode.Create, FileAccess.Write))
            using (SHA256 h = SHA256.Create())
            {
                byte[] buf = new byte[81920];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { f.Write(buf, 0, n); h.TransformBlock(buf, 0, n, null, 0); }
                h.TransformFinalBlock(buf, 0, 0);
                if (expectSha != null && Hex(h.Hash) != expectSha) throw new Exception("Файл сборки изменился во время установки (не совпала контрольная сумма): " + e.FullName);
            }
            try { File.SetLastWriteTime(dest, e.LastWriteTime.DateTime); } catch (Exception) { }
        }

        // ------------------------------------------------------------ the sender's GAMMA version
        // MO2 profile in use: ModOrganizer.ini selected_profile=@ByteArray(name); G.A.M.M.A by default
        public static string ActiveProfile(string gamma)
        {
            try
            {
                string ini = System.IO.Path.Combine(gamma, "ModOrganizer.ini");
                if (File.Exists(ini))
                    foreach (string line in File.ReadAllLines(ini, Encoding.UTF8))
                    {
                        if (!line.StartsWith("selected_profile=", StringComparison.OrdinalIgnoreCase)) continue;
                        string v = line.Substring(17).Trim();
                        if (v.StartsWith("@ByteArray(") && v.EndsWith(")")) v = v.Substring(11, v.Length - 12);
                        if (ValidName(v)) return v;
                    }
            }
            catch (Exception) { }
            return "G.A.M.M.A";
        }

        // renames an MO2 profile folder; MO2's selected profile and the launcher's play profile follow it.
        // null = done, else the reason (nothing changed)
        public static string RenameProfile(string root, string oldName, string newName, Action<string> log)
        {
            string gamma = System.IO.Path.Combine(root, "GAMMA");
            newName = (newName ?? "").Trim();
            if (newName.Length == 0) return "имя пустое";
            if (newName == oldName) return "имя не изменилось";
            foreach (char c in newName) if (c < 0x20 || c > 0x7E) return "в имени можно только латиницу, цифры, пробел и знаки . - _ ( )";
            if (!ValidName(newName) || newName.EndsWith(".")) return "в имени нельзя \\ / : * ? \" < > | и точку в конце";
            System.Diagnostics.Process[] ps = System.Diagnostics.Process.GetProcessesByName("ModOrganizer");
            bool mo = ps.Length > 0;
            foreach (System.Diagnostics.Process p in ps) p.Dispose();
            if (mo) return "закрой Mod Organizer — пока он открыт, профиль переименовать нельзя";
            string src = System.IO.Path.Combine(gamma, @"profiles\" + oldName);
            string dst = System.IO.Path.Combine(gamma, @"profiles\" + newName);
            if (!Directory.Exists(src)) return "профиль «" + oldName + "» не найден";
            bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && Directory.Exists(dst)) return "профиль «" + newName + "» уже есть";
            Safety.GuardWrite(root, src, false);
            Safety.GuardWrite(root, dst, false);
            bool wasActive = string.Equals(ActiveProfile(gamma), oldName, StringComparison.OrdinalIgnoreCase);
            if (caseOnly)
            {
                string tmp = src + ".rename-" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);
                Directory.Move(src, tmp);
                Directory.Move(tmp, dst);
            }
            else Directory.Move(src, dst);
            log("Профиль MO2 переименован: «" + oldName + "» → «" + newName + "»");
            if (wasActive)
            {
                string backup = System.IO.Path.Combine(root, @"GAMMA Coop\profile_backup\" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                SelectProfile(gamma, root, backup, newName, log);
            }
            try
            {
                string pf = PlayProfileFile(root);
                if (File.Exists(pf) && string.Equals(File.ReadAllText(pf).Trim(), oldName, StringComparison.OrdinalIgnoreCase))
                    File.WriteAllText(pf, newName, new UTF8Encoding(false));
            }
            catch (Exception e) { log("play_profile.txt не обновлён: " + e.Message); }
            return null;
        }

        // MO2 profiles that have a mod list (folder names in GAMMA\profiles), sorted
        public static List<string> Profiles(string gamma)
        {
            List<string> r = new List<string>();
            try
            {
                string dir = System.IO.Path.Combine(gamma, "profiles");
                if (Directory.Exists(dir))
                    foreach (string d in Directory.GetDirectories(dir))
                    {
                        string n = System.IO.Path.GetFileName(d);
                        if (ValidName(n) && File.Exists(System.IO.Path.Combine(d, "modlist.txt"))) r.Add(n);
                    }
            }
            catch (Exception) { }
            r.Sort(StringComparer.OrdinalIgnoreCase);
            return r;
        }

        // HEAD commit of a git repo folder (loose ref file, or packed-refs); null when unreadable.
        // stamp = when it last changed (UTC): the ref file / packed-refs / HEAD that was read (not .git\index: plain `git status` rewrites it)
        static string ReadHeadT(string repoDir, out DateTime stamp)
        {
            stamp = DateTime.MinValue;
            try
            {
                string git = System.IO.Path.Combine(repoDir, ".git");
                string head = System.IO.Path.Combine(git, "HEAD");
                if (!File.Exists(head)) return null;
                string h = File.ReadAllText(head).Trim();
                string sha = null;
                if (h.StartsWith("ref:"))
                {
                    string rf = h.Substring(4).Trim();
                    string rfile = System.IO.Path.Combine(git, rf.Replace('/', '\\'));
                    if (File.Exists(rfile)) { sha = File.ReadAllText(rfile).Trim(); stamp = File.GetLastWriteTimeUtc(rfile); }
                    else
                    {
                        string packed = System.IO.Path.Combine(git, "packed-refs");
                        if (File.Exists(packed))
                        {
                            stamp = File.GetLastWriteTimeUtc(packed);
                            foreach (string line in File.ReadAllLines(packed))
                            {
                                if (line.StartsWith("#") || line.StartsWith("^")) continue;
                                int sp = line.IndexOf(' ');
                                if (sp > 0 && line.Substring(sp + 1).Trim() == rf) { sha = line.Substring(0, sp); break; }
                            }
                        }
                    }
                }
                else { sha = h; stamp = File.GetLastWriteTimeUtc(head); }
                if (sha != null && System.Text.RegularExpressions.Regex.IsMatch(sha, "^[0-9a-fA-F]{40}$")) return sha.ToLowerInvariant();
            }
            catch (Exception) { }
            return null;
        }

        // the CLI's marker "what is extracted into GAMMA now": GAMMA\downloads\<repo>.applied-commit (40 hex); null when absent / invalid
        public static string AppliedCommit(string gammaDir, string repo, out DateTime stamp)
        {
            stamp = DateTime.MinValue;
            try
            {
                string f = System.IO.Path.Combine(gammaDir, @"downloads\" + repo + ".applied-commit");
                if (!File.Exists(f)) return null;
                string s = File.ReadAllText(f).Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(s, "^[0-9a-fA-F]{40}$")) return null;
                stamp = File.GetLastWriteTimeUtc(f);
                return s.ToLowerInvariant();
            }
            catch (Exception) { return null; }
        }

        // installed commit of one repo: the newer of the CLI's marker and the official launcher's clone (GAMMA\.Grok's Modpack Installer\resources\<repo>)
        public static string InstalledCommit(string gammaDir, string repo)
        {
            DateTime ta, tb;
            string a = AppliedCommit(gammaDir, repo, out ta);
            string b = ReadHeadT(System.IO.Path.Combine(gammaDir, @".Grok's Modpack Installer\resources\" + repo), out tb);
            if (a == null) return b;
            if (b == null) return a;
            return tb > ta ? b : a;
        }

        // GAMMA version of a game folder: installed commit of the three repos (see InstalledCommit);
        // a repo that cannot be read falls back to fallback[repo] (the installer's passport) when given
        public static Dictionary<string, string> GammaCommits(string gammaDir, IDictionary<string, string> fallback)
        {
            Dictionary<string, string> r = new Dictionary<string, string>();
            foreach (string repo in Repos)
            {
                string sha = InstalledCommit(gammaDir, repo);
                string fb;
                if (sha == null && fallback != null && fallback.TryGetValue(repo, out fb) && fb != null && fb.Length > 0) sha = fb;
                if (sha != null) r[repo] = sha;
            }
            return r;
        }

        public static Dictionary<string, string> PassportRepos(string passportDir)
        {
            Dictionary<string, string> r = new Dictionary<string, string>();
            Dictionary<string, object> d = ReadJson(System.IO.Path.Combine(passportDir, "passport.json"));
            Dictionary<string, object> rd = d != null && d.ContainsKey("repos") ? d["repos"] as Dictionary<string, object> : null;
            if (rd != null) foreach (KeyValuePair<string, object> kv in rd) if (kv.Value != null) r[kv.Key] = kv.Value.ToString();
            return r;
        }

        // names of the stock GAMMA mods (enabled or not) from passport\modlist.stock.txt
        static HashSet<string> StockNames(string passportDir)
        {
            string f = System.IO.Path.Combine(passportDir, "modlist.stock.txt");
            if (!File.Exists(f)) throw new Exception("Нет списка стандартных модов G.A.M.M.A.: " + f);
            HashSet<string> h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                if (line.Length > 1 && (line[0] == '+' || line[0] == '-')) h.Add(line.Substring(1).TrimEnd());
            return h;
        }

        // enabled mods of the profile that are not stock GAMMA: this is what makes the build
        public static List<string> CustomMods(string modlistFile, string passportDir)
        {
            HashSet<string> stock = StockNames(passportDir);
            List<string> r = new List<string>();
            foreach (string line in File.ReadAllLines(modlistFile, Encoding.UTF8))
            {
                if (line.Length < 2 || line[0] != '+') continue;
                string n = line.Substring(1).TrimEnd();
                if (n.EndsWith("_separator", StringComparison.OrdinalIgnoreCase) || stock.Contains(n) || r.Contains(n) || n == CoopMcmMod) continue;
                r.Add(n);
            }
            return r;
        }

        // ------------------------------------------------------------ backups
        // existing mod folders / gamedata / bin files / profile list are never deleted: they are moved (same volume, instant) into
        // root\GAMMA Coop\backup\<stamp>\ keeping their path relative to root
        static void BackupMove(string root, string backupDir, string src, bool isDir, ref int dirs, ref int files)
        {
            string rootFull = System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string srcFull = System.IO.Path.GetFullPath(src);
            if (!srcFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new Exception("Отказ переносить вне папки игры: " + src);
            Safety.GuardWrite(root, srcFull, false);   // no junction / symlink on the item or any parent up to the game folder
            string dest = System.IO.Path.Combine(backupDir, srcFull.Substring(rootFull.Length));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
            if (isDir) Directory.Move(srcFull, dest); else File.Move(srcFull, dest);
            if (MoveLog != null) MoveLog.Add(new string[] { srcFull, dest, isDir ? "d" : "f" });
            if (isDir) dirs++; else files++;
        }

        // moves done so far by the current Apply (to be undone if a later move fails)
        [ThreadStatic] static List<string[]> MoveLog;

        static void UndoMoves(Action<string> log)
        {
            List<string[]> l = MoveLog;
            if (l == null) return;
            for (int i = l.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (l[i][2] == "d") Directory.Move(l[i][1], l[i][0]); else File.Move(l[i][1], l[i][0]);
                }
                catch (Exception e) { log("Не удалось вернуть из резерва " + l[i][0] + ": " + e.Message); }
            }
            l.Clear();
        }

        // keep only the newest 3 backups (names sort by date)
        static void TrimBackups(string root, Action<string> log)
        {
            string bdir = System.IO.Path.Combine(root, @"GAMMA Coop\backup");
            if (!Directory.Exists(bdir)) return;
            List<string> all = new List<string>();
            foreach (string d in Directory.GetDirectories(bdir)) if (!System.IO.Path.GetFileName(d).StartsWith("update-", StringComparison.OrdinalIgnoreCase)) all.Add(d);   // update-* belong to UpdateGuard
            all.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < all.Count - 3; i++)
            {
                try { Safety.DeleteDir(root, all[i]); log("Удалён старый резерв: " + all[i]); }
                catch (Exception e) { log("Старый резерв не удалён: " + all[i] + " (" + e.Message + ")"); }
            }
        }

        // destination inside baseDir for a relative path from the zip; refuses to leave baseDir
        static string Dest(string baseDir, string rel)
        {
            string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, rel.Replace('/', '\\')));
            string b = System.IO.Path.GetFullPath(baseDir).TrimEnd('\\') + "\\";
            if (!full.StartsWith(b, StringComparison.OrdinalIgnoreCase)) throw new Exception("в сборке недопустимый путь: " + rel);
            return full;
        }

        // ------------------------------------------------------------ step 1: verify (touches nothing)
        // prog(fraction 0..1, label); aborted() is polled between files (then null is returned). Throws on any problem.
        public static PackPlan Verify(string zipPath, string anomaly, string gamma, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            if (!File.Exists(zipPath)) throw new Exception("не найден файл сборки: " + zipPath);
            PackPlan plan = new PackPlan();
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                Dictionary<string, object> man = ReadManifest(z);
                plan.Info = InfoFrom(zipPath, man);
                plan.Mods = plan.Info.Mods;
                IEnumerable files = man.ContainsKey("files") ? man["files"] as IEnumerable : null;
                if (files == null) throw new Exception("в manifest.json нет списка файлов");
                foreach (object o in files)
                {
                    Dictionary<string, object> fd = o as Dictionary<string, object>;
                    if (fd == null) continue;
                    string p = Str(fd, "path"), sh = Str(fd, "sha256").ToLowerInvariant();
                    plan.Paths.Add(p); plan.Shas.Add(sh); plan.ShaByPath[p] = sh;
                    long sz = 0; long.TryParse(Str(fd, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out sz);
                    plan.Sizes.Add(sz); plan.Total += sz;
                }
                List<string> paths = plan.Paths;
                if (paths.Count == 0) throw new Exception("сборка пуста");
                ZipArchiveEntry oe = z.GetEntry("omitted.txt");
                if (oe != null)
                {
                    string otext;
                    using (StreamReader sr = new StreamReader(oe.Open(), new UTF8Encoding(false))) otext = sr.ReadToEnd();
                    foreach (string ol in otext.Replace("\r", "").Split('\n'))
                    {
                        string op = ol.Trim();
                        if (op.Length == 0) continue;
                        if (!plan.ShaByPath.ContainsKey(op) || !(op.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) || op.StartsWith("anomaly/bin/", StringComparison.OrdinalIgnoreCase) || op.StartsWith("anomaly/gamedata/", StringComparison.OrdinalIgnoreCase)))
                            throw new Exception("в omitted.txt недопустимый путь: " + op);
                        plan.Omitted.Add(op);
                    }
                }
                log("Сборка: " + zipPath + ", файлов " + paths.Count + ", " + plan.Info.Build + ", создана " + plan.Info.Created + (plan.Info.BuildId.Length > 0 ? ", id " + plan.Info.BuildId : ""));

                string modsDir = System.IO.Path.Combine(gamma, "mods");
                string binDir = System.IO.Path.Combine(anomaly, "bin");
                string gdDir = System.IO.Path.Combine(anomaly, "gamedata");

                // required parts must be present; nothing unexpected may be inside
                foreach (string m in plan.Mods)
                {
                    if (!ValidName(m)) throw new Exception("в сборке недопустимое имя мода: " + m);
                    Dest(modsDir, m);
                    string pre = "mods/" + m + "/";
                    if (!paths.Exists(delegate (string p) { return p.StartsWith(pre, StringComparison.OrdinalIgnoreCase); })) throw new Exception("в сборке нет мода " + m);
                }
                foreach (string b in BinFiles) if (!paths.Contains("anomaly/bin/" + b)) throw new Exception("в сборке нет anomaly/bin/" + b);
                if (!paths.Exists(delegate (string p) { return p.StartsWith("anomaly/gamedata/", StringComparison.OrdinalIgnoreCase); })) throw new Exception("в сборке нет anomaly/gamedata");
                if (!paths.Contains("profile/modlist.txt")) throw new Exception("в сборке нет profile/modlist.txt");
                foreach (string p in paths)
                {
                    if (p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
                    {
                        string rest = p.Substring(5);
                        int sl = rest.IndexOf('/');
                        string first = sl < 0 ? rest : rest.Substring(0, sl);
                        if (sl < 0 || !plan.Mods.Exists(delegate (string m) { return string.Equals(m, first, StringComparison.OrdinalIgnoreCase); }))
                            throw new Exception("в сборке лишний файл вне списка модов: " + p);
                    }
                    else if (p.StartsWith("anomaly/bin/", StringComparison.OrdinalIgnoreCase))
                    {
                        string bn = p.Substring(12);
                        if (Array.FindIndex(BinFiles, delegate (string b) { return string.Equals(b, bn, StringComparison.OrdinalIgnoreCase); }) < 0) throw new Exception("в сборке лишний файл в bin: " + p);
                    }
                    else if (p.StartsWith("configs/", StringComparison.OrdinalIgnoreCase))
                    {
                        string rest = p.Substring(8);
                        int sl = rest.IndexOf('/');
                        if (sl <= 0 || sl == rest.Length - 1 || !ValidName(rest.Substring(0, sl))) throw new Exception("в сборке недопустимый путь настроек: " + p);
                    }
                    else if (!p.StartsWith("anomaly/gamedata/", StringComparison.OrdinalIgnoreCase) && p != "profile/modlist.txt" && p != "passport/modpack_maker_list.txt" && p != "keybinds/user_binds.txt" && p != "keybinds/mcm_keys.txt" && p != HostMcmEntry)
                        throw new Exception("в сборке неожиданный файл: " + p);
                }

                // verify everything before touching the game
                long done = 0;
                double lastP = 0;
                for (int i = 0; i < paths.Count; i++)
                {
                    if (aborted()) return null;
                    // reject bad paths (zip-slip) before anything is deleted
                    string pp = paths[i], localDest = null;
                    if (pp.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)) localDest = Dest(modsDir, pp.Substring(5));
                    else if (pp.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)) Dest(modsDir, pp.Substring(8));
                    else if (pp.StartsWith("anomaly/bin/", StringComparison.OrdinalIgnoreCase)) localDest = Dest(binDir, pp.Substring(12));
                    else if (pp.StartsWith("anomaly/gamedata/", StringComparison.OrdinalIgnoreCase)) localDest = Dest(gdDir, pp.Substring(17));
                    string sha;
                    if (plan.Omitted.Contains(pp))
                    {
                        // light zip: the file is not inside, the one on this PC must already be identical
                        sha = "";
                        if (localDest != null && File.Exists(localDest))
                            using (FileStream lf = new FileStream(localDest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) sha = Sha(lf);
                        if (sha != plan.Shas[i]) throw new Exception("В лёгкой сборке нет файла " + pp + ", а у тебя он другой или его нет. Нужна полная сборка от хоста (или обновление по сети при запуске).");
                    }
                    else
                    {
                        ZipArchiveEntry e = z.GetEntry(paths[i]);
                        if (e == null) throw new Exception("в сборке нет файла " + paths[i]);
                        using (Stream s = e.Open()) sha = Sha(s);
                        if (sha != plan.Shas[i]) throw new Exception("Файл сборки повреждён: не совпала контрольная сумма файла " + paths[i] + ". Скопируй файл заново.");
                    }
                    done += plan.Sizes[i];
                    double f = plan.Total > 0 ? (double)done / plan.Total : 1;
                    if (f - lastP > 0.005) { lastP = f; prog(f, "проверка файла сборки"); }
                }
                log("Сборка: контрольные суммы всех " + paths.Count + " файлов совпали");
            }
            return plan;
        }

        // mods of the previously applied build that the new one no longer has (and that are still on disk)
        public static List<string> RemovedMods(string root, PackPlan plan)
        {
            List<string> r = new List<string>();
            InstalledInfo inst = ReadInstalled(root);
            if (inst == null) return r;
            List<string> prev = inst.HasMods ? inst.Mods : new List<string>(ModNames);
            string modsDir = System.IO.Path.Combine(root, @"GAMMA\mods");
            foreach (string m in prev)
            {
                if (!ValidName(m) || r.Contains(m)) continue;
                if (plan.Mods.Exists(delegate (string x) { return string.Equals(x, m, StringComparison.OrdinalIgnoreCase); })) continue;
                if (Directory.Exists(System.IO.Path.Combine(modsDir, m))) r.Add(m);
            }
            return r;
        }

        // ------------------------------------------------------------ step 2: apply (the first thing it does is the backup move)
        public static void Apply(string zipPath, PackPlan plan, string anomaly, string gamma, string root, Action<string> log, Action<double, string> prog, Func<bool> aborted, bool takeKeys = false, bool coopProfile = false)
        {
            List<string> remove = RemovedMods(root, plan);
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                string modsDir = System.IO.Path.Combine(gamma, "mods");
                string binDir = System.IO.Path.Combine(anomaly, "bin");
                string gdDir = System.IO.Path.Combine(anomaly, "gamedata");
                string profile = ActiveProfile(gamma);
                string curMl = System.IO.Path.Combine(gamma, @"profiles\" + profile + @"\modlist.txt");   // the receiver's own profile (before any switch)
                string ml = coopProfile ? System.IO.Path.Combine(gamma, @"profiles\" + CoopProfile + @"\modlist.txt") : curMl;
                Directory.CreateDirectory(modsDir);
                Directory.CreateDirectory(binDir);
                // the receiver's MCM file may live inside ANOMALY\gamedata, which is replaced as a whole: read it before that
                string preAf = FindMcmFile(gamma, anomaly, curMl);
                string preText = preAf != null ? Latin.GetString(File.ReadAllBytes(preAf)) : null;
                Safety.GuardWrite(root, modsDir);   // the game folder itself is allowed and has no junction on the way
                string stamp = System.IO.Path.Combine(root, @"GAMMA Coop\backup\" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                string backupDir = stamp;
                for (int n = 2; Directory.Exists(backupDir); n++) backupDir = stamp + "-" + n;
                int bDirs = 0, bFiles = 0, kept = 0, replaced = 0, extra = 0;
                HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // build paths whose file on disk is already identical
                long hashed = 0;
                bool mlSame = false;
                MoveLog = new List<string[]>();
                try
                {
                prog(0, "сравниваю с тем, что уже стоит");
                // same file stays; a different one goes to the backup (the zip writes it later); a file the build does not list goes to the backup as extra
                Action<string, string, string, string> compare = delegate (string dir, string pre, string modName, string only)
                {
                    string dirFull = System.IO.Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                    foreach (string f in only != null ? new string[] { System.IO.Path.Combine(dir, only) } : Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        if (aborted()) throw new OperationCanceledException();
                        if (only != null && !File.Exists(f)) continue;
                        string rel = System.IO.Path.GetFullPath(f).Substring(dirFull.Length).Replace('\\', '/');
                        string key = pre + rel, want;
                        if (!plan.ShaByPath.TryGetValue(key, out want))
                        {
                            if (!Integrity.Noise(modName, rel)) { BackupMove(root, backupDir, f, false, ref bDirs, ref bFiles); extra++; }
                            continue;
                        }
                        if (Integrity.Noise(modName, rel)) { keep.Add(key); kept++; continue; }
                        string have;
                        using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { have = Sha(fs); hashed += fs.Length; }
                        if (have == want) { keep.Add(key); kept++; }
                        else
                        {
                            if (plan.Omitted.Contains(key)) throw new Exception("Файл " + key + " изменился после проверки, а в лёгкой сборке его нет — применение отменено.");
                            BackupMove(root, backupDir, f, false, ref bDirs, ref bFiles); replaced++;
                        }
                        prog(plan.Total > 0 ? Math.Min(0.3, 0.3 * hashed / plan.Total) : 0, "сравниваю с тем, что уже стоит");
                    }
                };
                foreach (string m in plan.Mods)
                {
                    string md = System.IO.Path.Combine(modsDir, m);
                    if (Directory.Exists(md)) compare(md, "mods/" + m + "/", m, null);
                }
                if (!coopProfile) foreach (string m in remove)   // in the coop profile other profiles may still use those mods
                {
                    string md = System.IO.Path.Combine(modsDir, m);
                    if (Directory.Exists(md)) { BackupMove(root, backupDir, md, true, ref bDirs, ref bFiles); log("Мод убран (в резерве): " + m); }
                }
                if (Directory.Exists(gdDir)) compare(gdDir, "anomaly/gamedata/", null, null);
                foreach (string b in BinFiles) compare(binDir, "anomaly/bin/", null, b);
                if (File.Exists(ml))
                {
                    string mlHave;
                    using (FileStream fs = new FileStream(ml, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) mlHave = Sha(fs);
                    if (mlHave == plan.ShaByPath["profile/modlist.txt"]) mlSame = true;
                    else BackupMove(root, backupDir, ml, false, ref bDirs, ref bFiles);
                }
                }
                catch (OperationCanceledException)
                {
                    UndoMoves(log);
                    return;
                }
                catch (Exception)
                {
                    UndoMoves(log);   // put everything already moved back, then report the failure
                    throw;
                }
                finally { MoveLog = null; }
                log("Резерв старых файлов: перенесено папок " + bDirs + ", файлов " + bFiles + (bDirs + bFiles > 0 ? " в " + backupDir : " (ничего не было)"));
                if (bDirs + bFiles > 0) TrimBackups(root, log);

                long done = 0, writeTotal = 0;
                double lastP = 0;
                int copied = 0;
                for (int i = 0; i < plan.Paths.Count; i++)
                    if ((plan.Paths[i].StartsWith("mods/", StringComparison.OrdinalIgnoreCase) || plan.Paths[i].StartsWith("anomaly/", StringComparison.OrdinalIgnoreCase)) && !keep.Contains(plan.Paths[i]) && !plan.Omitted.Contains(plan.Paths[i])) writeTotal += plan.Sizes[i];
                for (int i = 0; i < plan.Paths.Count; i++)
                {
                    if (aborted()) return;
                    string p = plan.Paths[i];
                    string dest = null;
                    if (p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)) dest = Dest(modsDir, p.Substring(5));
                    else if (p.StartsWith("anomaly/bin/", StringComparison.OrdinalIgnoreCase)) dest = Dest(binDir, p.Substring(12));
                    else if (p.StartsWith("anomaly/gamedata/", StringComparison.OrdinalIgnoreCase)) dest = Dest(gdDir, p.Substring(17));
                    if (dest == null || keep.Contains(p) || plan.Omitted.Contains(p)) continue;
                    Safety.GuardWrite(root, dest, false);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                    WriteEntry(z.GetEntry(p), dest, plan.Shas[i]);
                    copied++;
                    done += plan.Sizes[i];
                    double f = writeTotal > 0 ? (double)done / writeTotal : 1;
                    if (f - lastP > 0.005) { lastP = f; prog(0.3 + 0.7 * f, "распаковка"); }
                }
                log("Файлы: совпало " + kept + " (не трогал), заменено " + replaced + ", добавлено " + (copied - replaced) + ", убрано лишних " + extra);
                log("Распаковано файлов: " + copied);
                if (!ApplyHostConfigs(z, plan, modsDir, root, backupDir, log, prog, aborted)) return;

                // MO2 profile list (the old one is in the backup folder)
                if (coopProfile) EnsureCoopProfile(gamma, root, profile, log);
                Safety.GuardWrite(root, ml, false);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ml));
                if (!mlSame || !File.Exists(ml)) WriteEntry(z.GetEntry("profile/modlist.txt"), ml, plan.ShaByPath["profile/modlist.txt"]);
                log(mlSame ? "Список модов профиля уже такой же: " + ml : "Записан список модов сборки: " + ml);
                bool hostMcm = plan.ShaByPath.ContainsKey(HostMcmEntry);
                if (takeKeys) ApplyKeys(z, plan, anomaly, gamma, root, backupDir, ml, preAf, preText, log, hostMcm, coopProfile);
                if (hostMcm) ApplyHostMcm(z, plan, anomaly, gamma, root, backupDir, ml, preText, takeKeys, log, coopProfile);
                if (coopProfile)
                {
                    if (File.Exists(CoopMcmFile(gamma))) AddCoopMcmToModlist(ml, log);
                    SelectProfile(gamma, root, backupDir, CoopProfile, log);
                }
                // the GAMMA Coop launcher opens MO2 on the profile the build went into
                string playFile = PlayProfileFile(root);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(playFile));
                File.WriteAllText(playFile, coopProfile ? CoopProfile : profile, new UTF8Encoding(false));
            }
        }

        // GAMMA Coop\role.txt: one word, "host" or "friend" (the last action wins). Written "host" by Build, "friend" when a build of another PC is loaded;
        // the window settings switch writes the same file. The launcher's SyncNet.IsHost reads it.
        public static string RoleFile(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\role.txt"); }

        // after a build was saved: this PC is the host and plays the profile it shares
        static void MarkHost(string root, string profile, Action<string> log)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(RoleFile(root)));
                File.WriteAllText(RoleFile(root), "host", new UTF8Encoding(false));
                File.WriteAllText(PlayProfileFile(root), profile, new UTF8Encoding(false));
            }
            catch (Exception e) { log("role.txt / play_profile.txt не записаны: " + e.Message); }
        }

        public static string PlayProfileFile(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\play_profile.txt"); }

        // the host's text configs of stock mods ("configs/<mod>/<path>"): only files that differ are replaced (old ones go to the backup folder).
        // false = aborted
        static bool ApplyHostConfigs(ZipArchive z, PackPlan plan, string modsDir, string root, string backupDir, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            int total = 0;
            foreach (string p in plan.Paths) if (p.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)) total++;
            if (total == 0) return true;
            int repl = 0, added = 0, same = 0, noMod = 0, k = 0, d0 = 0, f0 = 0;
            List<string> changed = new List<string>();
            MoveLog = new List<string[]>();
            try
            {
                for (int i = 0; i < plan.Paths.Count; i++)
                {
                    string p = plan.Paths[i];
                    if (!p.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (aborted()) return false;
                    k++;
                    if (k % 50 == 0) prog((double)k / total, "настройки модов хоста");
                    string rest = p.Substring(8);
                    string mod = rest.Substring(0, rest.IndexOf('/'));
                    if (!Directory.Exists(System.IO.Path.Combine(modsDir, mod))) { noMod++; continue; }
                    string dest = Dest(modsDir, rest);
                    bool exists = File.Exists(dest);
                    if (exists)
                    {
                        string have;
                        using (FileStream fs = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) have = Sha(fs);
                        if (have == plan.Shas[i]) { same++; continue; }
                        BackupMove(root, backupDir, dest, false, ref d0, ref f0);
                    }
                    Safety.GuardWrite(root, dest, false);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                    WriteEntry(z.GetEntry(p), dest, plan.Shas[i]);
                    if (exists) { repl++; if (!changed.Contains(mod)) changed.Add(mod); } else added++;
                }
            }
            finally { MoveLog = null; }
            log("Настройки модов хоста: заменено " + repl + ", добавлено " + added + ", совпало " + same + ", нет мода " + noMod);
            if (changed.Count > 0)
            {
                int show = Math.Min(20, changed.Count);
                log("  Заменены настройки в модах: " + string.Join(", ", changed.GetRange(0, show).ToArray()) + (changed.Count > show ? " и ещё " + (changed.Count - show) : ""));
            }
            return true;
        }

        public const string HostMcmEntry = "mcm/axr_options.ltx";
        public const string CoopProfile = "GAMMA Coop";
        public const string CoopMcmMod = "GAMMA Coop - host MCM";

        static string CoopMcmFile(string gamma) { return System.IO.Path.Combine(gamma, @"mods\" + CoopMcmMod + @"\gamedata\configs\axr_options.ltx"); }

        // the separate MO2 profile: a copy of the files of the current one (modlist.txt comes from the build)
        static void EnsureCoopProfile(string gamma, string root, string fromProfile, Action<string> log)
        {
            string dst = System.IO.Path.Combine(gamma, @"profiles\" + CoopProfile);
            if (Directory.Exists(dst)) return;
            string src = System.IO.Path.Combine(gamma, @"profiles\" + fromProfile);
            Safety.GuardWrite(root, dst, false);
            Directory.CreateDirectory(dst);
            if (Directory.Exists(src))
                foreach (string f in Directory.GetFiles(src))
                {
                    string name = System.IO.Path.GetFileName(f);
                    if (string.Equals(name, "modlist.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    File.Copy(f, System.IO.Path.Combine(dst, name));
                }
            log("Создан профиль MO2 «" + CoopProfile + "» (настройки скопированы из «" + fromProfile + "»)");
        }

        // "+GAMMA Coop - host MCM" as the first mod line (the top = the highest priority), after a leading comment
        static void AddCoopMcmToModlist(string ml, Action<string> log)
        {
            List<string> lines = new List<string>(File.ReadAllLines(ml, Encoding.UTF8));
            foreach (string l in lines) if (l.TrimEnd() == "+" + CoopMcmMod) return;
            int at = 0;
            while (at < lines.Count && lines[at].StartsWith("#")) at++;
            lines.Insert(at, "+" + CoopMcmMod);
            File.WriteAllText(ml, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
            log("В список модов профиля добавлен «" + CoopMcmMod + "» (самый приоритетный)");
        }

        // ModOrganizer.ini: selected_profile=@ByteArray(name); only that line changes, the old file is copied into the backup
        static void SelectProfile(string gamma, string root, string backupDir, string name, Action<string> log)
        {
            string ini = System.IO.Path.Combine(gamma, "ModOrganizer.ini");
            string text = "";
            if (File.Exists(ini))
            {
                string rootFull = System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\";
                string dest = System.IO.Path.Combine(backupDir, System.IO.Path.GetFullPath(ini).Substring(rootFull.Length));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                File.Copy(ini, dest, true);
                text = Latin.GetString(File.ReadAllBytes(ini));
            }
            string line = "selected_profile=@ByteArray(" + name + ")";
            System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex("^selected_profile=[^\r\n]*", System.Text.RegularExpressions.RegexOptions.Multiline);
            if (rx.IsMatch(text) && rx.Match(text).Value == line) return;   // already on this profile: no backup copy, no rewrite
            if (rx.IsMatch(text)) text = rx.Replace(text, line, 1);
            else if (text.IndexOf("[General]", StringComparison.Ordinal) >= 0) text = text.Replace("[General]", "[General]\r\n" + line);
            else text = "[General]\r\n" + line + "\r\n" + text;
            Safety.GuardWrite(root, ini, false);
            File.WriteAllBytes(ini, Latin.GetBytes(text));
            log("MO2 переключён на профиль «" + name + "» (ModOrganizer.ini, старый файл в резерве)");
        }

        // the host's MCM values replace the receiver's; the receiver keeps own MCM keys unless the host's keys were asked for
        static void ApplyHostMcm(ZipArchive z, PackPlan plan, string anomaly, string gamma, string root, string backupDir, string modlistFile, string preText, bool takeKeys, Action<string> log, bool coop = false)
        {
            string host = EntryText(z, plan, HostMcmEntry);
            string own = HostMcmOwn(preText, takeKeys);
            string text = own.Length > 0 ? MergeMcm(host, own) : host;
            if (coop)
            {
                string cf = CoopMcmFile(gamma);
                int c0 = 0, c1 = 0;
                if (File.Exists(cf)) BackupMove(root, backupDir, cf, false, ref c0, ref c1);
                Safety.GuardWrite(root, cf, false);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cf));
                File.WriteAllBytes(cf, Latin.GetBytes(text));
                log("Настройки MCM хоста записаны в отдельный мод коопа: " + cf + (own.Length > 0 ? " (клавиши MCM остались свои)" : ""));
                return;
            }
            string af = FindMcmFile(gamma, anomaly, modlistFile);
            if (af == null) af = System.IO.Path.Combine(gamma, @"overwrite\gamedata\configs\axr_options.ltx");
            bool inGd = System.IO.Path.GetFullPath(af).StartsWith(System.IO.Path.GetFullPath(System.IO.Path.Combine(anomaly, "gamedata")) + "\\", StringComparison.OrdinalIgnoreCase);
            int d0 = 0, f0 = 0;
            // inside gamedata the original is already in the backup; after ApplyKeys (takeKeys) the old one is there too
            bool moved = takeKeys && plan.ShaByPath.ContainsKey("keybinds/mcm_keys.txt");
            if (File.Exists(af) && !inGd && !moved) BackupMove(root, backupDir, af, false, ref d0, ref f0);
            Safety.GuardWrite(root, af, false);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(af));
            File.WriteAllBytes(af, Latin.GetBytes(text));
            log("Настройки MCM хоста записаны в " + af + (own.Length > 0 ? " (клавиши MCM остались свои)" : ""));
        }

        // ------------------------------------------------------------ key bindings (optional part of a build)
        // .ltx files are read and written as Latin-1 so that every byte survives unchanged
        internal static readonly Encoding Latin = Encoding.GetEncoding(28591);
        public const string McmModName = "G.A.M.M.A. MCM values - Rename to keep your personal changes";

        internal static string[] SplitLines(string s) { return s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); }

        // the bind / bind_sec lines of user.ltx
        public static string ExtractUserBinds(string text)
        {
            List<string> r = new List<string>();
            foreach (string l in SplitLines(text))
            {
                string t = l.Trim();
                if (t.StartsWith("bind ", StringComparison.Ordinal) || t.StartsWith("bind_sec ", StringComparison.Ordinal)) r.Add(t);
            }
            return string.Join("\n", r.ToArray());
        }

        internal static string KeyOf(string line)
        {
            string t = line.Trim();
            if (t.Length == 0 || t[0] == ';' || t.StartsWith("//") || t[0] == '[') return null;
            int eq = t.IndexOf('=');
            return eq <= 0 ? null : t.Substring(0, eq).Trim();
        }

        internal static string SectionOf(string line)
        {
            string t = line.Trim();
            return t.Length > 2 && t[0] == '[' && t.EndsWith("]") ? t.Substring(1, t.Length - 2).Trim() : null;
        }

        internal static bool IsKeyEntry(string section, string key)
        {
            if (key == null) return false;
            return string.Equals(section, "global_keybinds", StringComparison.OrdinalIgnoreCase) || key.EndsWith("_key", StringComparison.OrdinalIgnoreCase);
        }

        // what the receiver keeps of own settings when the host's MCM file replaces theirs: own MCM keys (unless the host's keys are taken) and own graphics / sound / controls of the menu
        internal static string HostMcmOwn(string preText, bool takeKeys)
        {
            if (preText == null) return "";
            string keys = takeKeys ? "" : ExtractMcmKeys(preText), opt = ExtractOwnOptions(preText);
            return keys.Length > 0 && opt.Length > 0 ? keys + "\n" + opt : keys + opt;
        }

        static readonly string[] OwnOptionPrefixes = { "video/", "sound/", "control/" };

        // the [options] entries of the game menu that are the player's own taste (video/, sound/, control/); gameplay/ and the rest stay the host's
        public static string ExtractOwnOptions(string text)
        {
            List<string> r = new List<string>();
            string sec = "";
            foreach (string l in SplitLines(text))
            {
                string s = SectionOf(l);
                if (s != null) { sec = s; continue; }
                if (!string.Equals(sec, "options", StringComparison.OrdinalIgnoreCase)) continue;
                string k = KeyOf(l);
                if (k == null) continue;
                foreach (string p in OwnOptionPrefixes)
                    if (k.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { if (r.Count == 0) r.Add("[options]"); r.Add(l.Trim()); break; }
            }
            return string.Join("\n", r.ToArray());
        }

        // only the key entries of axr_options.ltx, with their [section] headers
        public static string ExtractMcmKeys(string text)
        {
            List<string> r = new List<string>();
            string sec = "", emitted = null;
            foreach (string l in SplitLines(text))
            {
                string s = SectionOf(l);
                if (s != null) { sec = s; continue; }
                string k = KeyOf(l);
                if (!IsKeyEntry(sec, k)) continue;
                if (emitted != sec) { r.Add("[" + sec + "]"); emitted = sec; }
                r.Add(l.Trim());
            }
            return string.Join("\n", r.ToArray());
        }

        // text split into lines that keep their own line endings (eols[i] is "" for a last line without one)
        internal static void SplitKeep(string s, List<string> lines, List<string> eols)
        {
            int i = 0;
            while (i < s.Length)
            {
                int j = i;
                while (j < s.Length && s[j] != '\r' && s[j] != '\n') j++;
                int k = j;
                if (k < s.Length) { if (s[k] == '\r' && k + 1 < s.Length && s[k + 1] == '\n') k += 2; else k++; }
                lines.Add(s.Substring(i, j - i)); eols.Add(s.Substring(j, k - j));
                i = k;
            }
        }

        internal static string DomEol(string s) { return s.Contains("\r\n") ? "\r\n" : (s.Contains("\n") ? "\n" : "\r\n"); }

        internal static string Compose(List<string> lines, List<string> eols)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++) sb.Append(lines[i]).Append(eols[i]);
            return sb.ToString();
        }

        internal static void InsertLine(List<string> lines, List<string> eols, int idx, string text, string eol)
        {
            if (idx >= lines.Count && idx > 0 && eols[idx - 1].Length == 0) { eols[idx - 1] = eol; lines.Add(text); eols.Add(""); }
            else { lines.Insert(idx, text); eols.Insert(idx, eol); }
        }

        internal static bool IsBind(string line)
        {
            string t = line.Trim();
            return t.StartsWith("bind ", StringComparison.Ordinal) || t.StartsWith("bind_sec ", StringComparison.Ordinal);
        }

        internal static string BindId(string line)
        {
            string[] p = line.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return (p.Length > 1 ? p[0] + " " + p[1] : p[0]).ToLowerInvariant();
        }

        // edited in place: a bind the sender also has is replaced where it stands, the receiver's other binds go,
        // the sender's new ones are added after the last bind; line endings and everything else stay as they were
        public static string MergeUserBinds(string target, string binds)
        {
            string eol = DomEol(target);
            List<string> lines = new List<string>(), eols = new List<string>();
            SplitKeep(target, lines, eols);
            Dictionary<string, string> sm = new Dictionary<string, string>();
            List<string> order = new List<string>();
            foreach (string b in SplitLines(binds))
            {
                if (b.Trim().Length == 0) continue;
                string id = BindId(b);
                if (!sm.ContainsKey(id)) order.Add(id);
                sm[id] = b.Trim();
            }
            List<string> used = new List<string>();
            int last = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!IsBind(lines[i])) continue;
                string id = BindId(lines[i]);
                if (sm.ContainsKey(id) && !used.Contains(id)) { lines[i] = sm[id]; used.Add(id); last = i; }
                else { lines.RemoveAt(i); eols.RemoveAt(i); i--; }
            }
            int at = last + 1;
            if (last < 0) { at = lines.Count; while (at > 0 && lines[at - 1].Trim().Length == 0) at--; }
            foreach (string id in order)
            {
                if (used.Contains(id)) continue;
                InsertLine(lines, eols, at, sm[id], eol);
                at++;
            }
            return Compose(lines, eols);
        }

        // values of the sender's key entries replace the same entries in place; missing ones are added inside their section
        public static string MergeMcm(string target, string fragment)
        {
            string eol = DomEol(target);
            List<string> lines = new List<string>(), eols = new List<string>();
            SplitKeep(target, lines, eols);
            List<string> secs = new List<string>();
            Dictionary<string, List<string>> ent = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string cur = null;
            foreach (string l in SplitLines(fragment))
            {
                string s = SectionOf(l);
                if (s != null) { cur = s; if (!ent.ContainsKey(s)) { ent[s] = new List<string>(); secs.Add(s); } continue; }
                if (cur != null && KeyOf(l) != null) ent[cur].Add(l.Trim());
            }
            foreach (string sec in secs)
            {
                int start = lines.FindIndex(delegate (string l) { string x = SectionOf(l); return x != null && string.Equals(x, sec, StringComparison.OrdinalIgnoreCase); });
                if (start < 0)
                {
                    if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) InsertLine(lines, eols, lines.Count, "", eol);
                    InsertLine(lines, eols, lines.Count, "[" + sec + "]", eol);
                    foreach (string sl in ent[sec]) InsertLine(lines, eols, lines.Count, sl, eol);
                    continue;
                }
                foreach (string sl in ent[sec])
                {
                    string key = KeyOf(sl);
                    int end = start + 1;
                    while (end < lines.Count && SectionOf(lines[end]) == null) end++;
                    int hit = -1, lastNonBlank = start;
                    for (int i = start + 1; i < end; i++)
                    {
                        if (lines[i].Trim().Length > 0) lastNonBlank = i;
                        string k = KeyOf(lines[i]);
                        if (k != null && string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) { hit = i; break; }
                    }
                    if (hit >= 0) lines[hit] = lines[hit].Substring(0, lines[hit].IndexOf('=') + 1) + sl.Substring(sl.IndexOf('=') + 1);
                    else InsertLine(lines, eols, lastNonBlank + 1, sl, eol);
                }
            }
            return Compose(lines, eols);
        }

        // axr_options.ltx in use: the enabled MCM values mod, else overwrite, else the game's own; null when there is none
        public static string FindMcmFile(string gamma, string anomaly, string modlistFile)
        {
            string rel = @"gamedata\configs\axr_options.ltx";
            try
            {
                if (File.Exists(modlistFile))
                {
                    bool on = false, coopOn = false;
                    foreach (string l in File.ReadAllLines(modlistFile, Encoding.UTF8))
                    {
                        if (l.TrimEnd() == "+" + McmModName) on = true;
                        if (l.TrimEnd() == "+" + CoopMcmMod) coopOn = true;
                    }
                    // the coop profile's own MCM mod wins: it is the top one, and MCM writes the player's changes there
                    string cf = CoopMcmFile(gamma);
                    if (coopOn && File.Exists(cf)) return cf;
                    string f = System.IO.Path.Combine(gamma, @"mods\" + McmModName + @"\" + rel);
                    if (on && File.Exists(f)) return f;
                }
            }
            catch (Exception) { }
            string o = System.IO.Path.Combine(gamma, @"overwrite\" + rel);
            if (File.Exists(o)) return o;
            string a = System.IO.Path.Combine(anomaly, rel);
            return File.Exists(a) ? a : null;
        }

        static string EntryText(ZipArchive z, PackPlan plan, string name)
        {
            ZipArchiveEntry e = z.GetEntry(name);
            if (e == null) return null;
            byte[] b;
            using (Stream s = e.Open()) using (MemoryStream ms = new MemoryStream()) { s.CopyTo(ms); b = ms.ToArray(); }
            string sha;
            using (SHA256 h = SHA256.Create()) sha = Hex(h.ComputeHash(b));
            if (sha != plan.ShaByPath[name]) throw new Exception("Файл сборки изменился во время установки (не совпала контрольная сумма): " + name);
            return Latin.GetString(b);
        }

        static void ApplyKeys(ZipArchive z, PackPlan plan, string anomaly, string gamma, string root, string backupDir, string modlistFile, string preAf, string preText, Action<string> log, bool hostMcm = false, bool coop = false)
        {
            int d0 = 0, f0 = 0;
            string binds = EntryText(z, plan, "keybinds/user_binds.txt");
            if (binds != null)
            {
                string ul = System.IO.Path.Combine(anomaly, @"appdata\user.ltx");
                string cur = "";
                if (File.Exists(ul)) { cur = Latin.GetString(File.ReadAllBytes(ul)); BackupMove(root, backupDir, ul, false, ref d0, ref f0); }
                Safety.GuardWrite(root, ul, false);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ul));
                File.WriteAllBytes(ul, Latin.GetBytes(MergeUserBinds(cur, binds)));
                log("Клавиши отправителя записаны в " + ul + " (старый файл в резерве)");
            }
            string mcm = EntryText(z, plan, "keybinds/mcm_keys.txt");
            if (mcm != null && coop)
            {
                if (hostMcm) return;   // ApplyHostMcm writes the host's whole file (with its keys) into the coop MCM mod
                string cf = CoopMcmFile(gamma);
                if (File.Exists(cf)) BackupMove(root, backupDir, cf, false, ref d0, ref f0);
                Safety.GuardWrite(root, cf, false);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cf));
                File.WriteAllBytes(cf, Latin.GetBytes(MergeMcm(preText != null ? preText : "", mcm)));
                log("Клавиши MCM отправителя записаны в мод коопа: " + cf);
                return;
            }
            if (mcm != null)
            {
                string af = FindMcmFile(gamma, anomaly, modlistFile);
                string cur = "";
                if (af != null)
                {
                    bool same = preAf != null && string.Equals(System.IO.Path.GetFullPath(af), System.IO.Path.GetFullPath(preAf), StringComparison.OrdinalIgnoreCase);
                    bool inGd = System.IO.Path.GetFullPath(af).StartsWith(System.IO.Path.GetFullPath(System.IO.Path.Combine(anomaly, "gamedata")) + "\\", StringComparison.OrdinalIgnoreCase);
                    cur = same ? preText : Latin.GetString(File.ReadAllBytes(af));
                    if (!(same && inGd)) BackupMove(root, backupDir, af, false, ref d0, ref f0);   // inside gamedata the original is already in the backup
                }
                else if (preAf != null) { af = preAf; cur = preText; }   // it was inside the replaced gamedata and the build has none
                else af = System.IO.Path.Combine(gamma, @"overwrite\gamedata\configs\axr_options.ltx");
                if (hostMcm) return;   // the old file is in the backup; ApplyHostMcm writes the host's whole file (with its keys)
                Safety.GuardWrite(root, af, false);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(af));
                File.WriteAllBytes(af, Latin.GetBytes(MergeMcm(cur, mcm)));
                log("Клавиши MCM отправителя записаны в " + af + " (старый файл в резерве)");
            }
        }

        // ------------------------------------------------------------ the player's own keys across a full install
        static string OwnKeysDir(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\my_keys"); }

        static string CurrentModlist(string gamma) { return System.IO.Path.Combine(gamma, @"profiles\" + ActiveProfile(gamma) + @"\modlist.txt"); }

        // before a full install: remember the player's binds and MCM keys. A save left by an unfinished install is kept
        // as it is, because by now the files may already be the reset ones.
        public static void SaveOwnKeys(string root, string gamma, string anomaly, Action<string> log)
        {
            try
            {
                string dir = OwnKeysDir(root);
                if (Directory.Exists(dir)) { log("Свои клавиши уже сохранены прошлым запуском: " + dir); return; }
                string binds = "", mcm = "";
                string ul = System.IO.Path.Combine(anomaly, @"appdata\user.ltx");
                if (File.Exists(ul)) binds = ExtractUserBinds(Latin.GetString(File.ReadAllBytes(ul)));
                string af = FindMcmFile(gamma, anomaly, CurrentModlist(gamma));
                if (af != null) mcm = ExtractMcmKeys(Latin.GetString(File.ReadAllBytes(af)));
                if (binds.Length == 0 && mcm.Length == 0) { log("Своих клавиш нет (новая установка)"); return; }
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(System.IO.Path.Combine(dir, "user_binds.txt"), Latin.GetBytes(binds));
                File.WriteAllBytes(System.IO.Path.Combine(dir, "mcm_keys.txt"), Latin.GetBytes(mcm));
                log("Свои клавиши сохранены в " + dir);
            }
            catch (Exception e) { log("Свои клавиши не сохранены: " + e.Message); }
        }

        // after the full install: put them back (old files get a .before-keys copy) and forget the save
        public static void RestoreOwnKeys(string root, string gamma, string anomaly, Action<string> log)
        {
            string dir = OwnKeysDir(root);
            if (!Directory.Exists(dir)) return;
            try
            {
                string bf = System.IO.Path.Combine(dir, "user_binds.txt"), mf = System.IO.Path.Combine(dir, "mcm_keys.txt");
                string binds = File.Exists(bf) ? Latin.GetString(File.ReadAllBytes(bf)) : "";
                string mcm = File.Exists(mf) ? Latin.GetString(File.ReadAllBytes(mf)) : "";
                if (binds.Trim().Length > 0)
                {
                    string ul = System.IO.Path.Combine(anomaly, @"appdata\user.ltx");
                    string cur = File.Exists(ul) ? Latin.GetString(File.ReadAllBytes(ul)) : "";
                    if (cur.Length > 0) File.Copy(ul, ul + ".before-keys", true);
                    Safety.GuardWrite(root, ul, false);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ul));
                    File.WriteAllBytes(ul, Latin.GetBytes(MergeUserBinds(cur, binds)));
                    log("Свои бинды возвращены в " + ul);
                }
                if (mcm.Trim().Length > 0)
                {
                    string af = FindMcmFile(gamma, anomaly, CurrentModlist(gamma));
                    string cur = "";
                    if (af != null) { cur = Latin.GetString(File.ReadAllBytes(af)); File.Copy(af, af + ".before-keys", true); }
                    else af = System.IO.Path.Combine(gamma, @"overwrite\gamedata\configs\axr_options.ltx");
                    Safety.GuardWrite(root, af, false);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(af));
                    File.WriteAllBytes(af, Latin.GetBytes(MergeMcm(cur, mcm)));
                    log("Свои клавиши MCM возвращены в " + af);
                }
                Directory.Delete(dir, true);
            }
            catch (Exception e) { log("Свои клавиши не возвращены (сохранены в " + dir + "): " + e.Message); }
        }

        // keep the build for later repairs (newest 3 in root\GAMMA Coop\builds)
        public static void StoreBuild(string root, string zipPath, Action<string> log)
        {
            try
            {
                string dir = BuildsDir(root);
                Directory.CreateDirectory(dir);
                string dest = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(zipPath));
                if (!string.Equals(System.IO.Path.GetFullPath(zipPath), System.IO.Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(zipPath, dest, true);
                    File.SetLastWriteTimeUtc(dest, DateTime.UtcNow);
                    log("Сборка сохранена для починки: " + dest);
                }
                List<string> all = new List<string>(Directory.GetFiles(dir, "*.zip"));
                all.Sort(delegate (string a, string b) { return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)); });
                for (int i = 3; i < all.Count; i++)
                {
                    try { Safety.DeleteFile(root, all[i]); log("Удалена старая сохранённая сборка: " + all[i]); }
                    catch (Exception e) { log("Старая сборка не удалена: " + all[i] + " (" + e.Message + ")"); }
                }
            }
            catch (Exception ex) { log("Не удалось сохранить копию сборки (она уже применена): " + ex.Message); }
        }

        public static void ApplyAndStore(string zipPath, PackPlan plan, string anomaly, string gamma, string root, Action<string> log, Action<double, string> prog, Func<bool> aborted, bool takeKeys = false, bool coopProfile = false)
        {
            Apply(zipPath, plan, anomaly, gamma, root, log, prog, aborted, takeKeys, coopProfile);
            if (aborted()) return;
            StoreBuild(root, zipPath, log);
        }

        // stage "Кооп xrRazom и озвучка" / repair: verify (0..40%) + apply (40..100%). Returns the build, null when stopped.
        public static PackInfo Install(string zipPath, string anomaly, string gamma, string root, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            PackPlan plan = Verify(zipPath, anomaly, gamma, log, delegate (double f, string w) { prog(0.4 * f, w); }, aborted);
            if (plan == null || aborted()) return null;
            ApplyAndStore(zipPath, plan, anomaly, gamma, root, log, delegate (double f, string w) { prog(0.4 + 0.58 * f, w); }, aborted);
            if (aborted()) return null;
            prog(1.0, "готово");
            return plan.Info;
        }

        // ------------------------------------------------------------ the diff shown before applying
        static Dictionary<string, long> LocalFiles(string dir, string skipName)
        {
            Dictionary<string, long> r = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (skipName != null && string.Equals(System.IO.Path.GetFileName(f), skipName, StringComparison.OrdinalIgnoreCase)) continue;
                r[f.Substring(dir.Length + 1).Replace('\\', '/')] = new FileInfo(f).Length;
            }
            return r;
        }

        static bool SameFiles(Dictionary<string, long> want, Dictionary<string, long> have)
        {
            if (want.Count != have.Count) return false;
            foreach (KeyValuePair<string, long> kv in want)
            {
                long l;
                if (!have.TryGetValue(kv.Key, out l) || l != kv.Value) return false;
            }
            return true;
        }

        public static PackDiff Diff(string root, PackPlan plan, IDictionary<string, string> passportRepos)
        {
            PackDiff d = new PackDiff();
            InstalledInfo inst = ReadInstalled(root);
            d.LocalBuildId = inst != null ? inst.BuildId : "";
            d.Same = d.LocalBuildId.Length > 0 && string.Equals(d.LocalBuildId, plan.Info.BuildId, StringComparison.OrdinalIgnoreCase);
            string gamma = System.IO.Path.Combine(root, "GAMMA"), anomaly = System.IO.Path.Combine(root, "ANOMALY");
            string modsDir = System.IO.Path.Combine(gamma, "mods");
            Dictionary<string, Dictionary<string, long>> want = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, long> wantGd = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plan.Paths.Count; i++)
            {
                string p = plan.Paths[i];
                if (p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = p.Substring(5);
                    int sl = rest.IndexOf('/');
                    if (sl < 0) continue;
                    string m = rest.Substring(0, sl);
                    Dictionary<string, long> w;
                    if (!want.TryGetValue(m, out w)) { w = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); want[m] = w; }
                    w[rest.Substring(sl + 1)] = plan.Sizes[i];
                }
                else if (p.StartsWith("anomaly/gamedata/", StringComparison.OrdinalIgnoreCase)) wantGd[p.Substring(17)] = plan.Sizes[i];
            }
            foreach (string m in plan.Mods)
            {
                string md = System.IO.Path.Combine(modsDir, m);
                Dictionary<string, long> w;
                if (!Directory.Exists(md)) d.Add.Add(m);
                else if (want.TryGetValue(m, out w) && SameFiles(w, LocalFiles(md, string.Equals(m, "Discord RPC", StringComparison.OrdinalIgnoreCase) ? "rpc.py" : null))) d.Keep.Add(m);
                else d.Update.Add(m);
            }
            d.Remove = RemovedMods(root, plan);
            try
            {
                foreach (string b in BinFiles)
                {
                    string f = System.IO.Path.Combine(anomaly, @"bin\" + b);
                    int i = plan.Paths.IndexOf("anomaly/bin/" + b);
                    if (i < 0 || !File.Exists(f) || new FileInfo(f).Length != plan.Sizes[i]) { d.BinChanged = true; break; }
                }
                string gd = System.IO.Path.Combine(anomaly, "gamedata");
                d.GdChanged = !Directory.Exists(gd) || !SameFiles(wantGd, LocalFiles(gd, null));
            }
            catch (Exception) { d.BinChanged = true; d.GdChanged = true; }
            if (plan.Info.Gamma.Count > 0)
            {
                Dictionary<string, string> local = GammaCommits(gamma, passportRepos);
                foreach (KeyValuePair<string, string> kv in plan.Info.Gamma)
                {
                    string lv;
                    if (!local.TryGetValue(kv.Key, out lv) || !string.Equals(lv, kv.Value, StringComparison.OrdinalIgnoreCase)) d.GammaDiff.Add(kv.Key);
                }
            }
            return d;
        }

        // ------------------------------------------------------------ installed.json, shortcuts, app copy
        // null when there is no installed.json
        public static InstalledInfo ReadInstalled(string root)
        {
            Dictionary<string, object> d = ReadJson(InstalledJson(root));
            if (d == null) return null;
            InstalledInfo r = new InstalledInfo();
            r.BuildId = Str(d, "buildId"); r.Source = Str(d, "sourceComputer"); r.Created = Str(d, "created");
            IEnumerable ml = d.ContainsKey("mods") ? d["mods"] as IEnumerable : null;
            if (ml != null) { r.HasMods = true; foreach (object o in ml) if (o != null) r.Mods.Add(o.ToString()); }
            Dictionary<string, object> gd = d.ContainsKey("gamma") ? d["gamma"] as Dictionary<string, object> : null;
            if (gd != null) foreach (KeyValuePair<string, object> kv in gd) if (kv.Value != null) r.Gamma[kv.Key] = kv.Value.ToString();
            string at = Str(d, "appliedAt");
            if (at.Length == 0) at = Str(d, "date");
            DateTime t;
            if (DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) r.AppliedAt = t;
            return r;
        }

        // pk = the build that was applied (null: only the version fields are written)
        public static void WriteInstalled(string root, PackInfo pk)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            string now = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            d["build"] = BuildName; d["xrrazom"] = XrrazomVer;
            d["date"] = now; d["appliedAt"] = now; d["root"] = root;
            d["packCreated"] = pk != null ? (pk.Created ?? "") : "";
            if (pk != null)
            {
                d["buildId"] = pk.BuildId; d["created"] = pk.Created ?? ""; d["sourceComputer"] = pk.Source;
                d["mods"] = new List<object>(pk.Mods.ToArray());
                Dictionary<string, object> g = new Dictionary<string, object>();
                foreach (KeyValuePair<string, string> kv in pk.Gamma) g[kv.Key] = kv.Value;
                d["gamma"] = g;
            }
            string f = InstalledJson(root);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f));
            File.WriteAllText(f, Ser().Serialize(d), new UTF8Encoding(false));
            // a build made on another PC was loaded: this PC is a friend now
            if (pk != null && !string.IsNullOrEmpty(pk.Source) && !string.Equals(pk.Source, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                try { File.WriteAllText(RoleFile(root), "friend", new UTF8Encoding(false)); } catch (Exception) { }
        }

        public static void MakeShortcut(string lnkPath, string target, string workDir) { MakeShortcut(lnkPath, target, workDir, target); }

        public static void MakeShortcut(string lnkPath, string target, string workDir, string iconFile)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new Exception("WScript.Shell недоступен");
            object sh = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { iconFile + ",0" });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "GAMMA Coop" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }

        static void CopyOne(string src, string dest, string root)
        {
            Safety.GuardWrite(root, dest);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
            File.Copy(src, dest, true);
            File.SetAttributes(dest, FileAttributes.Normal);
        }

        // the installer itself (installer\*, the .bat files, passport) goes to root\GAMMA Coop\app so the hub is always at hand.
        // Logs, last_root.txt and zip files are left out. Returns the number of files copied (0 when already running from there).
        public static int CopyApp(string appDir, string root, Action<string> log)
        {
            string appFull = System.IO.Path.GetFullPath(appDir).TrimEnd('\\');
            string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, @"GAMMA Coop\app")).TrimEnd('\\');
            if (appFull.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase)) { log("Установщик уже запущен из папки app — копировать не нужно"); return 0; }
            int n = 0;
            foreach (string[] f in AppFiles(appDir)) { CopyOne(f[0], System.IO.Path.Combine(target, f[1]), root); n++; }
            log("Установщик скопирован в " + target + ": файлов " + n);
            return n;
        }

        // the app's files: {full path, path inside the app folder}: the .bat files + README.txt beside installer\, and installer\* itself.
        // Left out: logs, last_root.txt, load_request.txt, *.zip / *.tmp / *.log (per-machine or temporary)
        public static List<string[]> AppFiles(string appDir)
        {
            List<string[]> r = new List<string[]>();
            string appFull = System.IO.Path.GetFullPath(appDir).TrimEnd('\\');
            string beside = System.IO.Path.GetDirectoryName(appFull);
            foreach (string f in Directory.GetFiles(beside))
            {
                string name = System.IO.Path.GetFileName(f);
                if (name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "README.txt", StringComparison.OrdinalIgnoreCase))
                    r.Add(new string[] { f, name });
            }
            foreach (string f in Directory.GetFiles(appFull, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(appFull.Length + 1);
                string name = System.IO.Path.GetFileName(f);
                if (rel.StartsWith(@"logs\", StringComparison.OrdinalIgnoreCase)) continue;
                if (name == "last_root.txt" || name == "load_request.txt") continue;
                string ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
                if (ext == ".zip" || ext == ".tmp" || ext == ".log") continue;
                r.Add(new string[] { f, @"installer\" + rel });
            }
            return r;
        }

        // text files: CRLF -> LF, so line endings do not change the hash (binary files, with a zero byte, stay as they are)
        static byte[] NormText(byte[] b)
        {
            if (Array.IndexOf(b, (byte)0) >= 0) return b;
            List<byte> o = new List<byte>(b.Length);
            for (int i = 0; i < b.Length; i++)
                if (!(b[i] == 13 && i + 1 < b.Length && b[i + 1] == 10)) o.Add(b[i]);
            return o.ToArray();
        }

        // SHA-1 over the sorted relative paths + contents (CRLF-insensitive) of AppFiles(appDir); the same on the host and the friend
        public static string AppHash(string appDir)
        {
            List<string[]> fl = AppFiles(appDir);
            foreach (string[] f in fl) f[1] = f[1].Replace('\\', '/').ToLowerInvariant();
            fl.Sort(delegate (string[] a, string[] b) { return string.CompareOrdinal(a[1], b[1]); });
            using (SHA1 h = SHA1.Create())
            {
                UTF8Encoding u = new UTF8Encoding(false);
                foreach (string[] f in fl)
                {
                    byte[] c = NormText(File.ReadAllBytes(f[0]));
                    byte[] hd = u.GetBytes(f[1] + "\n" + c.Length + "\n");
                    h.TransformBlock(hd, 0, hd.Length, null, 0);
                    h.TransformBlock(c, 0, c.Length, null, 0);
                }
                h.TransformFinalBlock(new byte[0], 0, 0);
                return Hex(h.Hash);
            }
        }

        // the launcher exe from launcher\*.cs of the app; false + the compiler output in `output` on failure
        public static bool CompileLauncher(string appDir, string exeOut, Action<string> log, out string output)
        {
            string csc = System.IO.Path.Combine(Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows", @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            string args = "/nologo /target:winexe /optimize /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /out:" + Quote(exeOut);
            string ico = System.IO.Path.Combine(appDir, @"launcher\icon.ico");
            if (File.Exists(ico)) args += " /win32icon:" + Quote(ico);
            foreach (string s in new string[] { "Launcher.cs", "CrashLogs.cs", "SyncCheck.cs", "Team.cs", "Achievements.cs" }) args += " " + Quote(System.IO.Path.Combine(appDir, @"launcher\" + s));
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(csc, args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            string outp; int code;
            // the installer version is baked into the exe as a constant, so it knows its version even without the files
            string verSrc = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gamma_coop_ver_" + Guid.NewGuid().ToString("N") + ".cs");
            try
            {
                File.WriteAllText(verSrc, "static class AppInfo { public const string Version = \"" + AppVersion(appDir).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"; }\r\n", new UTF8Encoding(false));
                psi.Arguments = args + " " + Quote(verSrc);
                log("Сборка лаунчера: csc " + psi.Arguments);
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    string er = null;
                    System.Threading.Thread t = new System.Threading.Thread(delegate () { er = p.StandardError.ReadToEnd(); });
                    t.Start();
                    outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(); t.Join();
                    outp += er;
                    code = p.ExitCode;
                }
            }
            finally { try { File.Delete(verSrc); } catch (Exception) { } }
            log("csc: код " + code + "\n" + outp);
            output = outp;
            return code == 0;
        }

        static string Quote(string s) { return "\"" + s + "\""; }

        static string LauncherStamp(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\launcher_src.hash"); }

        // remembers which app sources the launcher exe was built from
        public static void WriteLauncherStamp(string root, string appDir)
        {
            try { File.WriteAllText(LauncherStamp(root), AppHash(appDir), new UTF8Encoding(false)); } catch (Exception) { }
        }

        // The app inside the build file (app/…) is newer than the installed one: swap the files in, rebuild exeOut.
        // Returns 0 = nothing to do (old build without app/, same hash, or this is the developer's copy outside root\GAMMA Coop\app),
        // 1 = updated, 2 = files updated but the exe could not be replaced (it is locked; tried `tries` times, 1 s apart), -1 = failed (a failure during the file swap can leave it half-done; the hash still differs, so the next build load redoes it).
        public static int UpdateApp(string zipPath, string appDir, string root, string exeOut, int tries, Action<string> log)
        {
            string appFull = System.IO.Path.GetFullPath(appDir).TrimEnd('\\');
            string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, @"GAMMA Coop\app")).TrimEnd('\\');
            if (!appFull.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase)) return 0;
            string want;
            try { using (ZipArchive z = ZipFile.OpenRead(zipPath)) want = Str(ReadManifest(z), "appHash"); }
            catch (Exception) { return 0; }
            if (want.Length == 0) return 0;
            bool same = string.Equals(want, AppHash(appDir), StringComparison.OrdinalIgnoreCase);
            if (same)
            {
                // sources already new; the exe is rebuilt only when an earlier try left it old (stamp differs)
                string st = LauncherStamp(root);
                if (!File.Exists(st) || string.Equals(File.ReadAllText(st).Trim(), want, StringComparison.OrdinalIgnoreCase)) return 0;
                log("Лаунчер собран из старых файлов — пробую пересобрать");
            }
            else
            {
                string tmpDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target), "app_new_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmpDir);
                    using (ZipArchive z = ZipFile.OpenRead(zipPath))
                        foreach (ZipArchiveEntry e in z.Entries)
                        {
                            if (!e.FullName.StartsWith("app/", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith("/")) continue;
                            string dest = Dest(tmpDir, e.FullName.Substring(4));
                            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                            using (Stream s = e.Open()) using (FileStream o = File.Create(dest)) s.CopyTo(o);
                        }
                    string newInst = System.IO.Path.Combine(tmpDir, "installer");
                    if (!Directory.Exists(newInst) || !string.Equals(AppHash(newInst), want, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("файлы приложения в сборке не совпали с контрольной суммой");
                    Dictionary<string, bool> keep = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    int changed = 0;
                    foreach (string[] f in AppFiles(newInst))
                    {
                        keep[f[1]] = true;
                        string d = System.IO.Path.Combine(target, f[1]);
                        if (File.Exists(d) && SameBytes(File.ReadAllBytes(f[0]), File.ReadAllBytes(d))) continue;   // a running .bat is not rewritten for nothing
                        CopyOne(f[0], d, root); changed++;
                    }
                    int gone = 0;
                    foreach (string[] f in AppFiles(appDir)) if (!keep.ContainsKey(f[1])) { Safety.DeleteFile(root, f[0]); gone++; }
                    log("Приложение обновлено из сборки: файлов заменено " + changed + ", убрано " + gone);
                    File.WriteAllText(LauncherStamp(root), "stale", new UTF8Encoding(false));   // the exe is not rebuilt yet
                }
                catch (Exception e) { log("Приложение из сборки не обновлено (старое осталось): " + e.Message); return -1; }
                finally { try { Safety.DeleteDir(root, tmpDir); } catch (Exception) { } }
            }
            // rebuild the exe next to the old one, then put it in place (retry: the old launcher may still be shutting down)
            string newExe = exeOut + ".new";
            string co;
            try
            {
                if (!CompileLauncher(appDir, newExe, log, out co)) { log("Лаунчер не пересобрался: " + co); return 2; }
                for (int i = 0; i < tries; i++)
                {
                    try
                    {
                        File.Copy(newExe, exeOut, true);
                        WriteLauncherStamp(root, appDir);
                        log("Лаунчер обновлён до версии сборки хоста");
                        return 1;
                    }
                    catch (Exception e)
                    {
                        log("GAMMA Coop.exe занят (" + (i + 1) + "/" + tries + "): " + e.Message);
                        // a running exe (the --net daemon) can still be renamed: move it aside, the new one takes its place
                        if (i >= 1 && i + 1 < tries && File.Exists(exeOut))
                        {
                            try
                            {
                                foreach (string old in Directory.GetFiles(System.IO.Path.GetDirectoryName(exeOut), System.IO.Path.GetFileName(exeOut) + ".old*"))
                                    try { File.Delete(old); } catch (Exception) { }
                                File.Move(exeOut, exeOut + ".old" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
                                continue;
                            }
                            catch (Exception e2) { log("Не удалось отодвинуть занятый GAMMA Coop.exe: " + e2.Message); }
                        }
                        if (i + 1 < tries) System.Threading.Thread.Sleep(1000);
                    }
                }
                log("GAMMA Coop.exe всё ещё занят — старый лаунчер оставлен, новые файлы уже на месте; обновится при следующей загрузке сборки");
                return 2;
            }
            finally { try { if (File.Exists(newExe)) File.Delete(newExe); } catch (Exception) { } }
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // IPv4 addresses of this PC's adapters that are up: Radmin VPN (26.x) first, then Hamachi (25.x), then 10/8, 172.16/12, 192.168/16
        static List<object> HostAddresses()
        {
            List<string>[] rank = new List<string>[5];
            for (int i = 0; i < rank.Length; i++) rank[i] = new List<string>();
            try
            {
                foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        byte[] b = u.Address.GetAddressBytes();
                        int r = b[0] == 26 ? 0 : b[0] == 25 ? 1 : b[0] == 10 ? 2 : (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ? 3 : (b[0] == 192 && b[1] == 168) ? 4 : -1;
                        string s = u.Address.ToString();
                        if (r >= 0 && !rank[r].Contains(s)) rank[r].Add(s);
                    }
                }
            }
            catch (Exception) { }
            List<object> res = new List<object>();
            foreach (List<string> l in rank) foreach (string s in l) res.Add(s);
            return res;
        }

        // ------------------------------------------------------------ building a build file (sender side)
        // the zip named in root\GAMMA Coop\last_saved_build.txt, opened for reading: its central directory and manifest files[] {size, sha256}.
        // Any problem -> null (a full fresh build), the reason goes to the log
        static FileStream OpenPrevBuild(string hostRoot, Action<string> log, out Dictionary<string, ZipOldEntry> dir, out Dictionary<string, string[]> man)
        {
            dir = null; man = null;
            FileStream fs = null;
            try
            {
                string lf = System.IO.Path.Combine(hostRoot, @"GAMMA Coop\last_saved_build.txt");
                if (!File.Exists(lf)) { log("Прошлой сборки нет — сжимаю всё заново"); return null; }
                string zp = File.ReadAllText(lf, Encoding.UTF8).Trim();
                if (zp.Length == 0 || !File.Exists(zp)) { log("Прошлая сборка не найдена (" + zp + ") — сжимаю всё заново"); return null; }
                fs = new FileStream(zp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Dictionary<string, ZipOldEntry> d = FastZipReader.ReadDirectory(fs);
                Dictionary<string, string[]> m = new Dictionary<string, string[]>(StringComparer.Ordinal);
                ZipOldEntry me;
                if (!d.TryGetValue("manifest.json", out me)) throw new Exception("нет manifest.json");
                string json;
                using (ZipArchive za = new ZipArchive(new FileStream(zp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), ZipArchiveMode.Read))
                using (StreamReader sr = new StreamReader(za.GetEntry("manifest.json").Open(), Encoding.UTF8)) json = sr.ReadToEnd();
                Dictionary<string, object> mj = Ser().Deserialize<Dictionary<string, object>>(json);
                foreach (object o in (System.Collections.IEnumerable)mj["files"])
                {
                    Dictionary<string, object> f = (Dictionary<string, object>)o;
                    m[(string)f["path"]] = new string[] { Convert.ToInt64(f["size"], CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture), (string)f["sha256"] };
                }
                dir = d; man = m;
                log("Прошлая сборка: " + zp + " (" + m.Count + " файлов в списке)");
                return fs;
            }
            catch (Exception ex)
            {
                if (fs != null) fs.Dispose();
                dir = null; man = null;
                log("Прошлую сборку использовать нельзя (" + ex.Message + ") — сжимаю всё заново");
                return null;
            }
        }

        static string HashFile(string path, Func<bool> aborted)
        {
            byte[] buf = new byte[81920];
            using (SHA256 h = SHA256.Create())
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int n;
                while ((n = f.Read(buf, 0, buf.Length)) > 0)
                {
                    if (aborted != null && aborted()) throw new OperationCanceledException();
                    h.TransformBlock(buf, 0, n, null, 0);
                }
                h.TransformFinalBlock(buf, 0, 0);
                return Hex(h.Hash);
            }
        }

        // source full path -> {size, LastWriteTimeUtc ticks, sha256}; a missing / broken file = empty cache
        static Dictionary<string, string[]> LoadHashCache(string path)
        {
            Dictionary<string, string[]> r = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string[] p = line.Split('\t');
                        if (p.Length == 4 && p[3].Length == 64) r[p[0]] = new string[] { p[1], p[2], p[3] };
                    }
            }
            catch (Exception) { r.Clear(); }
            return r;
        }

        static void SaveHashCache(string path, Dictionary<string, string[]> c)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, string[]> kv in c) sb.Append(kv.Key).Append('\t').Append(kv.Value[0]).Append('\t').Append(kv.Value[1]).Append('\t').Append(kv.Value[2]).Append("\r\n");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                string tmpc = path + ".tmp";
                File.WriteAllText(tmpc, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmpc, path);
            }
            catch (Exception) { }
        }

        // hostRoot = folder with GAMMA\ModOrganizer.exe and ANOMALY\bin. Returns "files|bytes".
        public static string Build(string hostRoot, string outZip, Action<string> log, string passportDir)
        {
            return Build(hostRoot, outZip, log, passportDir, null, null);
        }

        public static string Build(string hostRoot, string outZip, Action<string> log, string passportDir, Action<double, string> prog, Func<bool> aborted)
        {
            return Build(hostRoot, outZip, log, passportDir, prog, aborted, null);
        }

        // profile = MO2 profile to build from (null = the one selected in MO2)
        public static string Build(string hostRoot, string outZip, Action<string> log, string passportDir, Action<double, string> prog, Func<bool> aborted, string profile)
        {
            return Build(hostRoot, outZip, log, passportDir, prog, aborted, profile, null);
        }

        // appDir != null: the installer's own files go into the zip as app/… (+ appHash in manifest.json) so a friend's app can update itself
        public static string Build(string hostRoot, string outZip, Action<string> log, string passportDir, Action<double, string> prog, Func<bool> aborted, string profile, string appDir)
        {
            string gamma =System.IO.Path.Combine(hostRoot, "GAMMA");
            string anomaly = System.IO.Path.Combine(hostRoot, "ANOMALY");
            if (string.IsNullOrEmpty(profile) || !ValidName(profile)) profile = ActiveProfile(gamma);
            log("Сборка из профиля MO2: " + profile);
            string ml = System.IO.Path.Combine(gamma, @"profiles\" + profile + @"\modlist.txt");
            List<string> names = new List<string>();     // entry names
            List<string> srcs = new List<string>();      // source files
            List<string> missing = new List<string>();
            List<string> mods = new List<string>();      // mods that really go into the build

            if (!File.Exists(ml)) throw new Exception("Не найден список модов профиля " + profile + ": " + ml);
            foreach (string m in CustomMods(ml, passportDir))
            {
                string dir = System.IO.Path.Combine(gamma, @"mods\" + m);
                if (!Directory.Exists(dir)) { log("Мод «" + m + "» включён в списке, но папки у него нет — пропускаю"); continue; }
                int before = names.Count;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(dir.Length + 1);
                    if (m == "Discord RPC" && string.Equals(System.IO.Path.GetFileName(rel), "rpc.py", StringComparison.OrdinalIgnoreCase)) continue;
                    if (rel.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;   // runtime logs (voice/voice.log, bridge/bridge.log)
                    names.Add("mods/" + m + "/" + rel.Replace('\\', '/')); srcs.Add(f);
                }
                if (names.Count == before) { log("Мод «" + m + "» пустой — пропускаю"); continue; }
                mods.Add(m);
            }
            if (mods.Count == 0) throw new Exception("В профиле " + profile + " нет включённых модов, которых нет в стандартной G.A.M.M.A. — собирать нечего.");
            foreach (string b in BinFiles)
            {
                string f = System.IO.Path.Combine(anomaly, @"bin\" + b);
                if (!File.Exists(f)) { missing.Add(f); continue; }
                names.Add("anomaly/bin/" + b); srcs.Add(f);
            }
            string gd = System.IO.Path.Combine(anomaly, "gamedata");
            if (!Directory.Exists(gd)) missing.Add(gd);
            else foreach (string f in Directory.GetFiles(gd, "*", SearchOption.AllDirectories))
                { names.Add("anomaly/gamedata/" + f.Substring(gd.Length + 1).Replace('\\', '/')); srcs.Add(f); }
            names.Add("profile/modlist.txt"); srcs.Add(ml);
            string mm = System.IO.Path.Combine(passportDir, "modpack_maker_list.txt");
            if (File.Exists(mm)) { names.Add("passport/modpack_maker_list.txt"); srcs.Add(mm); }
            // text configs of ALL other enabled mods: xrRazom refuses a join when they differ, and stock mods are downloaded in their newest version
            {
                HashSet<string> skipCfg = new HashSet<string>(CustomMods(ml, passportDir), StringComparer.OrdinalIgnoreCase);
                skipCfg.Add(McmModName); skipCfg.Add(CoopMcmMod);
                int cfgN = 0; long cfgB = 0;
                foreach (string m in Integrity.EnabledMods(ml))
                {
                    if (skipCfg.Contains(m) || !ValidName(m)) continue;
                    string gdm = System.IO.Path.Combine(gamma, @"mods\" + m + @"\gamedata");
                    if (!Directory.Exists(gdm)) continue;
                    string mdir = System.IO.Path.Combine(gamma, @"mods\" + m);
                    foreach (string f in Directory.GetFiles(gdm, "*", SearchOption.AllDirectories))
                    {
                        string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".ltx" && ext != ".script" && ext != ".xml") continue;
                        names.Add("configs/" + m + "/" + f.Substring(mdir.Length + 1).Replace('\\', '/')); srcs.Add(f);
                        cfgN++;
                        try { cfgB += new FileInfo(f).Length; } catch (Exception) { }
                    }
                }
                log("Настройки модов хоста (ltx/script/xml): файлов " + cfgN + ", " + (cfgB / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " МБ");
            }
            if (missing.Count > 0) throw new Exception("Не найдено у хоста:\n  " + string.Join("\n  ", missing.ToArray()));

            // optional: key bindings of the sender (generated into a temp folder, packed like any other file)
            string kdir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gc_keys_" + Guid.NewGuid().ToString("N"));
            bool hasKeys = false;
            try
            {
                string ul = System.IO.Path.Combine(anomaly, @"appdata\user.ltx");
                string binds = File.Exists(ul) ? ExtractUserBinds(Latin.GetString(File.ReadAllBytes(ul))) : "";
                string af = FindMcmFile(gamma, anomaly, ml);
                string mk = af != null ? ExtractMcmKeys(Latin.GetString(File.ReadAllBytes(af))) : "";
                Directory.CreateDirectory(kdir);
                if (binds.Length > 0)
                {
                    string kf = System.IO.Path.Combine(kdir, "user_binds.txt"); File.WriteAllBytes(kf, Latin.GetBytes(binds + "\n"));
                    names.Add("keybinds/user_binds.txt"); srcs.Add(kf); hasKeys = true;
                }
                if (mk.Length > 0)
                {
                    string kf = System.IO.Path.Combine(kdir, "mcm_keys.txt"); File.WriteAllBytes(kf, Latin.GetBytes(mk + "\n"));
                    names.Add("keybinds/mcm_keys.txt"); srcs.Add(kf); hasKeys = true;
                }
                log("Клавиши: user.ltx " + (binds.Length > 0 ? "есть" : "нет") + ", MCM " + (mk.Length > 0 ? af : "нет"));
                // the host's whole MCM settings: different MCM values between players cause desyncs
                if (af != null) { names.Add(HostMcmEntry); srcs.Add(af); log("Настройки MCM хоста: " + af); }
            }
            catch (Exception ex) { log("Клавиши в сборку не попали: " + ex.Message); }

            long grand = 0;
            foreach (string s in srcs) { try { grand += new FileInfo(s).Length; } catch (Exception) { } }
            Dictionary<string, string> commits = GammaCommits(gamma, PassportRepos(passportDir));

            string tmp = outZip + ".tmp";
            string outDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outZip));
            Directory.CreateDirectory(outDir);
            if (File.Exists(tmp)) Safety.DeleteFile(outDir, tmp, false);
            List<object> manifestFiles = new List<object>();
            List<string> idLines = new List<string>();
            long bytes = 0;
            FileStream oldFs = null;
            try
            {
                // previous build: unchanged files are copied from it without deflating them again
                Dictionary<string, ZipOldEntry> oldDir = null;
                Dictionary<string, string[]> oldMan = null;   // path -> {size, sha256}
                oldFs = OpenPrevBuild(hostRoot, log, out oldDir, out oldMan);
                string cachePath = System.IO.Path.Combine(hostRoot, @"GAMMA Coop\build_hash_cache.tsv");
                Dictionary<string, string[]> cacheOld = LoadHashCache(cachePath), cacheNew = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                int rawN = 0, freshN = 0; long rawB = 0, freshB = 0;
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                List<string> written = new List<string>();
                using (FastZipWriter z = new FastZipWriter(new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20)))
                {
                    for (int i = 0; i < names.Count; i++)
                    {
                        FileInfo fi = new FileInfo(srcs[i]);
                        long flen = fi.Length, ticks = fi.LastWriteTimeUtc.Ticks;
                        DateTime lw = fi.LastWriteTime;
                        string[] ch;
                        string sha = null;
                        if (cacheOld.TryGetValue(srcs[i], out ch) && ch[0] == flen.ToString(CultureInfo.InvariantCulture) && ch[1] == ticks.ToString(CultureInfo.InvariantCulture)) sha = ch[2];
                        ZipOldEntry oe = null; string[] om = null;
                        bool canRaw = oldDir != null && oldMan.TryGetValue(names[i], out om) && om[0] == flen.ToString(CultureInfo.InvariantCulture) && oldDir.TryGetValue(names[i], out oe) && oe.USize == flen;
                        string label;
                        if (canRaw)
                        {
                            if (sha == null) sha = HashFile(srcs[i], aborted);
                            canRaw = string.Equals(sha, om[1], StringComparison.OrdinalIgnoreCase);
                        }
                        long size;
                        if (canRaw)
                        {
                            z.AddRaw(names[i], oe, oldFs, lw, aborted);
                            size = flen; rawN++; rawB += size; label = "беру готовое из прошлой сборки: ";
                        }
                        else
                        {
                            sha = z.AddFile(names[i], srcs[i], lw, aborted, out size);
                            freshN++; freshB += size; label = "сжимаю файлы: ";
                        }
                        if (!srcs[i].StartsWith(kdir, StringComparison.OrdinalIgnoreCase))
                            cacheNew[srcs[i]] = new string[] { size.ToString(CultureInfo.InvariantCulture), ticks.ToString(CultureInfo.InvariantCulture), sha };
                        written.Add(names[i]);
                        Dictionary<string, object> fd = new Dictionary<string, object>();
                        fd["path"] = names[i]; fd["size"] = size; fd["sha256"] = sha;
                        manifestFiles.Add(fd);
                        idLines.Add(names[i] + ":" + sha);
                        bytes += size;
                        if (prog != null) prog(grand > 0 ? Math.Min(1.0, (double)bytes / grand) : 1.0, label + (i + 1) + " / " + names.Count);
                        if (i % 200 == 0 || i == names.Count - 1) log("  " + (i + 1) + " / " + names.Count + " файлов");
                    }
                    idLines.Sort(StringComparer.Ordinal);
                    string appHash = null;
                    if (appDir != null)
                    {
                        // not in "files": older installers ignore it. It does go into buildId (below), so an app-only change is a new build for the friends
                        List<string[]> af = AppFiles(appDir);
                        long ab = 0;
                        foreach (string[] f in af)
                        {
                            byte[] data = File.ReadAllBytes(f[0]);
                            string an = "app/" + f[1].Replace('\\', '/');
                            z.AddBytes(an, data, DateTime.Now); written.Add(an);
                            ab += data.Length;
                        }
                        appHash = AppHash(appDir);
                        log("Приложение в сборке: файлов " + af.Count + ", " + (ab / 1024) + " КБ, хэш " + appHash.Substring(0, 8));
                    }
                    string buildId;
                    using (SHA256 h = SHA256.Create()) buildId = Hex(h.ComputeHash(new UTF8Encoding(false).GetBytes(string.Join("\n", idLines.ToArray())))).Substring(0, 12);
                    // app changed (the host self-updated) -> new id, so friends pull the build again; appDir == null keeps the plain files id
                    if (appHash != null)
                        using (SHA1 h1 = SHA1.Create()) buildId = Hex(h1.ComputeHash(new UTF8Encoding(false).GetBytes(buildId + appHash))).Substring(0, 12);

                    Dictionary<string, object> man = new Dictionary<string, object>();
                    man["format"] = 3;
                    man["build"] = BuildName; man["xrrazom"] = XrrazomVer;
                    man["buildId"] = buildId;
                    man["created"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                    man["sourceComputer"] = Environment.MachineName;
                    man["hostAddresses"] = HostAddresses();
                    man["syncPort"] = 27070;
                    man["profile"] = profile;
                    if (hasKeys) man["hasKeybinds"] = true;
                    if (appHash != null) man["appHash"] = appHash;
                    string appVer = AppVersion(appDir ?? Finder.AppDir);
                    if (appVer != "?") man["appVersion"] = appVer;
                    man["mods"] = new List<object>(mods.ToArray());
                    Dictionary<string, object> g = new Dictionary<string, object>();
                    foreach (KeyValuePair<string, string> kv in commits) g[kv.Key] = kv.Value;
                    man["gamma"] = g;
                    Dictionary<string, object> pd = ReadJson(System.IO.Path.Combine(passportDir, "passport.json")) ?? new Dictionary<string, object>();
                    Dictionary<string, object> pr = new Dictionary<string, object>();
                    Dictionary<string, object> old = pd.ContainsKey("repos") ? pd["repos"] as Dictionary<string, object> : null;
                    if (old != null) foreach (KeyValuePair<string, object> kv in old) pr[kv.Key] = kv.Value;
                    foreach (KeyValuePair<string, string> kv in commits) pr[kv.Key] = kv.Value;   // the real versions beat the installer's pins
                    pd["repos"] = pr;
                    man["passport"] = pd;
                    man["files"] = manifestFiles;
                    // the host's file list of ALL enabled mods (not only the custom ones): the friend's integrity check compares against it
                    log("Список файлов всех включённых модов (для проверки целостности)…");
                    string fmText = Integrity.BuildManifestText(gamma, Integrity.EnabledMods(ml), log, prog, aborted);
                    z.AddBytes(Integrity.ManifestEntry, new UTF8Encoding(false).GetBytes(fmText), DateTime.Now); written.Add(Integrity.ManifestEntry);
                    z.AddBytes("manifest.json", new UTF8Encoding(false).GetBytes(Ser().Serialize(man)), DateTime.Now); written.Add("manifest.json");
                    z.Finish();
                }
                if (oldFs != null) { oldFs.Dispose(); oldFs = null; }
                // cheap sanity check of what was written
                using (ZipArchive chk = ZipFile.OpenRead(tmp))
                {
                    if (chk.Entries.Count != written.Count) throw new Exception("Сборка записана с ошибкой: записей " + chk.Entries.Count + " вместо " + written.Count);
                    for (int i = 0; i < written.Count; i++)
                        if (chk.Entries[i].FullName != written[i]) throw new Exception("Сборка записана с ошибкой: запись " + (i + 1) + " — " + chk.Entries[i].FullName + " вместо " + written[i]);
                }
                log("Из прошлой сборки взято готовым: " + rawN + " файлов (" + (rawB / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " МБ), сжато заново: " + freshN + " файлов ("
                    + (freshB / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " МБ), за " + (sw.ElapsedMilliseconds / 1000) + " с");
                SaveHashCache(cachePath, cacheNew);
                if (File.Exists(outZip)) Safety.DeleteFile(outDir, outZip, false);
                File.Move(tmp, outZip);
                MarkHost(hostRoot, profile, log);
            }
            catch (Exception)
            {
                if (oldFs != null) oldFs.Dispose();
                try { if (File.Exists(tmp)) Safety.DeleteFile(outDir, tmp, false); } catch (Exception) { }
                try { Safety.DeleteDir(System.IO.Path.GetTempPath(), kdir, false); } catch (Exception) { }
                throw;
            }
            try { Safety.DeleteDir(System.IO.Path.GetTempPath(), kdir, false); } catch (Exception) { }
            return names.Count + "|" + bytes;
        }
    }
}
