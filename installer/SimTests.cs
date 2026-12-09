using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    // -Simulate only: checks of the integrity check, repair files and the [U] backup / rollback on a synthetic game folder
    // (real files in a temp folder, removed at the end; nothing outside it is touched)
    public partial class App
    {
        static void WF(string root, string rel, string text)
        {
            string f = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, text, new UTF8Encoding(false));
        }

        // a small game folder: 4 enabled mods, one disabled, one separator, the per-user MCM mod
        static void MakeTree(string d)
        {
            WF(d, @"GAMMA\ModOrganizer.exe", "x");
            WF(d, @"ANOMALY\bin\AnomalyDX9.exe", "x");
            WF(d, @"GAMMA\ModOrganizer.ini", "[General]\r\nselected_profile=@ByteArray(G.A.M.M.A)\r\n");
            WF(d, @"GAMMA\profiles\G.A.M.M.A\modlist.txt", "# list\r\n+ModA\r\n+ModB\r\n+ModC\r\n+ModD\r\n-Off\r\n+Sec_separator\r\n");
            WF(d, @"GAMMA\mods\ModA\gamedata\configs\a.ltx", "[a]\r\n#include \"inc_a.ltx\"\r\n");
            WF(d, @"GAMMA\mods\ModA\gamedata\configs\inc_a.ltx", "[inc]\r\nx=1\r\n");
            WF(d, @"GAMMA\mods\ModA\gamedata\scripts\s.script", "print('a')\r\n");
            WF(d, @"GAMMA\mods\ModA\meta.ini", "[General]\r\nmodid=1\r\n");
            WF(d, @"GAMMA\mods\ModB\gamedata\b.xml", "<b/>\r\n");
            byte[] big = new byte[100000];
            new Random(7).NextBytes(big);
            Directory.CreateDirectory(Path.Combine(d, @"GAMMA\mods\ModB\gamedata\textures"));
            File.WriteAllBytes(Path.Combine(d, @"GAMMA\mods\ModB\gamedata\textures\big.dds"), big);
            WF(d, @"GAMMA\mods\ModC\gamedata\c.ltx", "[c]\r\nv=1\r\n");
            WF(d, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=AAAA\r\n");
            WF(d, @"GAMMA\mods\Off\gamedata\o.ltx", "[o]\r\n");
            WF(d, @"GAMMA\mods\Sec_separator\meta.ini", "[General]\r\n");
            WF(d, @"GAMMA\mods\" + Coop.McmModName + @"\gamedata\configs\axr_options.ltx", "personal=1\r\n");
        }

        // relative path -> "size:sha1" of every file, except GAMMA Coop (the installer's own folder)
        static Dictionary<string, string> TreeSig(string dir)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string pre = new DirectoryInfo(dir).FullName.TrimEnd('\\') + "\\";
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(pre.Length);
                if (rel.StartsWith(@"GAMMA Coop\", StringComparison.OrdinalIgnoreCase)) continue;
                using (SHA1 h = SHA1.Create())
                using (FileStream fs = File.OpenRead(f))
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (byte x in h.ComputeHash(fs)) sb.Append(x.ToString("x2"));
                    r[rel] = new FileInfo(f).Length + ":" + sb;
                }
            }
            return r;
        }

        static string SameSig(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            foreach (KeyValuePair<string, string> kv in a)
            {
                string v;
                if (!b.TryGetValue(kv.Key, out v)) return "после: нет файла " + kv.Key;
                if (v != kv.Value) return "после: другой файл " + kv.Key;
            }
            foreach (string k in b.Keys) if (!a.ContainsKey(k)) return "после: лишний файл " + k;
            return null;
        }

        static string TFail(string why) { return "FAIL: " + why; }

        static ModProblem Find(IntegrityResult r, string name)
        {
            foreach (ModProblem p in r.Bad) if (p.Name == name) return p;
            return null;
        }

        string TestIntegrity(string tmp)
        {
            string h = Path.Combine(tmp, "int");
            MakeTree(h);
            string gamma = Path.Combine(h, "GAMMA");
            List<string> mods = Integrity.EnabledMods(Path.Combine(gamma, @"profiles\G.A.M.M.A\modlist.txt"));
            if (mods.Count != 4) return TFail("включённых модов " + mods.Count + " вместо 4");
            string text = Integrity.BuildManifestText(gamma, mods, null, null, null);
            FileManifest m = Integrity.ParseManifest(text);
            if (!m.Complete || m.Mods.Count != 4 || m.Count != 7) return TFail("список файлов: модов " + m.Mods.Count + ", файлов " + m.Count);
            if (text.Contains("meta.ini") || text.Contains("axr_options")) return TFail("в списке есть meta.ini или личный мод");
            // the list travels inside a zip
            string zp = Path.Combine(tmp, "b.zip");
            using (ZipArchive z = ZipFile.Open(zp, ZipArchiveMode.Create))
            using (StreamWriter w = new StreamWriter(z.CreateEntry(Integrity.ManifestEntry).Open(), new UTF8Encoding(false))) w.Write(text);
            FileManifest m2 = Integrity.ReadManifestFile(zp);
            if (m2 == null || m2.Count != 7) return TFail("список из zip не прочитан");
            IntegrityResult ok = Integrity.CheckManifest(h, m, null, null);
            if (!ok.Ok || ok.ModsChecked != 4 || ok.FilesChecked != 7) return TFail("целая папка не прошла проверку: " + ok.Line());
            WF(h, @"GAMMA\mods\ModA\meta.ini", "[General]\r\nmodid=2\r\n");
            WF(h, @"GAMMA\mods\ModB\gamedata\extra.txt", "extra");
            IntegrityResult ok2 = Integrity.CheckManifest(h, m, null, null);
            if (!ok2.Ok || ok2.Extra != 1) return TFail("meta.ini / лишний файл не должны ломать проверку: " + ok2.Line() + " extra " + ok2.Extra);
            // an extra file under gamedata\configs\ does (xrRazom fingerprints every config)
            string xcfg = Path.Combine(h, @"GAMMA\mods\ModB\gamedata\configs\mod_system_z_x.ltx");
            WF(h, @"GAMMA\mods\ModB\gamedata\configs\mod_system_z_x.ltx", "x=1\r\n");
            IntegrityResult okc = Integrity.CheckManifest(h, m, null, null);
            ModProblem bc = Find(okc, "ModB");
            if (okc.Ok || okc.ExtraConfigs != 1 || bc == null || bc.ExtraConfigs.Count != 1 || bc.NeedsHost) return TFail("лишний файл настроек не сделал проверку проблемной: " + okc.Line() + " настроек " + okc.ExtraConfigs);
            File.Delete(xcfg);
            // break four mods in four different ways
            File.Delete(Path.Combine(h, @"GAMMA\mods\ModA\gamedata\configs\inc_a.ltx"));
            using (FileStream fs = new FileStream(Path.Combine(h, @"GAMMA\mods\ModB\gamedata\textures\big.dds"), FileMode.Append)) fs.WriteByte(1);
            Directory.Delete(Path.Combine(h, @"GAMMA\mods\ModC"), true);
            WF(h, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=BBBB\r\n");
            IntegrityResult bad = Integrity.CheckManifest(h, m, null, null);
            ModProblem a = Find(bad, "ModA"), b = Find(bad, "ModB"), c = Find(bad, "ModC"), d = Find(bad, "ModD");
            if (bad.Ok || bad.Bad.Count != 4 || a == null || b == null || c == null || d == null) return TFail("не нашёл все 4 поломки: " + bad.Bad.Count);
            if (a.Missing != 1 || b.Size != 1 || !c.FolderMissing || d.Hash != 1) return TFail("не тот тип поломки: A.missing " + a.Missing + " B.size " + b.Size + " C.folder " + c.FolderMissing + " D.hash " + d.Hash);
            // the report: file in the game folder (BOM, names in the marked section) + a copy for the friend
            string rep = Path.Combine(tmp, @"rep\integrity_report.txt"), dl = Path.Combine(tmp, "dl");
            Integrity.SaveReport(h, bad, rep, dl, null);
            string[] cp = Directory.Exists(dl) ? Directory.GetFiles(dl, "GAMMA_Coop_report_*.txt") : new string[0];
            if (!File.Exists(rep) || cp.Length != 1) return TFail("отчёт или его копия не записаны");
            byte[] head = new byte[3];
            using (FileStream fs = File.OpenRead(rep)) fs.Read(head, 0, 3);
            if (head[0] != 0xEF || head[1] != 0xBB || head[2] != 0xBF) return TFail("отчёт без BOM");
            List<string> names = Integrity.ReadReportMods(cp[0]);
            if (names.Count != 4 || !names.Contains("ModC")) return TFail("имена модов из отчёта: " + string.Join("|", names.ToArray()));
            // no host list: only the local sanity check; an intact folder passes, a misplaced include / an empty folder do not
            string h2 = Path.Combine(tmp, "int2");
            MakeTree(h2);
            IntegrityResult l1 = Integrity.CheckLocal(h2, null, null);
            if (!l1.Ok || l1.Mode != "local") return TFail("локальная проверка целой папки: " + l1.Line());
            Directory.CreateDirectory(Path.Combine(h2, @"GAMMA\mods\ModA\gamedata\configs\sub"));
            File.Move(Path.Combine(h2, @"GAMMA\mods\ModA\gamedata\configs\inc_a.ltx"), Path.Combine(h2, @"GAMMA\mods\ModA\gamedata\configs\sub\inc_a.ltx"));
            Directory.Delete(Path.Combine(h2, @"GAMMA\mods\ModD"), true);
            Directory.CreateDirectory(Path.Combine(h2, @"GAMMA\mods\ModD"));
            Directory.Delete(Path.Combine(h2, @"GAMMA\mods\ModC"), true);
            IntegrityResult l2 = Integrity.CheckLocal(h2, null, null);
            ModProblem la = Find(l2, "ModA"), ld = Find(l2, "ModD"), lc = Find(l2, "ModC");
            if (la == null || la.Includes != 1 || ld == null || !ld.Empty || lc == null || !lc.FolderMissing) return TFail("локальная проверка не нашла поломки: " + l2.Bad.Count);
            return "OK";
        }

        string TestRepair(string tmp)
        {
            string host = Path.Combine(tmp, "host"), friend = Path.Combine(tmp, "friend");
            MakeTree(host); MakeTree(friend);
            FileManifest m = Integrity.ParseManifest(Integrity.BuildManifestText(Path.Combine(host, "GAMMA"), Integrity.EnabledMods(Path.Combine(host, @"GAMMA\profiles\G.A.M.M.A\modlist.txt")), null, null, null));
            File.Delete(Path.Combine(friend, @"GAMMA\mods\ModA\gamedata\configs\inc_a.ltx"));
            WF(friend, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=BBBB\r\n");
            Directory.Delete(Path.Combine(friend, @"GAMMA\mods\ModC"), true);
            IntegrityResult before = Integrity.CheckManifest(friend, m, null, null);
            if (before.Bad.Count != 3) return TFail("у друга поломок " + before.Bad.Count + " вместо 3");
            string zip = Path.Combine(tmp, @"out\" + Coop.NewRepairName());
            int n = Coop.BuildRepair(host, before.BadNames(), zip, delegate (string s) { }, null, null);
            RepairInfo ri = Coop.ProbeRepair(zip);
            if (n != 3 || ri == null || ri.Mods.Count != 3) return TFail("файл починки: модов " + n);
            if (Coop.ProbeRepair(Path.Combine(tmp, "b.zip")) != null) return TFail("обычный zip принят за файл починки");
            if (Coop.RepairApplied(friend, zip)) return TFail("файл починки уже числится применённым");
            // a stop in the middle of unpacking: the old folders come back untouched
            Dictionary<string, string> sigBefore = TreeSig(friend);
            int calls = 0, verifyCalls = 0;
            using (ZipArchive z = ZipFile.OpenRead(zip)) verifyCalls = z.Entries.Count - 1;
            bool done = Coop.ApplyRepair(zip, friend, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return ++calls > verifyCalls + 2; });
            string diff = SameSig(sigBefore, TreeSig(friend));
            if (done || diff != null) return TFail("остановка посреди починки: " + (done ? "вернул true" : diff));
            // the real thing
            if (!Coop.ApplyRepair(zip, friend, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return false; })) return TFail("починка вернула false");
            Dictionary<string, string> hs = TreeSig(Path.Combine(host, @"GAMMA\mods")), fs2 = TreeSig(Path.Combine(friend, @"GAMMA\mods"));
            string d3 = SameSig(hs, fs2);
            if (d3 != null) return TFail("после починки моды не совпали с хостом: " + d3);
            IntegrityResult after = Integrity.CheckManifest(friend, m, null, null);
            if (!after.Ok) return TFail("после починки проверка не прошла: " + after.Line());
            bool inBackup = false;
            foreach (string bd in Directory.GetDirectories(Path.Combine(friend, @"GAMMA Coop\backup"))) if (File.Exists(Path.Combine(bd, @"GAMMA\mods\ModD\gamedata\d.ltx"))) inBackup = true;
            if (!inBackup) return TFail("старый мод не лежит в резерве");
            if (!Coop.RepairApplied(friend, zip)) return TFail("применённый файл не записан в applied_repairs.txt");
            return "OK";
        }

        // ------------------------------------------------------------ Alpha 5: light repair + extra config files
        // like TreeSig, but through \\?\ paths (deep files); the installer's own folder is left out
        static Dictionary<string, string> TreeSigL(string dir)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string pre = new DirectoryInfo(dir).FullName.TrimEnd('\\') + "\\";
            foreach (FileInfo fi in new DirectoryInfo(LongPath.P(pre.TrimEnd('\\'))).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                string rel = LongPath.Strip(fi.FullName).Substring(pre.Length);
                if (rel.StartsWith(@"GAMMA Coop\", StringComparison.OrdinalIgnoreCase)) continue;
                using (SHA1 h = SHA1.Create())
                using (FileStream fs = new FileStream(LongPath.P(LongPath.Strip(fi.FullName)), FileMode.Open, FileAccess.Read))
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (byte x in h.ComputeHash(fs)) sb.Append(x.ToString("x2"));
                    r[rel] = fi.Length + ":" + sb;
                }
            }
            return r;
        }

        static void WBL(string file, byte[] data)
        {
            Directory.CreateDirectory(LongPath.P(LongPath.Parent(file)));
            File.WriteAllBytes(LongPath.P(file), data);
        }

        static byte[] RBL(string file) { return File.ReadAllBytes(LongPath.P(file)); }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static byte[] Rnd(int n, int seed) { byte[] b = new byte[n]; new Random(seed).NextBytes(b); return b; }

        // host: ModA has 5 more scripts. friend (MakeTree + damage): ModA lacks them, ModB big.dds is one byte longer + extra texture x.dds,
        // ModC has an extra config, ModD d.ltx has other text
        static void A5Fixture(string tmp, string name, out string host, out string friend, out FileManifest m)
        {
            host = Path.Combine(tmp, name + "_host"); friend = Path.Combine(tmp, name + "_friend");
            MakeTree(host); MakeTree(friend);
            for (int i = 1; i <= 5; i++) WF(host, @"GAMMA\mods\ModA\gamedata\scripts\f" + i + ".script", "print(" + i + ")\r\n");
            m = Integrity.ParseManifest(Integrity.BuildManifestText(Path.Combine(host, "GAMMA"), Integrity.EnabledMods(Path.Combine(host, @"GAMMA\profiles\G.A.M.M.A\modlist.txt")), null, null, null));
            using (FileStream fs = new FileStream(Path.Combine(friend, @"GAMMA\mods\ModB\gamedata\textures\big.dds"), FileMode.Append)) fs.WriteByte(1);
            WF(friend, @"GAMMA\mods\ModB\gamedata\textures\x.dds", "xx");
            WF(friend, @"GAMMA\mods\ModC\gamedata\configs\mod_system_z_test.ltx", "x=1\r\n");
            WF(friend, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=BBBB\r\n");
        }

        const string A5Cfg = "gamedata/configs/mod_system_z_test.ltx";

        static string A5Join(List<RepairItem> l)
        {
            List<string> s = new List<string>();
            foreach (RepairItem it in l) s.Add((it.Remove ? "-" : "+") + it.Mod + "|" + it.Rel);
            s.Sort(StringComparer.Ordinal);
            return string.Join(";", s.ToArray());
        }

        string TestA5Report(string tmp)
        {
            string host, friend; FileManifest m;
            A5Fixture(tmp, "a5r", out host, out friend, out m);
            IntegrityResult res = Integrity.CheckManifest(friend, m, null, null);
            ModProblem a = Find(res, "ModA"), b = Find(res, "ModB"), c = Find(res, "ModC"), d = Find(res, "ModD");
            if (res.Ok || res.Bad.Count != 4 || a == null || b == null || c == null || d == null) return TFail("плохих модов " + res.Bad.Count);
            if (a.Files.Count != 5 || a.Missing != 5 || a.Examples.Count != 3) return TFail("ModA: файлов " + a.Files.Count + ", примеров " + a.Examples.Count + " (надо 5 и 3)");
            if (b.Files.Count != 1 || b.Size != 1 || b.ExtraConfigs.Count != 0 || b.Extra != 1) return TFail("ModB: размер " + b.Size + ", лишние настройки " + b.ExtraConfigs.Count + ", лишних " + b.Extra);
            if (c.ExtraConfigs.Count != 1 || c.ExtraConfigs[0] != A5Cfg || c.Files.Count != 0 || c.NeedsHost || !c.What().Contains("лишние файлы настроек: 1")) return TFail("ModC: лишних настроек " + c.ExtraConfigs.Count + " / " + c.What());
            if (d.Files.Count != 1 || d.Hash != 1) return TFail("ModD: " + d.What());
            if (res.ExtraConfigs != 1 || res.Extra != 2 || !res.HasFileProblems) return TFail("итог: настроек " + res.ExtraConfigs + ", лишних " + res.Extra);
            if (string.Join(",", res.HostNames().ToArray()) != "ModA,ModB,ModD") return TFail("имена для хоста: " + string.Join(",", res.HostNames().ToArray()));
            // a lone extra config alone makes the check fail; the texture alone does not (TestIntegrity)
            string rep = Path.Combine(tmp, @"a5r_out\integrity_report.txt"), dl = Path.Combine(tmp, "a5r_dl");
            Integrity.SaveReport(friend, res, rep, dl, null);
            string[] cp = Directory.Exists(dl) ? Directory.GetFiles(dl, "GAMMA_Coop_report_*.txt") : new string[0];
            if (!File.Exists(rep) || cp.Length != 1) return TFail("отчёт или копия не записаны");
            string txt = File.ReadAllText(cp[0], Encoding.UTF8);
            if (!txt.Contains("xrRazom")) return TFail("в отчёте нет «xrRazom»");
            int iB = txt.IndexOf(Integrity.ReportBegin), iE = txt.IndexOf(Integrity.ReportEnd), iX = txt.IndexOf(Integrity.ExtrasBegin), iF = txt.IndexOf(Integrity.FilesBegin);
            if (iB < 0 || iE < iB || iX < iE || iF < iX) return TFail("порядок разделов: " + iB + " " + iE + " " + iX + " " + iF);
            if (!txt.Contains(@"ModC\gamedata\configs\mod_system_z_test.ltx") || !txt.Contains(@"+ ModA\gamedata\scripts\f5.script") || !txt.Contains(@"- ModC\gamedata\configs\mod_system_z_test.ltx")) return TFail("в отчёте нет строк файлов");
            List<RepairItem> items = Integrity.ReadReportFiles(cp[0]);
            string want = "+ModA|gamedata/scripts/f1.script;+ModA|gamedata/scripts/f2.script;+ModA|gamedata/scripts/f3.script;+ModA|gamedata/scripts/f4.script;+ModA|gamedata/scripts/f5.script;"
                + "+ModB|gamedata/textures/big.dds;+ModD|gamedata/d.ltx;-ModC|" + A5Cfg;
            List<string> w = new List<string>(want.Split(';'));
            w.Sort(StringComparer.Ordinal);
            if (items == null || A5Join(items) != string.Join(";", w.ToArray())) return TFail("список файлов из отчёта: " + (items == null ? "null" : A5Join(items)));
            List<string> names = Integrity.ReadReportMods(cp[0]);
            if (string.Join(",", names.ToArray()) != "ModA,ModB,ModC,ModD") return TFail("ReadReportMods: " + string.Join(",", names.ToArray()));
            // a mod whose data root is configs\ (no gamedata\): an extra configs\ file counts; with a gamedata\ beside it, it does not
            string r3 = Path.Combine(tmp, "a5r_root");
            WF(r3, @"GAMMA\mods\ModX\configs\a.ltx", "abc");
            WF(r3, @"GAMMA\mods\ModX\configs\b.ltx", "abc");
            WF(r3, @"GAMMA\mods\ModX\other\c.txt", "abc");
            IntegrityResult x1 = Integrity.CheckManifest(r3, Integrity.ParseManifest("GCFM 1\nM\tModX\nF\t3\t-\tconfigs/a.ltx\nE\t1\n"), null, null);
            if (x1.Bad.Count != 1 || x1.Bad[0].ExtraConfigs.Count != 1 || x1.Bad[0].ExtraConfigs[0] != "configs/b.ltx") return TFail("configs\\ как корень данных: " + x1.Bad.Count);
            IntegrityResult x2 = Integrity.CheckManifest(r3, Integrity.ParseManifest("GCFM 1\nM\tModX\nF\t3\t-\tconfigs/a.ltx\nF\t3\t-\tgamedata/z.txt\nE\t2\n"), null, null);
            if (x2.ExtraConfigs != 0) return TFail("configs\\ рядом с gamedata\\ не корень данных: " + x2.ExtraConfigs);
            return "OK";
        }

        string TestA5OldReport(string tmp)
        {
            string f = Path.Combine(tmp, "a5_old_report.txt");
            File.WriteAllText(f, "G.A.M.M.A. Coop — проверка целостности\r\nДата: 01.12.2026 10:00\r\n\r\n" + Integrity.ReportBegin + "\r\nModA\r\nModB\r\n" + Integrity.ReportEnd + "\r\n\r\nПодробности:\r\n  ModA — нет файлов: 1\r\n", new UTF8Encoding(true));
            if (Integrity.ReadReportFiles(f) != null) return TFail("старый отчёт дал список файлов");
            List<string> mods = Integrity.ReadReportMods(f);
            if (string.Join(",", mods.ToArray()) != "ModA,ModB") return TFail("старый отчёт: моды " + string.Join(",", mods.ToArray()));
            // a hostile new report: only the good line survives
            string g = Path.Combine(tmp, "a5_bad_report.txt");
            File.WriteAllText(g, Integrity.ReportBegin + "\r\nModA\r\n" + Integrity.ReportEnd + "\r\n" + Integrity.FilesBegin + "\r\n+ ModA\\..\\x.txt\r\n+ ModA\\a/b.txt\r\n* ModA\\z.txt\r\n+ Bad:Mod\\x.txt\r\n+ " + Coop.McmModName + "\\gamedata\\configs\\axr_options.ltx\r\n"
                + "+ ModA\\C:\\x.txt\r\n+ ModA\\\\x.txt\r\n- ModA\\gamedata\\configs\\y.ltx\r\n" + Integrity.ReportEnd + "\r\n+ ModA\\late.txt\r\n", new UTF8Encoding(true));
            List<RepairItem> it = Integrity.ReadReportFiles(g);
            if (it == null || it.Count != 2 || A5Join(it) != "+ModA|a/b.txt;-ModA|gamedata/configs/y.ltx") return TFail("плохие строки отчёта: " + (it == null ? "null" : A5Join(it)));
            return "OK";
        }

        string TestA5LightZip(string tmp)
        {
            string host, friend; FileManifest m;
            A5Fixture(tmp, "a5z", out host, out friend, out m);
            IntegrityResult res = Integrity.CheckManifest(friend, m, null, null);
            string rep = Path.Combine(tmp, @"a5z_out\report.txt");
            Integrity.SaveReport(friend, res, rep, null, null);
            List<RepairItem> items = Integrity.ReadReportFiles(rep);
            if (items == null || items.Count != 8) return TFail("пунктов в отчёте " + (items == null ? -1 : items.Count));
            RepairFilePlan plan = Coop.PlanRepairFiles(host, items);
            if (plan.Files.Count != 7 || plan.Removals.Count != 1 || plan.Mods.Count != 4 || plan.MissingOnHost != 0) return TFail("план: файлов " + plan.Files.Count + ", убрать " + plan.Removals.Count + ", модов " + plan.Mods.Count + ", нет у хоста " + plan.MissingOnHost);
            long sum = 0;
            foreach (RepairFile f in plan.Files) sum += f.Size;
            if (plan.Bytes != sum || plan.WholeBytes <= plan.Bytes) return TFail("размеры: файлы " + plan.Bytes + " (сумма " + sum + "), целиком " + plan.WholeBytes);
            string zip = Path.Combine(tmp, @"a5z_out\" + Coop.NewRepairName());
            int n = Coop.BuildRepairFiles(host, plan, zip, delegate (string s) { }, null, null);
            if (n != 7) return TFail("в файл вошло " + n);
            List<string> entries = new List<string>();
            string json;
            using (ZipArchive z = ZipFile.OpenRead(zip))
            {
                foreach (ZipArchiveEntry e in z.Entries) entries.Add(e.FullName);
                using (StreamReader sr = new StreamReader(z.GetEntry(Coop.RepairEntry).Open(), new UTF8Encoding(false), true)) json = sr.ReadToEnd();
            }
            if (entries.Count != 8 || entries.Contains("mods/ModA/gamedata/configs/a.ltx") || entries.Contains("mods/ModB/gamedata/b.xml") || !entries.Contains("mods/ModA/gamedata/scripts/f3.script") || !entries.Contains("mods/ModB/gamedata/textures/big.dds") || !entries.Contains("mods/ModD/gamedata/d.ltx"))
                return TFail("состав файла: " + string.Join(",", entries.ToArray()));
            Dictionary<string, object> jd = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            System.Collections.IEnumerable rm = jd != null && jd.ContainsKey("remove") ? jd["remove"] as System.Collections.IEnumerable : null;
            List<string> rms = new List<string>();
            if (rm != null) foreach (object o in rm) rms.Add(o.ToString());
            if (jd == null || (string)jd["kind"] != "repairFiles" || jd["format"].ToString() != "2" || rms.Count != 1 || rms[0] != "mods/ModC/" + A5Cfg) return TFail("repair.json: " + json.Substring(0, Math.Min(200, json.Length)));
            RepairInfo ri = Coop.ProbeRepair(zip);
            if (ri == null || !ri.Light || ri.FileCount != 7 || ri.RemoveCount != 1 || ri.Mods.Count != 4) return TFail("ProbeRepair: " + (ri == null ? "null" : ri.Light + " " + ri.FileCount + " " + ri.RemoveCount + " " + ri.Mods.Count));
            // a "-" item the host has itself becomes a file; a "+" item the host lacks is counted; the per-user MCM mod is never sent
            List<RepairItem> i2 = new List<RepairItem>();
            RepairItem x = new RepairItem(); x.Remove = true; x.Mod = "ModD"; x.Rel = "gamedata/d.ltx"; i2.Add(x);
            RepairItem y = new RepairItem(); y.Mod = "ModD"; y.Rel = "gamedata/not_there.ltx"; i2.Add(y);
            RepairItem q = new RepairItem(); q.Mod = Coop.McmModName; q.Rel = "gamedata/configs/axr_options.ltx"; i2.Add(q);
            RepairFilePlan p2 = Coop.PlanRepairFiles(host, i2);
            if (p2.Files.Count != 1 || p2.Files[0].Rel != "gamedata/d.ltx" || p2.Removals.Count != 0 || p2.MissingOnHost != 1 || p2.Mods.Count != 1) return TFail("план 2: файлов " + p2.Files.Count + ", убрать " + p2.Removals.Count + ", нет " + p2.MissingOnHost);
            // the light file applied on the friend: only these files change, no whole mod goes to the backup
            if (!Coop.ApplyRepair(zip, friend, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return false; })) return TFail("применение вернуло false");
            IntegrityResult after = Integrity.CheckManifest(friend, m, null, null);
            if (!after.Ok || after.ExtraConfigs != 0) return TFail("после применения: " + after.Line() + ", настроек " + after.ExtraConfigs);
            string bk = Directory.GetDirectories(Path.Combine(friend, @"GAMMA Coop\backup"))[0];
            if (!File.Exists(Path.Combine(bk, @"GAMMA\mods\ModB\gamedata\textures\big.dds")) || !File.Exists(Path.Combine(bk, @"GAMMA\mods\ModD\gamedata\d.ltx")) || File.Exists(Path.Combine(bk, @"GAMMA\mods\ModA\gamedata\configs\a.ltx"))) return TFail("резерв: не те файлы");
            string rx = Directory.GetDirectories(Path.Combine(friend, @"GAMMA Coop\removed_extras"))[0];
            if (!File.Exists(Path.Combine(rx, @"ModC\gamedata\configs\mod_system_z_test.ltx")) || File.Exists(Path.Combine(friend, @"GAMMA\mods\ModC\gamedata\configs\mod_system_z_test.ltx"))) return TFail("лишний файл не в removed_extras");
            if (!File.Exists(Path.Combine(friend, @"GAMMA\mods\ModB\gamedata\textures\x.dds"))) return TFail("лишняя текстура тронута");
            if (!Coop.RepairApplied(friend, zip)) return TFail("applied_repairs.txt не обновлён");
            return "OK";
        }

        string TestA5LongApply(string tmp)
        {
            string host = Path.Combine(tmp, "a5l_host"), friend = Path.Combine(tmp, "a5l_friend");
            MakeTree(host); MakeTree(friend);
            string deepRel = @"gamedata\" + new string('d', 60) + @"\" + new string('e', 60) + @"\" + new string('f', 60) + @"\" + new string('g', 60) + @"\long_" + new string('h', 40) + ".dds";
            string hostFile = host + @"\GAMMA\mods\ModA\" + deepRel, friendFile = friend + @"\GAMMA\mods\ModA\" + deepRel;
            if (friendFile.Length < 300) return TFail("путь короче 300: " + friendFile.Length);
            byte[] hostBytes = Rnd(5000, 1), oldBytes = Rnd(4000, 2);
            WBL(hostFile, hostBytes); WBL(friendFile, oldBytes);
            string cfgRel = @"GAMMA\mods\ModB\gamedata\configs\mod_system_z_long.ltx";
            byte[] cfgBytes = new UTF8Encoding(false).GetBytes("long=1\r\n");
            WF(friend, cfgRel, "long=1\r\n");
            FileManifest m = Integrity.ParseManifest(Integrity.BuildManifestText(Path.Combine(host, "GAMMA"), Integrity.EnabledMods(Path.Combine(host, @"GAMMA\profiles\G.A.M.M.A\modlist.txt")), null, null, null));
            if (m.Count != 8) return TFail("список хоста с длинным путём: файлов " + m.Count);
            IntegrityResult res = Integrity.CheckManifest(friend, m, null, null);
            ModProblem a = Find(res, "ModA"), b = Find(res, "ModB");
            if (a == null || a.Size != 1 || b == null || b.ExtraConfigs.Count != 1 || res.Bad.Count != 2) return TFail("проверка длинного пути: плохих " + res.Bad.Count);
            string rep = Path.Combine(tmp, @"a5l_out\report.txt");
            Integrity.SaveReport(friend, res, rep, null, null);
            List<RepairItem> items = Integrity.ReadReportFiles(rep);
            RepairFilePlan plan = Coop.PlanRepairFiles(host, items);
            if (plan.Files.Count != 1 || plan.Removals.Count != 1) return TFail("план: " + plan.Files.Count + "/" + plan.Removals.Count);
            string zip = Path.Combine(tmp, @"a5l_out\" + Coop.NewRepairName());
            Coop.BuildRepairFiles(host, plan, zip, delegate (string s) { }, null, null);
            // a stop after the file was replaced, before the extra is moved: everything is back as it was
            Dictionary<string, string> sig = TreeSigL(friend);
            int calls = 0, verifyCalls = 1;
            bool done = Coop.ApplyRepair(zip, friend, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return ++calls > verifyCalls + 1; });
            string diff = SameSig(sig, TreeSigL(friend));
            if (done || diff != null) return TFail("остановка посреди починки: " + (done ? "вернул true" : diff));
            if (!File.Exists(LongPath.P(friend + "\\" + cfgRel)) || !SameBytes(RBL(friendFile), oldBytes)) return TFail("после остановки файлы не на месте");
            string bd0 = Path.Combine(friend, @"GAMMA Coop\backup");
            if (Directory.Exists(bd0) && Directory.GetFileSystemEntries(bd0).Length != 0) return TFail("после остановки в резерве остался мусор");
            if (Directory.Exists(Path.Combine(friend, @"GAMMA Coop\removed_extras"))) return TFail("после остановки осталась removed_extras");
            // the real thing
            if (!Coop.ApplyRepair(zip, friend, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return false; })) return TFail("починка вернула false");
            IntegrityResult after = Integrity.CheckManifest(friend, m, null, null);
            if (!after.Ok) return TFail("после починки проверка не прошла: " + after.Line());
            if (!SameBytes(RBL(friendFile), hostBytes)) return TFail("длинный файл не стал как у хоста");
            string bk = Directory.GetDirectories(bd0)[0];
            if (!SameBytes(RBL(bk + @"\GAMMA\mods\ModA\" + deepRel), oldBytes)) return TFail("старый длинный файл не в резерве");
            string rx = Directory.GetDirectories(Path.Combine(friend, @"GAMMA Coop\removed_extras"))[0];
            if (!SameBytes(RBL(rx + @"\ModB\gamedata\configs\mod_system_z_long.ltx"), cfgBytes) || File.Exists(Path.Combine(friend, cfgRel))) return TFail("лишний файл не перенесён в removed_extras");
            if (!Coop.RepairApplied(friend, zip)) return TFail("applied_repairs.txt не обновлён");

            // kind repair (whole mods) with a >260 char entry: written, and a stop puts the old folder back
            string z2 = Path.Combine(tmp, @"a5l_out\whole.zip");
            if (Coop.BuildRepair(host, new List<string>(new string[] { "ModA" }), z2, delegate (string s) { }, null, null) != 1) return TFail("целый мод не собран");
            string f2 = Path.Combine(tmp, "a5l_friend2");
            MakeTree(f2);
            string f2File = f2 + @"\GAMMA\mods\ModA\" + deepRel;
            WBL(f2File, oldBytes);
            Dictionary<string, string> sig2 = TreeSigL(f2);
            int c2 = 0, v2;
            using (ZipArchive z = ZipFile.OpenRead(z2)) v2 = z.Entries.Count - 1;
            bool d2 = Coop.ApplyRepair(z2, f2, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return ++c2 > v2 + 2; });
            string diff2 = SameSig(sig2, TreeSigL(f2));
            if (d2 || diff2 != null) return TFail("целый мод, остановка: " + (d2 ? "вернул true" : diff2));
            if (!Coop.ApplyRepair(z2, f2, delegate (string s) { }, delegate (double f, string w) { }, delegate () { return false; })) return TFail("целый мод: вернул false");
            if (!SameBytes(RBL(f2File), hostBytes)) return TFail("целый мод: длинный файл не как у хоста");
            string bk2 = Directory.GetDirectories(Path.Combine(f2, @"GAMMA Coop\backup"))[0];
            if (!SameBytes(RBL(bk2 + @"\GAMMA\mods\ModA\" + deepRel), oldBytes)) return TFail("целый мод: старый длинный файл не в резерве");
            return "OK";
        }

        string TestA5Extras(string tmp)
        {
            string f = Path.Combine(tmp, "a5e_friend");
            MakeTree(f);
            string one = @"GAMMA\mods\ModB\gamedata\configs\mod_system_z_x1.ltx", two = @"GAMMA\mods\ModB\gamedata\configs\sub\y.ltx";
            WF(f, one, "x1=1\r\n"); WF(f, two, "y=2\r\n");
            WF(f, @"GAMMA\mods\canary.txt", "canary");
            List<string> log = new List<string>();
            Action<string> lg = delegate (string s) { log.Add(s); };
            string d1 = Integrity.MoveExtras(f, new List<string[]> { new string[] { "ModB", "gamedata/configs/mod_system_z_x1.ltx" } }, lg);
            if (!d1.StartsWith(Path.Combine(f, @"GAMMA Coop\removed_extras\"))) return TFail("папка назначения: " + d1);
            string moved = Path.Combine(d1, @"ModB\gamedata\configs\mod_system_z_x1.ltx");
            if (!File.Exists(moved) || File.ReadAllText(moved) != "x1=1\r\n" || File.Exists(Path.Combine(f, one))) return TFail("файл не перенесён (или не те байты)");
            // the second run in the same minute: -2 (when the minute did not change)
            string d2 = Integrity.MoveExtras(f, new List<string[]> { new string[] { "ModB", "gamedata/configs/sub/y.ltx" }, new string[] { "ModB", "gamedata/configs/nope.ltx" } }, lg);
            string s1 = Path.GetFileName(d1), s2 = Path.GetFileName(d2);
            if (d1 == d2 || (s2.StartsWith(s1, StringComparison.Ordinal) && s2 != s1 + "-2")) return TFail("вторая папка: " + s1 + " / " + s2);
            if (!File.Exists(Path.Combine(d2, @"ModB\gamedata\configs\sub\y.ltx")) || File.Exists(Path.Combine(f, two)) || !File.Exists(Path.Combine(d1, @"ModB\gamedata\configs\mod_system_z_x1.ltx"))) return TFail("второй перенос");
            // refused: "..", an absolute path, the per-user MCM mod; a good item beside a bad one still goes
            string axr = Path.Combine(f, @"GAMMA\mods\" + Coop.McmModName + @"\gamedata\configs\axr_options.ltx");
            string[][] bad = {
                new string[] { "ModB", "../canary.txt" }, new string[] { "ModB", "gamedata/../../canary.txt" }, new string[] { "ModB", @"C:\Windows\win.ini" },
                new string[] { Coop.McmModName, "gamedata/configs/axr_options.ltx" }, new string[] { "..", "canary.txt" } };
            foreach (string[] b in bad)
            {
                bool threw = false;
                try { Integrity.MoveExtras(f, new List<string[]> { b }, lg); } catch (Exception) { threw = true; }
                if (!threw) return TFail("не отказал: " + b[0] + " / " + b[1]);
            }
            if (!File.Exists(Path.Combine(f, @"GAMMA\mods\canary.txt")) || !File.Exists(axr)) return TFail("отказанные файлы тронуты");
            WF(f, one, "again");
            string d3 = Integrity.MoveExtras(f, new List<string[]> { new string[] { "ModB", "../canary.txt" }, new string[] { "ModB", "gamedata/configs/mod_system_z_x1.ltx" } }, lg);
            if (!File.Exists(Path.Combine(d3, @"ModB\gamedata\configs\mod_system_z_x1.ltx")) || !File.Exists(Path.Combine(f, @"GAMMA\mods\canary.txt"))) return TFail("хороший пункт рядом с плохим");
            if (log.Count == 0) return TFail("нет журнала");
            // one of two files is held open: the other still goes, moved == 1, nothing thrown; with only the held one: thrown, no empty folder left
            string la = @"GAMMA\mods\ModB\gamedata\configs\lock_a.ltx", lb = @"GAMMA\mods\ModB\gamedata\configs\lock_b.ltx";
            WF(f, la, "a"); WF(f, lb, "b");
            int mv;
            string d4;
            using (new FileStream(Path.Combine(f, lb), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                d4 = Integrity.MoveExtras(f, new List<string[]> { new string[] { "ModB", "gamedata/configs/lock_a.ltx" }, new string[] { "ModB", "gamedata/configs/lock_b.ltx" } }, lg, out mv);
                if (mv != 1 || !File.Exists(Path.Combine(d4, @"ModB\gamedata\configs\lock_a.ltx")) || File.Exists(Path.Combine(f, la)) || !File.Exists(Path.Combine(f, lb))) return TFail("занятый файл: moved " + mv);
                bool thr = false;
                string before = null;
                try { Integrity.MoveExtras(f, new List<string[]> { new string[] { "ModB", "gamedata/configs/lock_b.ltx" } }, lg, out mv); } catch (Exception) { thr = true; }
                if (!thr || mv != 0) return TFail("только занятый файл: не бросил исключение");
                string rxd = Path.Combine(f, @"GAMMA Coop\removed_extras");
                foreach (string dd in Directory.GetDirectories(rxd)) if (Directory.GetFileSystemEntries(dd).Length == 0) before = dd;
                if (before != null) return TFail("после неудачи осталась пустая папка " + before);
            }
            return "OK";
        }

        string TestA5Names(string tmp)
        {
            foreach (string n in new string[] { "...", "   ", "Mod.", "Mod ", "", ".", "..", "a/b" })
                if (Integrity.ModOk(n)) return TFail("имя мода принято: [" + n + "]");
            if (!Integrity.ModOk("Mod A") || !Integrity.ModOk("312- Gunslinger Guns (v1.2)")) return TFail("хорошее имя мода отвергнуто");
            foreach (string r in new string[] { "a/b./c", "a/b /c", "a/b.", "a/ ", "a//b", "../a", "/a", "C:/a" })
                if (Integrity.RelOk(r)) return TFail("путь принят: [" + r + "]");
            if (!Integrity.RelOk("a/b.c/d e.txt")) return TFail("хороший путь отвергнут");
            // a repair file that names the mod "...": refused, GAMMA\mods untouched
            string f = Path.Combine(tmp, "a5n_friend");
            MakeTree(f);
            Dictionary<string, string> sig = TreeSigL(f);
            string zip = Path.Combine(tmp, "a5n.zip");
            byte[] data = new byte[] { 120 };
            string sha;
            using (SHA256 h = SHA256.Create()) { StringBuilder sb = new StringBuilder(); foreach (byte x in h.ComputeHash(data)) sb.Append(x.ToString("x2")); sha = sb.ToString(); }
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (Stream o = z.CreateEntry("mods/.../x.txt").Open()) o.Write(data, 0, 1);
                byte[] jb = new UTF8Encoding(false).GetBytes("{\"format\":1,\"kind\":\"repair\",\"mods\":[\"...\"],\"files\":[{\"path\":\"mods/.../x.txt\",\"size\":1,\"sha256\":\"" + sha + "\"}]}");
                using (Stream o = z.CreateEntry("repair.json").Open()) o.Write(jb, 0, jb.Length);
            }
            bool threw = false;
            try { Coop.ApplyRepair(zip, f, delegate (string s) { }, delegate (double p, string w) { }, delegate () { return false; }); } catch (Exception) { threw = true; }
            string diff = SameSig(sig, TreeSigL(f));
            if (!threw || diff != null || !Directory.Exists(Path.Combine(f, @"GAMMA\mods\ModA")) || Directory.Exists(Path.Combine(f, @"GAMMA Coop\backup"))) return TFail("мод «...»: " + (threw ? "бросил, но " + diff : "принят"));
            return "OK";
        }

        string RunA5Tests(string tmp)
        {
            string rep, old, zip, lng, ext, nm;
            try { rep = TestA5Report(tmp); } catch (Exception e) { rep = TFail("исключение " + e); }
            try { old = TestA5OldReport(tmp); } catch (Exception e) { old = TFail("исключение " + e); }
            try { zip = TestA5LightZip(tmp); } catch (Exception e) { zip = TFail("исключение " + e); }
            try { lng = TestA5LongApply(tmp); } catch (Exception e) { lng = TFail("исключение " + e); }
            try { ext = TestA5Extras(tmp); } catch (Exception e) { ext = TFail("исключение " + e); }
            try { nm = TestA5Names(tmp); } catch (Exception e) { nm = TFail("исключение " + e); }
            return "\"a5Report\":\"" + Esc(rep) + "\",\"a5OldReport\":\"" + Esc(old) + "\",\"a5LightZip\":\"" + Esc(zip) + "\",\"a5LongApply\":\"" + Esc(lng) + "\",\"a5Extras\":\"" + Esc(ext) + "\",\"a5Names\":\"" + Esc(nm) + "\"";
        }

        static string TreeJson(string[][] items)
        {
            StringBuilder b = new StringBuilder("{\"sha\":\"x\",\"truncated\":false,\"tree\":[");
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) b.Append(',');
                b.Append("{\"path\":\"").Append(items[i][0]).Append("\",\"type\":\"").Append(items[i].Length > 2 ? items[i][2] : "blob").Append("\",\"sha\":\"").Append(items[i][1]).Append("\"}");
            }
            return b.Append("]}").ToString();
        }

        string[] TestGuard(string tmp)
        {
            string[] res = { "?", "?", "?", "?", "?" };   // plan, restore, journal offer, commit, space refusal
            string g = Path.Combine(tmp, "guard");
            MakeTree(g);
            string A = new string('a', 40), B = new string('b', 40), C = new string('c', 40);
            foreach (string mod in new string[] { "1- Alpha - Auth", "2- Beta - Auth2", "3- Gamma - Auth3", "Gamma_Mod", "Other", "312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team" })
            {
                WF(g, @"GAMMA\mods\" + mod + @"\gamedata\f.ltx", "file of " + mod + "\r\n");
                WF(g, @"GAMMA\mods\" + mod + @"\gamedata\g.ltx", "second file of " + mod + "\r\n");
            }
            WF(g, @"GAMMA\profiles\G.A.M.M.A\settings.ini", "[a]\r\n");
            WF(g, @"GAMMA\version.txt", "920");
            WF(g, @"ANOMALY\gamedata\p.ltx", "old patch\r\n");
            WF(g, @"GAMMA\downloads\Stalker_GAMMA.applied-commit", A);
            string json = "[{\"dlLink\":\"https://www.moddb.com/addons/start/1\",\"instructions\":[],\"patch\":\"Auth\",\"addonName\":\"Alpha\",\"modDbUrl\":\"u1\",\"zipName\":\"z1.7z\",\"md5ModDb\":\"m1\"},"
                + "{\"dlLink\":\"https://www.moddb.com/addons/start/2\",\"instructions\":[],\"patch\":\"Auth2\",\"addonName\":\"Beta\",\"modDbUrl\":\"u2\",\"zipName\":\"z2.7z\",\"md5ModDb\":\"m2\"},"
                + "{\"dlLink\":\"https://www.moddb.com/addons/start/3\",\"instructions\":[\"x\\\\y\"],\"patch\":\"Auth3\",\"addonName\":\"Gamma\",\"modDbUrl\":\"u3\",\"zipName\":\"z3.7z\",\"md5ModDb\":\"m3\"}]";
            string txt = "https://www.moddb.com/addons/start/1\t0\t - Auth\tAlpha\tu1\tz1.7z\tm1\r\n"
                + "https://www.moddb.com/addons/start/2\t0\t - Auth2\tBeta\tu2\tz2.7z\tm2NEW\r\n"
                + "https://www.moddb.com/addons/start/3\tx\\y\t - Auth3\tGamma\tu3\tz3.7z\tm3\r\n";
            Dictionary<string, string> oldC = new Dictionary<string, string>(), newC = new Dictionary<string, string>();
            oldC["Stalker_GAMMA"] = A; newC["Stalker_GAMMA"] = B;
            foreach (string r in new string[] { "gamma_large_files_v2", "teivaz_anomaly_gunslinger", "gamma_setup" }) { oldC[r] = C; newC[r] = C; }
            string oldT = TreeJson(new string[][] {
                new string[] { "G.A.M.M.A/modpack_addons/Gamma_Mod/gamedata/g.ltx", "1" }, new string[] { "G.A.M.M.A/modpack_addons/Gamma_Mod/gamedata/del.ltx", "5" },
                new string[] { "G.A.M.M.A/modpack_addons/Other/gamedata/o.ltx", "9" }, new string[] { "G.A.M.M.A/modpack_patches/gamedata/p.ltx", "2" },
                new string[] { "G.A.M.M.A_definition_version.txt", "6" }, new string[] { "G.A.M.M.A/modpack_addons", "t", "tree" } });
            string newT = TreeJson(new string[][] {
                new string[] { "G.A.M.M.A/modpack_addons/Gamma_Mod/gamedata/g.ltx", "3" },
                new string[] { "G.A.M.M.A/modpack_addons/Other/gamedata/o.ltx", "9" }, new string[] { "G.A.M.M.A/modpack_patches/gamedata/p.ltx", "4" },
                new string[] { "G.A.M.M.A/modpack_patches/gamedata/q.ltx", "8" }, new string[] { "G.A.M.M.A_definition_version.txt", "7" }, new string[] { "G.A.M.M.A/modpack_addons", "t", "tree" } });
            Func<string, string> fetch = delegate (string url)
            {
                if (url.Contains("/Stalker_GAMMA/git/trees/" + A)) return oldT;
                if (url.Contains("/Stalker_GAMMA/git/trees/" + B)) return newT;
                throw new Exception("stub: не ожидали " + url);
            };
            UpdatePlan plan;
            try { plan = UpdateGuard.Plan(g, json, txt, oldC, newC, fetch, null); }
            catch (Exception e) { res[0] = TFail("план: " + e.Message); return res; }
            string[] wantDirs = { @"GAMMA\mods\2- Beta - Auth2", @"GAMMA\mods\Gamma_Mod", @"GAMMA\profiles\G.A.M.M.A" };
            string[] wantFiles = { @"ANOMALY\gamedata\p.ltx", @"GAMMA\version.txt", @"GAMMA\ModOrganizer.ini", @"GAMMA\downloads\Stalker_GAMMA.applied-commit" };
            foreach (string w in wantDirs) if (!plan.Dirs.Contains(w)) { res[0] = TFail("в плане нет папки " + w); return res; }
            foreach (string w in wantFiles) if (!plan.Files.Contains(w)) { res[0] = TFail("в плане нет файла " + w); return res; }
            if (plan.Dirs.Count != 3 || plan.NewDirs.Count != 0) { res[0] = TFail("в плане лишние папки: " + string.Join("|", plan.Dirs.ToArray()) + " / " + string.Join("|", plan.NewDirs.ToArray())); return res; }
            if (!plan.NewFiles.Contains(@"ANOMALY\gamedata\q.ltx")) { res[0] = TFail("новый патч q.ltx не в плане"); return res; }
            // no way to ask GitHub: the update must not start
            try { UpdateGuard.Plan(g, json, txt, oldC, newC, delegate (string url) { throw new Exception("нет сети"); }, null); res[0] = TFail("план без сети не отказал"); return res; }
            catch (Exception e) { if (!e.Message.Contains("не удалось узнать")) { res[0] = TFail("не то сообщение: " + e.Message); return res; } }
            res[0] = "OK";

            Dictionary<string, string> sig = TreeSig(g);
            Action<string> mutate = delegate (string d)
            {
                WF(d, @"GAMMA\mods\2- Beta - Auth2\gamedata\f.ltx", "NEW beta\r\n");
                File.Delete(Path.Combine(d, @"GAMMA\mods\Gamma_Mod\gamedata\g.ltx"));
                WF(d, @"GAMMA\mods\Gamma_Mod\gamedata\fresh.ltx", "fresh\r\n");
                WF(d, @"ANOMALY\gamedata\p.ltx", "new patch\r\n");
                WF(d, @"ANOMALY\gamedata\q.ltx", "new q\r\n");
                WF(d, @"GAMMA\downloads\Stalker_GAMMA.applied-commit", B);
                File.Delete(Path.Combine(d, @"GAMMA\profiles\G.A.M.M.A\settings.ini"));
                WF(d, @"GAMMA\resume.txt", "{}");
                WF(d, @"GAMMA\version.txt", "921");
            };
            // 1) the run is killed halfway (no commit, no rollback) -> the next start offers to restore
            UpdateJournal j = UpdateGuard.Begin(g, plan, "bid1", @"C:\x\GAMMA_Coop_build_x.zip", null, null, null);
            if (j == null || !j.Copied || !UpdateGuard.Pending(g)) { res[1] = TFail("резерв не создан"); return res; }
            mutate(g);
            simPendRoot = g; simPendReal = true; syncJobs = true; screen = 3; pg = null; job = null;
            bool offered = CheckPendingUpdate();
            string title = pg != null ? pg.Title : "";
            if (selfEmit != null) selfEmit("selftest: unfinished update offered at start");
            bool hasR = pg != null && pg.Hot.ContainsKey(ConsoleKey.R) && pg.Hot.ContainsKey(ConsoleKey.U) == false;   // the build file is not there: no resume
            if (!offered || title != "ОБНОВЛЕНИЕ НЕ ЗАКОНЧЕНО" || !hasR) { res[2] = TFail("предложение вернуть моды: " + offered + " / " + title); simPendRoot = null; simPendReal = false; syncJobs = false; return res; }
            HubKey(Key(ConsoleKey.R, 'r'));
            if (selfEmit != null) selfEmit("selftest: mods put back");
            simPendRoot = null; simPendReal = false; syncJobs = false; pendRoot = null;
            res[2] = UpdateGuard.Pending(g) ? TFail("после [R] журнал всё ещё running") : (pg != null && pg.Title == "ГОТОВО" ? "OK" : TFail("нет страницы ГОТОВО: " + (pg != null ? pg.Title : "null")));
            string d1 = SameSig(sig, TreeSig(g));
            res[1] = d1 == null && UpdateGuard.Load(g).State == "rolledback" ? "OK" : TFail(d1 ?? "состояние " + UpdateGuard.Load(g).State);
            // 2) a failure / Esc while the app is alive: Rollback directly
            j = UpdateGuard.Begin(g, plan, "bid2", "", null, null, null);
            mutate(g);
            int back = UpdateGuard.Rollback(g, j, null, null);
            string d2 = SameSig(sig, TreeSig(g));
            if (d2 != null || back < 3 || Directory.Exists(Path.Combine(g, j.Backup))) res[1] = TFail("откат: " + (d2 ?? "возвращено " + back));
            // 3) success: the copy goes away, the journal stays as "done"
            j = UpdateGuard.Begin(g, plan, "bid3", "", null, null, null);
            UpdateGuard.Commit(g, j, null);
            res[3] = !UpdateGuard.Pending(g) && UpdateGuard.Load(g).State == "done" && !Directory.Exists(Path.Combine(g, j.Backup)) ? "OK" : TFail("после Commit");
            // 4) not enough room for the copy: refuse, change nothing
            UpdatePlan huge = new UpdatePlan();
            huge.Bytes = long.MaxValue / 4;
            try { UpdateGuard.Begin(g, huge, "bid4", "", null, null, null); res[4] = TFail("нет отказа при нехватке места"); }
            catch (Exception e) { res[4] = e.Message.Contains("Не хватает места") && !UpdateGuard.Pending(g) ? "OK" : TFail(e.Message); }
            return res;
        }

        // pack index (v1 / v2) with the given sorted names; the pack itself is not needed for a name lookup
        static byte[] MakeIdx(List<byte[]> shas, bool v2)
        {
            MemoryStream ms = new MemoryStream();
            if (v2) ms.Write(new byte[] { 0xFF, 0x74, 0x4F, 0x63, 0, 0, 0, 2 }, 0, 8);
            int[] fan = new int[256];
            foreach (byte[] s in shas) fan[s[0]]++;
            int acc = 0;
            for (int i = 0; i < 256; i++)
            {
                acc += fan[i];
                ms.Write(new byte[] { (byte)(acc >> 24), (byte)(acc >> 16), (byte)(acc >> 8), (byte)acc }, 0, 4);
            }
            foreach (byte[] s in shas)
            {
                if (!v2) ms.Write(new byte[4], 0, 4);
                ms.Write(s, 0, 20);
            }
            ms.Write(new byte[40], 0, 40);
            return ms.ToArray();
        }

        static string HexOf(byte[] b) { StringBuilder sb = new StringBuilder(); foreach (byte x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }

        // "base from host": object lookup in loose / v1 / v2 pack index / alternates, bare config text, which installed commit wins
        string TestBase(string tmp)
        {
            Random rnd = new Random(5);
            List<byte[]> shas = new List<byte[]>();
            for (int i = 0; i < 300; i++) { byte[] b = new byte[20]; rnd.NextBytes(b); if (i < 3) b[0] = 0; if (i >= 3 && i < 6) b[0] = 0xFF; shas.Add(b); }
            shas.Sort(delegate (byte[] a, byte[] b) { for (int i = 0; i < 20; i++) { int c = a[i].CompareTo(b[i]); if (c != 0) return c; } return 0; });
            string miss = new string('1', 40);
            foreach (bool v2 in new bool[] { true, false })
            {
                string g = Path.Combine(tmp, "idx" + (v2 ? "2" : "1"));
                Directory.CreateDirectory(Path.Combine(g, @"objects\pack"));
                File.WriteAllBytes(Path.Combine(g, @"objects\pack\pack-1.idx"), MakeIdx(shas, v2));
                foreach (byte[] s in shas) if (!Coop.HasObject(g, HexOf(s))) return TFail("idx v" + (v2 ? 2 : 1) + ": не нашёл " + HexOf(s));
                if (Coop.HasObject(g, miss)) return TFail("idx: нашёл то, чего нет");
                byte[] other = (byte[])shas[10].Clone(); other[19] ^= 1;
                if (Coop.HasObject(g, HexOf(other))) return TFail("idx v" + (v2 ? 2 : 1) + ": нашёл соседа по имени");
            }
            string lg = Path.Combine(tmp, "loose"), want = "ab" + new string('c', 38);
            WF(lg, @"objects\ab\" + new string('c', 38), "x");
            Directory.CreateDirectory(Path.Combine(lg, @"objects\pack"));
            if (!Coop.HasObject(lg, want) || Coop.HasObject(lg, "ab" + new string('d', 38))) return TFail("loose-объект");
            string ag = Path.Combine(tmp, "alt");
            WF(ag, @"objects\info\alternates", Path.Combine(tmp, @"idx2\objects") + "\r\n");
            if (!Coop.HasObject(ag, HexOf(shas[7]))) return TFail("alternates не прочитаны");
            if (Coop.HasObject(ag, "zz") || Coop.HasObject(null, want)) return TFail("плохой sha принят");
            string cfg = Coop.BareConfigText("[core]\n\trepositoryformatversion = 0\n\tbare = false\n\tlogallrefupdates = true\n[remote \"origin\"]\n\turl = https://x\n");
            if (!cfg.Contains("bare = true") || cfg.Contains("bare = false") || !cfg.Contains("url = https://x") || !cfg.Contains("logallrefupdates")) return TFail("config: " + cfg);
            string cfg2 = Coop.BareConfigText("[core]\n\tfilemode = false\n[remote \"origin\"]\n\turl = u\n");
            if (!cfg2.Contains("bare = true") || cfg2.IndexOf("bare = true") > cfg2.IndexOf("[remote")) return TFail("config без bare: " + cfg2);
            if (!Coop.BareConfigText("").Contains("bare = true")) return TFail("пустой config");
            // installed commit = the newer of the CLI marker and the official clone's HEAD
            string gm = Path.Combine(tmp, "gm"), A = new string('a', 40), B = new string('b', 40);
            WF(gm, @".Grok's Modpack Installer\resources\Stalker_GAMMA\.git\HEAD", B);
            string head = Path.Combine(gm, @".Grok's Modpack Installer\resources\Stalker_GAMMA\.git\HEAD");
            WF(gm, @"downloads\Stalker_GAMMA.applied-commit", A);
            string mk = Path.Combine(gm, @"downloads\Stalker_GAMMA.applied-commit");
            File.SetLastWriteTimeUtc(head, new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc)); File.SetLastWriteTimeUtc(mk, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
            if (Coop.InstalledCommit(gm, "Stalker_GAMMA") != B) return TFail("новее лаунчер, а взята метка CLI");
            File.SetLastWriteTimeUtc(mk, new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc));
            if (Coop.InstalledCommit(gm, "Stalker_GAMMA") != A) return TFail("новее метка CLI, а взят лаунчер");
            File.WriteAllText(mk, "мусор");
            if (Coop.InstalledCommit(gm, "Stalker_GAMMA") != B) return TFail("битая метка CLI не пропущена");
            return "OK";
        }

        static KeyRow KR(KeyModel m, string id)
        {
            foreach (KeyRow r in m.Rows) if (string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        // key editor: reading user.ltx / axr_options.ltx, conflicts, in-place edits, host keys from a build file
        // a tiny minidump: header, a ModuleList (one module) and an Exception stream (exception code + address)
        static byte[] MiniDump(uint code, ulong modBase, uint modSize, string modPath, ulong addr)
        {
            byte[] nm = Encoding.Unicode.GetBytes(modPath);
            int nameRva = 168, excRva = (nameRva + 4 + nm.Length + 2 + 7) / 8 * 8;
            byte[] b = new byte[excRva + 168];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("MDMP"), 0, b, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(2u), 0, b, 8, 4);        // streams
            Buffer.BlockCopy(BitConverter.GetBytes(32u), 0, b, 12, 4);      // directory at 32
            Buffer.BlockCopy(BitConverter.GetBytes(4u), 0, b, 32, 4);       // stream 4: ModuleList at 56
            Buffer.BlockCopy(BitConverter.GetBytes(112u), 0, b, 36, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(56u), 0, b, 40, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(6u), 0, b, 44, 4);       // stream 6: Exception
            Buffer.BlockCopy(BitConverter.GetBytes(168u), 0, b, 48, 4);
            Buffer.BlockCopy(BitConverter.GetBytes((uint)excRva), 0, b, 52, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(1u), 0, b, 56, 4);       // one module
            Buffer.BlockCopy(BitConverter.GetBytes(modBase), 0, b, 60, 8);
            Buffer.BlockCopy(BitConverter.GetBytes(modSize), 0, b, 68, 4);
            Buffer.BlockCopy(BitConverter.GetBytes((uint)nameRva), 0, b, 80, 4);   // module entry at 60, name rva at +20
            Buffer.BlockCopy(BitConverter.GetBytes((uint)nm.Length), 0, b, nameRva, 4);
            Buffer.BlockCopy(nm, 0, b, nameRva + 4, nm.Length);
            Buffer.BlockCopy(BitConverter.GetBytes(code), 0, b, excRva + 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(addr), 0, b, excRva + 8 + 16, 8);
            return b;
        }

        const ulong CrashBase = 0x140000000UL;

        static void PutDump(string logs, string name, uint code, uint offset, DateTime t)
        {
            string f = Path.Combine(logs, name);
            File.WriteAllBytes(f, MiniDump(code, CrashBase, 0x2000000, @"D:\GAMES\ANOMALY\bin\AnomalyDX11AVX.exe", CrashBase + offset));
            File.SetLastWriteTime(f, t);
        }

        static void PutLog(string logs, string name, string text, DateTime t)
        {
            string f = Path.Combine(logs, name);
            File.WriteAllText(f, text, new UTF8Encoding(false));
            File.SetLastWriteTime(f, t);
        }

        // a fake game folder (nothing real is touched): MO2 profile, the game exe, an old dump and a newer one with a FATAL ERROR log
        static void MakeCrashRoot(string d)
        {
            WF(d, @"GAMMA\ModOrganizer.exe", "x");
            WF(d, @"GAMMA\ModOrganizer.ini", "[General]\r\nselected_profile=@ByteArray(GAMMA COOP TEST)\r\n");
            WF(d, @"ANOMALY\bin\AnomalyDX11AVX.exe", "x");
            string logs = Path.Combine(d, @"ANOMALY\appdata\logs");
            Directory.CreateDirectory(logs);
            DateTime t = new DateTime(2026, 11, 28, 23, 57, 3);
            PutDump(logs, "xray_player_11-26-26_20-00-00.mdmp", 0xC0000005, 0x6819DE, t.AddDays(-2));
            PutDump(logs, "xray_player_11-28-26_23-57-03.mdmp", 0xC0000005, 0xEEC903, t);
            PutLog(logs, "xray_tester.log", "start\r\nFATAL ERROR\r\n[error]Expression : not a number\r\nstack\r\n", t.AddMinutes(1));
        }

        string TestCrashLogs(string tmp)
        {
            string r1 = Path.Combine(tmp, "crash1");
            MakeCrashRoot(r1);
            string last;
            if (CrashLogs.Collect(r1, out last) != 2) return TFail("краш-логи: ожидалось 2");
            List<string[]> ls = CrashLogs.List(r1);
            if (ls.Count != 2 || !ls[0][0].EndsWith("2026-11-28_23-57-03") || ls[0][1] != "28.11 23:57") return TFail("краш-логи: список " + ls.Count);
            if (ls[0][2] != "движок: AnomalyDX11AVX.exe+0xEEC903" || ls[1][2] != "движок: AnomalyDX11AVX.exe+0x6819DE") return TFail("краш-логи: причина " + ls[0][2] + " / " + ls[1][2]);
            if (last != ls[0][0]) return TFail("краш-логи: lastFolder");
            if (!File.Exists(Path.Combine(ls[0][0], "xray_tester.log")) || !File.Exists(Path.Combine(ls[0][0], "xray_player_11-28-26_23-57-03.mdmp"))) return TFail("краш-логи: новый дамп без лога");
            if (File.Exists(Path.Combine(ls[1][0], "xray_tester.log"))) return TFail("краш-логи: старый дамп получил чужой лог");
            string infoB = File.ReadAllText(Path.Combine(ls[0][0], "info.txt"), Encoding.UTF8), infoA = File.ReadAllText(Path.Combine(ls[1][0], "info.txt"), Encoding.UTF8);
            if (!infoB.Contains("0xC0000005") || !infoB.Contains("FATAL ERROR") || !infoB.Contains("GAMMA COOP TEST") || !infoB.Contains("AnomalyDX11AVX.exe")) return TFail("краш-логи: info нового: " + infoB);
            if (!infoA.Contains("Лог этой игры уже перезаписан")) return TFail("краш-логи: info старого");
            if (CrashLogs.Collect(r1, out last) != 0 || last != "") return TFail("краш-логи: повторный сбор");

            // heap corruption wording + a garbage dump (no exception, the folder is still made) + the same dump time twice
            string logs = Path.Combine(r1, @"ANOMALY\appdata\logs");
            DateTime t2 = new DateTime(2026, 11, 29, 10, 0, 0);
            PutDump(logs, "xray_player_h.mdmp", 0xC0000374, 0x10, t2);
            File.WriteAllBytes(Path.Combine(logs, "xray_player_bad.mdmp"), new byte[] { 1, 2, 3, 4, 5 });
            File.SetLastWriteTime(Path.Combine(logs, "xray_player_bad.mdmp"), t2);
            if (CrashLogs.Collect(r1, out last) != 2) return TFail("краш-логи: heap + мусор");
            ls = CrashLogs.List(r1);
            string heap = "", bad = "";
            foreach (string[] c in ls) { string txt = File.ReadAllText(Path.Combine(c[0], "info.txt"), Encoding.UTF8); if (txt.Contains("0xC0000374")) heap = txt; if (txt.Contains("не удалось прочитать дамп")) bad = txt; }
            if (!heap.Contains("повреждение памяти (heap)") || bad.Length == 0) return TFail("краш-логи: heap/мусор");
            if (!Directory.Exists(Path.Combine(r1, @"GAMMA Coop\crash_logs\2026-11-29_10-00-00")) || !Directory.Exists(Path.Combine(r1, @"GAMMA Coop\crash_logs\2026-11-29_10-00-00_2"))) return TFail("краш-логи: _2");

            // a log with FATAL ERROR and no dump: saved once
            string r2 = Path.Combine(tmp, "crash2");
            string logs2 = Path.Combine(r2, @"ANOMALY\appdata\logs");
            Directory.CreateDirectory(logs2);
            PutLog(logs2, "xray_u.log", "a\r\nb\r\nFATAL ERROR\r\n[error]Description : bad script thing\r\n", new DateTime(2026, 11, 29, 12, 0, 0));
            if (CrashLogs.Collect(r2, out last) != 1) return TFail("краш-логи: лог без дампа");
            ls = CrashLogs.List(r2);
            if (ls.Count != 1 || !ls[0][2].StartsWith("скрипт: ") || !ls[0][2].Contains("bad script thing") || !File.Exists(Path.Combine(ls[0][0], "xray_u.log"))) return TFail("краш-логи: скрипт " + (ls.Count > 0 ? ls[0][2] : ""));
            if (CrashLogs.Collect(r2, out last) != 0) return TFail("краш-логи: лог без дампа повторно");
            // a log without FATAL ERROR and no dump: nothing
            string r3 = Path.Combine(tmp, "crash3");
            Directory.CreateDirectory(Path.Combine(r3, @"ANOMALY\appdata\logs"));
            PutLog(Path.Combine(r3, @"ANOMALY\appdata\logs"), "xray_u.log", "all fine\r\n", DateTime.Now);
            if (CrashLogs.Collect(r3, out last) != 0 || Directory.Exists(Path.Combine(r3, "GAMMA Coop"))) return TFail("краш-логи: нормальный лог");
            if (CrashLogs.Collect(Path.Combine(tmp, "nothing-here"), out last) != 0) return TFail("краш-логи: нет папки");
            return "OK";
        }

        string TestKeys(string tmp)
        {
            string d = Path.Combine(tmp, "keys");
            string ltx = "_preset Default\r\nbind forward kW\r\nbind custom21 kLMENU\r\nbind custom23 kJ\r\nbind inventory kI\r\nbind_sec inventory kTAB\r\nbind wpn_1 k1\r\nbind xrr_tag kF9\r\nunrelated_cmd 1\r\n";
            string mcm = "[global_keybinds]\r\n        debug_demo_record                = DIK_NUMPAD0\r\n\r\n[mcm]\r\n        auto_looter/looter_key           = 56\r\n        auto_looter/modifier             = 0\r\n"
                + "        pda_taskboard/taskboard_key      = 36\r\n        aol_hf/controls/bind_place_mode  = 199\r\n        foo/bar_size                     = 3\r\n        foo/api_key                      = abc\r\n"
                + "        nerfs/nerfpresets/kb_preset1     = 2\r\n        nerfs/nerfpresets/mk_preset1     = 3\r\n        pawsys/pawbinds/ico_next_key     = 52\r\n        pawsys/pawbinds/set_next_key     = 52\r\n"
                + "        other/x_key                      = 30\r\n        other/x_mod                      = 2\r\n        other2/y_key                     = 30\r\n        other2/y_mod                     = 2\r\n"
                + "        other3/z_key                     = 30\r\n        other3/z_mode                    = 2\r\n        other4/w_key                     = 30\r\n\r\n[options]\r\n        auto_looter/looter_key           = 99\r\n";
            string ml = Path.Combine(d, @"GAMMA\profiles\G.A.M.M.A\modlist.txt");
            WF(d, @"GAMMA\profiles\G.A.M.M.A\modlist.txt", "# list\r\n+ModKeys\r\n-Off\r\n");
            WF(d, @"ANOMALY\appdata\user.ltx", ltx);
            WF(d, @"GAMMA\overwrite\gamedata\configs\axr_options.ltx", mcm);
            WF(d, @"GAMMA\mods\ModKeys\gamedata\configs\ui\ui_keybinding.xml", "<keybingidg>\r\n<group name=\"kb_grp_mods\">\r\n<command id=\"kb_c21\" exe=\"custom21\"/>\r\n<!-- <command id=\"x\" exe=\"hidden\"/> -->\r\n<command id=\"kb_c23\" exe=\"custom23\"/>\r\n</group>\r\n<group name=\"kb_grp_inventory\"><command id=\"kb_inv\" exe=\"inventory\"/></group>\r\n</keybingidg>\r\n");
            WF(d, @"GAMMA\mods\ModKeys\gamedata\scripts\pl.script", "local function f() return { id = \"bind_place_mode\", type = \"key_bind\", default = 199 } end\r\nlocal g = { id = \"kb_preset1\", type = \"key_bind\" }\r\n");
            string tf = Path.Combine(d, @"GAMMA\mods\ModKeys\gamedata\configs\text\rus\ui_mcm_x.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(tf));
            File.WriteAllBytes(tf, Encoding.GetEncoding(1251).GetBytes("<?xml version=\"1.0\" encoding=\"windows-1251\"?>\r\n<string_table>\r\n<string id=\"ui_mcm_auto_looter_looter_key\"><text>%c[red]Автолутер: клавиша</text></string>\r\n</string_table>\r\n"));

            KeyModel m = Keys.Load(d, ml, null);
            if (m.HasHost) return TFail("хост есть без файла сборки");
            if (!m.UserPath.EndsWith("user.ltx") || !m.McmPath.EndsWith("axr_options.ltx")) return TFail("пути файлов: " + m.UserPath + " | " + m.McmPath);
            KeyRow c21 = KR(m, "custom21"), c23 = KR(m, "custom23"), inv = KR(m, "inventory"), tag = KR(m, "xrr_tag"), lt = KR(m, "auto_looter/looter_key"), tb = KR(m, "pda_taskboard/taskboard_key"), bp = KR(m, "aol_hf/controls/bind_place_mode");
            if (c21 == null || c23 == null || inv == null || tag == null || lt == null || tb == null || bp == null) return TFail("не все строки найдены");
            if (c21.Own != "LMENU" || c21.Name != "Клавиша модов 21" || c21.Group != "Моды") return TFail("custom21: " + c21.Own + "/" + c21.Name + "/" + c21.Group);
            if (inv.Own != "I" || inv.OwnSec != "TAB") return TFail("inventory: " + inv.Own + "/" + inv.OwnSec);
            if (tag.Group != Keys.OtherGroup || KR(m, "hidden") != null) return TFail("«Прочее» / закомментированная строка");
            if (lt.Own != "LMENU" || lt.Name != "Автолутер: клавиша (auto_looter)" || bp.Own != "HOME") return TFail("MCM: " + lt.Own + "/" + lt.Name + "/" + bp.Own);
            int nm = 0;
            foreach (KeyRow r in m.Rows) if (r.Mcm) nm++;
            if (nm != 10 || KR(m, "foo/bar_size") != null || KR(m, "foo/api_key") != null || KR(m, "auto_looter/modifier") != null || KR(m, "nerfs/nerfpresets/mk_preset1") != null || KR(m, "other/x_mod") != null || KR(m, "other3/z_mode") != null) return TFail("MCM-строк " + nm);
            // modifiers: Alt+1 does not clash with plain "1"; the same combo twice does; a pair inside one mod and a hold-mode entry are only "maybe"
            KeyRow np = KR(m, "nerfs/nerfpresets/kb_preset1"), xk = KR(m, "other/x_key"), yk = KR(m, "other2/y_key"), zk = KR(m, "other3/z_key"), wk = KR(m, "other4/w_key"), pn = KR(m, "pawsys/pawbinds/ico_next_key");
            if (np.ModCode != 3 || Keys.KeyText(np, false) != "Alt+1" || np.Flag != ' ' || KR(m, "wpn_1").Flag != ' ') return TFail("Alt+1 против игровой 1: " + Keys.KeyText(np, false) + " " + np.Flag);
            if (Keys.KeyText(xk, false) != "Ctrl+A" || xk.Flag != '!' || yk.Flag != '!') return TFail("одна комбинация дважды: " + xk.Flag + yk.Flag);
            if (zk.Mode != 2 || Keys.KeyText(zk, false) != "A (удерж.)" || zk.Flag != '?' || wk.Flag != '?' || pn.Flag != '?') return TFail("«возможно»: " + zk.Flag + wk.Flag + pn.Flag);
            if (m.Conflicts != 3 || m.Possible != 2 || c21.Flag != '!' || lt.Flag != '!' || c23.Flag != '!' || tb.Flag != '!' || bp.Flag != ' ') return TFail("конфликты: " + m.Conflicts + " " + c21.Flag + lt.Flag + c23.Flag + tb.Flag);
            string cl = string.Join("|", Keys.ConflictList(m).ToArray());
            if (!cl.Contains("Левый Alt: ") || !cl.Contains("J: ")) return TFail("список конфликтов: " + cl);

            // game key edit: only that line changes, CRLF stays
            if (Keys.SetKey(m, c21, false, "F8").Length != 0) return TFail("F8 занята?");
            string t1 = Keys.ApplyUserLtx(ltx, m);
            if (t1 != ltx.Replace("bind custom21 kLMENU", "bind custom21 kF8")) return TFail("custom21 -> F8: " + t1.Replace("\r", "\\r"));
            if (Keys.ApplyMcm(mcm, m, null) != mcm || m.Conflicts != 2) return TFail("MCM тронут / конфликтов " + m.Conflicts);
            if (Keys.Describe(m).Count != 1) return TFail("Describe");

            // a key already used by another game action moves
            m = Keys.Load(d, ml, null); c23 = KR(m, "custom23"); inv = KR(m, "inventory");
            string msg = Keys.SetKey(m, c23, false, "TAB");
            if (!msg.Contains("«Инвентарь»") || !msg.Contains("снимется") || inv.OwnSec != "") return TFail("перенос клавиши: " + msg);
            if (Keys.ApplyUserLtx(ltx, m) != ltx.Replace("bind custom23 kJ", "bind custom23 kTAB").Replace("bind_sec inventory kTAB\r\n", "")) return TFail("перенос клавиши: текст");

            // a new second key is added after the last bind line
            m = Keys.Load(d, ml, null);
            Keys.SetKey(m, KR(m, "forward"), true, "LEFT");
            if (Keys.ApplyUserLtx(ltx, m) != ltx.Replace("bind xrr_tag kF9\r\n", "bind xrr_tag kF9\r\nbind_sec forward kLEFT\r\n")) return TFail("новая вторая клавиша");
            // clearing a bind removes its line; a mouse button is a game key
            m = Keys.Load(d, ml, null);
            Keys.SetKey(m, KR(m, "xrr_tag"), false, "");
            Keys.SetKey(m, KR(m, "forward"), false, "mouse4");
            if (Keys.ApplyUserLtx(ltx, m) != ltx.Replace("bind xrr_tag kF9\r\n", "").Replace("bind forward kW", "bind forward mouse4")) return TFail("снять клавишу / мышь");

            // MCM: spacing stays, clear = -1, no mouse, other sections untouched
            m = Keys.Load(d, ml, null); lt = KR(m, "auto_looter/looter_key");
            Keys.SetKey(m, lt, false, "F8");
            if (Keys.ApplyMcm(mcm, m, null) != mcm.Replace("looter_key           = 56", "looter_key           = 66")) return TFail("MCM: значение");
            Keys.SetKey(m, lt, false, "");
            if (Keys.ApplyMcm(mcm, m, null) != mcm.Replace("looter_key           = 56", "looter_key           = -1")) return TFail("MCM: снять");
            // MCM mouse buttons are codes 337..344 and conflict with the same game mouse button
            Keys.SetKey(m, KR(m, "forward"), false, "mouse5");
            if (Keys.SetKey(m, lt, false, "mouse5").Length != 0 || lt.Own != "mouse5") return TFail("MCM: мышь не принята");
            if (Keys.ApplyMcm(mcm, m, null) != mcm.Replace("looter_key           = 56", "looter_key           = 341")) return TFail("MCM: мышь 341");
            if (lt.Flag != '!' || KR(m, "forward").Flag != '!') return TFail("конфликт мыши MCM/игра");
            if (Keys.CodeToName(341) != "mouse5" || Keys.NameToCode("mouse1") != 337 || Keys.NameToCode("mouse8") != 344 || Keys.Label("mouse5") != "Мышь 5") return TFail("мышиные коды MCM");
            if (Keys.ApplyUserLtx(ltx, m) != ltx.Replace("bind forward kW", "bind forward mouse5")) return TFail("user.ltx: forward -> mouse5");

            // names
            if (Keys.NameToCode("LMENU") != 56 || Keys.CodeToName(56) != "LMENU" || Keys.CodeToName(41) != "GRAVE" || Keys.NormKey("kLMENU") != "LMENU" || Keys.NormKey("mouse1") != "mouse1"
                || Keys.NormKey("none") != "" || Keys.GameValue("LMENU") != "kLMENU" || Keys.Label("LMENU") != "Левый Alt" || Keys.Label("mouse2") != "ПКМ" || Keys.Label("NUMPAD3") != "Num 3") return TFail("таблица клавиш");
            for (int c = 1; c < 256; c++) { string n = Keys.CodeToName(c); if (n.Length > 0 && n[0] != '#' && Keys.NameToCode(n) != c) return TFail("DIK " + c + " " + n); }
            if (Keys.VkName(0xA4) != "LMENU" || Keys.VkName(0x41) != "A" || Keys.VkName(0x65) != "NUMPAD5" || Keys.VkName(0x71) != "F2" || Keys.VkName(0x05) != "mouse4") return TFail("VK");

            // keys of the host from a build file
            string zip = Path.Combine(tmp, "keys_host.zip");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (string[] e in new string[][] { new string[] { "keybinds/user_binds.txt", "bind custom21 kF8\nbind custom23 kJ\nbind inventory kI\nbind_sec inventory kTAB\nbind forward kW\nbind wpn_1 k1\n" },
                    new string[] { "keybinds/mcm_keys.txt", "[mcm]\nauto_looter/looter_key = 41\npda_taskboard/taskboard_key = 36\n" } })
                {
                    ZipArchiveEntry en = z.CreateEntry(e[0]);
                    using (StreamWriter w = new StreamWriter(en.Open(), new UTF8Encoding(false))) w.Write(e[1]);
                }
            }
            m = Keys.Load(d, ml, zip);
            if (!m.HasHost || KR(m, "custom21").Host != "F8" || !Keys.DiffersFromHost(KR(m, "custom21")) || KR(m, "auto_looter/looter_key").Host != "GRAVE" || KR(m, "aol_hf/controls/bind_place_mode").HostKnown || Keys.DiffersFromHost(KR(m, "custom23"))) return TFail("колонка хоста");
            int cnt;
            Keys.TakeAll(m, out cnt);
            if (cnt != 3 || m.Conflicts != 2 || Keys.ChangedCount(m) != 3) return TFail("взять всё у хоста: " + cnt + "/" + m.Conflicts + "/" + Keys.ChangedCount(m));
            if (Keys.ApplyUserLtx(ltx, m) != ltx.Replace("bind custom21 kLMENU", "bind custom21 kF8").Replace("bind xrr_tag kF9\r\n", "")) return TFail("хост: user.ltx");
            if (Keys.ApplyMcm(mcm, m, null) != mcm.Replace("looter_key           = 56", "looter_key           = 41")) return TFail("хост: MCM");
            string hb, hm;
            if (!Keys.HostFromZip(zip, out hb, out hm) || Keys.HostFromZip(Path.Combine(tmp, "nope.zip"), out hb, out hm)) return TFail("HostFromZip");

            // the host's file has the modifier too: it is taken together with the key; without it the own modifier stays
            KeyInput hi = new KeyInput();
            string hmcm = "[mcm]\r\n        other/x_key                      = 30\r\n        other/x_mod                      = 2\r\n        other/q_key                      = 31\r\n        other/q_mod                      = 1\r\n";
            hi.McmText = hmcm; hi.HostMcm = "[mcm]\nother/x_key = 33\nother/x_mod = 3\nother/q_key = 31\n";
            KeyModel hmod = Keys.Build(hi);
            KeyRow hx = KR(hmod, "other/x_key"), hq = KR(hmod, "other/q_key");
            if (!Keys.DiffersFromHost(hx) || Keys.DiffersFromHost(hq)) return TFail("модификатор хоста: различия");
            Keys.TakeHost(hmod, hx);
            if (hx.ModCode != 3 || hx.Own != "F" || Keys.KeyText(hx, false) != "Alt+F") return TFail("модификатор хоста не взят: " + Keys.KeyText(hx, false));
            if (Keys.ApplyMcm(hmcm, hmod, null) != hmcm.Replace("x_key                      = 30", "x_key                      = 33").Replace("x_mod                      = 2", "x_mod                      = 3")) return TFail("модификатор хоста: запись");

            // no ui_keybinding.xml anywhere: the built-in list
            KeyInput ki = new KeyInput();
            ki.UserLtx = ltx;
            KeyModel b = Keys.Build(ki);
            if (b.Rows.Count < 60 || b.Rows[0].Id != "left" || b.Rows[0].Group != "Обзор" || KR(b, "custom21").Own != "LMENU" || KR(b, "xrr_tag").Group != Keys.OtherGroup) return TFail("встроенный список: " + b.Rows.Count);
            return "OK";
        }

        static GfxRow GR(GfxModel m, string cmd)
        {
            foreach (GfxRow r in m.Rows) if (r.Cmd == cmd) return r;
            return null;
        }

        // graphics screen: the option table of the menu script, presets, writing user.ltx + axr_options.ltx, recommendation, the host-file merge
        string TestGraphics()
        {
            string ltx = "_preset Default\r\nr2_sun_quality st_opt_medium\r\nrs_vis_distance 1.\r\nr__geometry_lod 1.5\r\ntexture_lod 0\r\nr__tf_aniso 16\r\nr__detail_density 0.8\r\nr__detail_radius 90\r\n"
                + "r__enable_grass_shadow off\r\nr2_smaa off\r\nrenderer renderer_r4\r\nssfx_wetness_enabled on\r\nbind forward kW\r\nbind custom21 kLMENU\r\nr2_sunshafts_mode volumetric\r\nr2_sunshafts_quality st_opt_high\r\n"
                + "r2_volumetric_lights on\r\nr3_volumetric_smoke off\r\nr3_dynamic_wet_surfaces on\r\nr2_soft_particles off\r\nfov 95.\r\nvid_mode 1440x1080\r\nunrelated_cmd 1\r\n";
            string axr = "[mcm]\r\n        a/b_key                          = 56\r\n\r\n[options]\r\n        gameplay/x                       = 1\r\n        video/advanced/detail_density    = 0.8\r\n        video/advanced/grass_shadow      = false\r\n"
                + "        video/advanced/sun_quality       = st_opt_medium\r\n        video/advanced/vis_distance      = 1\r\n        video/advanced/tf_aniso          = 9\r\n        video/advanced/soft_particles    = false\r\n"
                + "        video/advanced/smaa              = off\r\n        video/advanced/texture_lod       = 1\r\n        video/basic/screen_mode          = 2\r\n        video/basic/fov                  = 95\r\n";
            string script = "function init_opt_base()\r\noptions = {\r\n{ id= \"video\"            ,gr={\r\n\t{ id= \"basic\"      \t,sh=true ,gr={\r\n"
                + "\t\t{ id= \"fov\"  \t,type= \"track\"    ,val= 2\t,cmd= \"fov\"\t,min= 20    ,max= 120  ,step= 1 },\r\n"
                + "\t\t{ id= \"screen_mode\"  ,type= \"radio_h\"  ,val= 2\t,content= {{1,\"fullscreen\"} , {2,\"borderless\"} , {3,\"windowed\"}} \t,functor = {func_screen_mode}\t},\r\n},},\r\n"
                + "\t{ id= \"advanced\"\t,sh=true ,gr={\r\n"
                + "\t\t{ id= \"vis_distance\"  ,type= \"track\"    ,val= 2\t,cmd= \"rs_vis_distance\"\t,min= 0.4   ,max= 1.5 },\r\n"
                + "\t\t--{ id= \"texture_lod\"  ,type= \"track\"\t,cmd= \"texture_lod\" },\r\n"
                + "\t\t{ id= \"tf_aniso\"  ,type= \"track\"\t,cmd= \"r__tf_aniso\"\t,vid= true\t},\r\n"
                + "\t\t{ id= \"smaa\"  ,type= \"list\"\t,cmd= \"r2_smaa\"\t,content={ {\"off\",\"st_opt_off\"},{\"low\",\"st_opt_low\"} } ,precondition= {for_renderer,\"renderer_r4\"}, },\r\n"
                + "\t\t{ id= \"soft_particles\"  ,type= \"check\"\t,cmd= \"r2_soft_particles\"\t,precondition= {for_renderer,\"renderer_r4\"} },\r\n"
                + "\t\t{ id= \"detail_density\"  ,type= \"track\"\t,cmd= \"r__detail_density\"\t,min= 0.04  ,max= 1  ,invert= true },\r\n"
                + "\t\t{ id= \"grass_shadow\"  ,type= \"check\"\t,cmd= \"r__enable_grass_shadow\" },\r\n"
                + "\t\t{ id= \"sun_quality\"  ,type= \"list\"\t,cmd= \"r2_sun_quality\"\t,content={cont_sun_quality} },\r\n"
                + "},},\r\n},},\r\n}\r\nend\r\nfunction init_opt_coder()\r\nlocal x = { id= \"zzz\", cmd= \"vid_mode\" }\r\nend\r\n";

            // the table of the menu: group path, no commented-out option, nothing from the code below the table
            List<GfxOpt> ol = Graphics.ParseOptions(script);
            GfxOpt od = null;
            foreach (GfxOpt o in ol) if (o.Cmd == "r__detail_density") od = o;
            if (ol.Count != 9 || od == null || od.Path != "video/advanced/detail_density" || od.Type != "track") return TFail("таблица меню: " + ol.Count);
            foreach (GfxOpt o in ol) if (o.Cmd == "texture_lod" || o.Cmd == "vid_mode") return TFail("таблица меню: лишняя опция " + o.Cmd);

            GfxInput gi = new GfxInput();
            gi.UserLtx = ltx; gi.AxrText = axr; gi.Script = script;
            gi.Hw.Gpu = "Test GPU"; gi.Hw.VramGb = 12; gi.Hw.Cpu = "Test CPU"; gi.Hw.RamGb = 32; gi.Hw.Native = "2560x1440"; gi.Hw.Hz = 180;
            gi.Modes.AddRange(new string[] { "1280x720", "1920x1080", "2560x1440" });
            GfxModel m = Graphics.Build(gi);
            if (m.Rows.Count != 22 || m.Reco != 3 || !m.HwKnown || Graphics.ChangedCount(m) != 0 || Graphics.CurrentPreset(m) != -1) return TFail("модель: " + m.Rows.Count + "/" + m.Reco + "/" + Graphics.CurrentPreset(m));
            GfxRow rd = GR(m, "r__detail_density"), rg = GR(m, "r__geometry_lod"), rs = GR(m, "rs_screenmode"), rt = GR(m, "texture_lod"), rf = GR(m, "fov"), rv = GR(m, "vid_mode");
            if (rd.OptPath != "video/advanced/detail_density" || !rd.InAxr || rg.OptPath != "" || rt.OptPath != "" || rs.OptPath != "video/basic/screen_mode" || rs.OptType != "screenmode" || !rs.InAxr) return TFail("сопоставление команд и опций");
            if (rf.Vals[0] != "20" || rf.Vals[rf.Vals.Count - 1] != "120" || rf.Vals.IndexOf("95") < 0) return TFail("FOV: диапазон из меню");
            if (rv.Label("2560x1440") != "2560x1440 (родное)" || !Graphics.NonNativeNote(m).Contains("(2560x1440)") || rv.Vals.IndexOf("1440x1080") < 0) return TFail("разрешение: родное / заметка");
            if (rd.Label("0.8") != "21%" || rt.Label("0") != "Максимум" || GR(m, "r__framelimit").Vals.IndexOf("180") < 0 || GR(m, "r__framelimit").Label("0") != "Нет") return TFail("подписи значений");

            // preset 3 (High): only the rows that differ are written; CRLF and every other line (renderer, ssfx_*, binds) stay
            Graphics.ApplyPreset(m, 2);
            if (Graphics.CurrentPreset(m) != 2) return TFail("«Сейчас» после пресета 3: " + Graphics.CurrentPreset(m));
            string eu = ltx.Replace("r__geometry_lod 1.5", "r__geometry_lod 1.25").Replace("r__detail_density 0.8", "r__detail_density 0.45").Replace("r2_sun_quality st_opt_medium", "r2_sun_quality st_opt_high")
                .Replace("r2_sunshafts_quality st_opt_high", "r2_sunshafts_quality st_opt_medium").Replace("r3_volumetric_smoke off", "r3_volumetric_smoke on").Replace("r2_soft_particles off", "r2_soft_particles on")
                .Replace("r2_smaa off", "r2_smaa medium") + "r2_steep_parallax on\r\n";
            string nu = Graphics.ApplyUserLtx(ltx, m);
            if (nu != eu) return TFail("user.ltx после пресета 3: " + nu.Replace("\r", "\\r"));
            if (nu.Contains("\n") && nu.Replace("\r\n", "").Contains("\n")) return TFail("концы строк user.ltx");
            if (!nu.Contains("renderer renderer_r4\r\n") || !nu.Contains("ssfx_wetness_enabled on\r\n")) return TFail("renderer / ssfx тронуты");
            List<string> prob = new List<string>();
            string na = Graphics.ApplyAxr(axr, m, prob);
            string ea = axr.Replace("detail_density    = 0.8", "detail_density    = 0.45").Replace("sun_quality       = st_opt_medium", "sun_quality       = st_opt_high").Replace("soft_particles    = false", "soft_particles    = true")
                .Replace("smaa              = off", "smaa              = medium").Replace("tf_aniso          = 9", "tf_aniso          = 16");
            if (na != ea) return TFail("axr после пресета 3: " + na.Replace("\r", "\\r"));
            if (prob.Count != 4 || !prob.Contains("Детализация объектов") || !prob.Contains("Рельеф поверхностей")) return TFail("строки без пункта в меню: " + string.Join(",", prob.ToArray()));
            if (Graphics.Describe(m).Count != 8) return TFail("Describe: " + Graphics.Describe(m).Count);
            // a personal row does not break the preset name, one more own change does
            Graphics.Step(rf, 1);
            if (Graphics.CurrentPreset(m) != 2 || rf.Cur != "100") return TFail("личная строка и пресет: " + rf.Cur);
            Graphics.Step(rd, 1);
            if (Graphics.CurrentPreset(m) != -1 || rd.Cur != "0.4") return TFail("свои настройки после шага: " + rd.Cur + "/" + Graphics.CurrentPreset(m));
            Graphics.Reset(m);
            if (Graphics.ChangedCount(m) != 0 || Graphics.CurrentPreset(m) != -1) return TFail("сброс");
            Graphics.ApplyPreset(m, 0);
            if (Graphics.CurrentPreset(m) != 0) return TFail("пресет 1");
            Graphics.MarkSaved(m);
            if (Graphics.ChangedCount(m) != 0) return TFail("MarkSaved");

            // screen mode: 1 / 2 / 3 in the menu, text in user.ltx; check = true / false
            m = Graphics.Build(gi);
            rs = GR(m, "rs_screenmode");
            rs.Cur = "windowed";
            if (Graphics.ApplyUserLtx(ltx, m) != ltx + "rs_screenmode windowed\r\n" || Graphics.ApplyAxr(axr, m, null) != axr.Replace("screen_mode          = 2", "screen_mode          = 3").Replace("tf_aniso          = 9", "tf_aniso          = 16")) return TFail("режим экрана");
            // no screen_mode entry: windowed inserts it alphabetically with the same spacing, borderless (the menu default) adds nothing
            string axr2 = axr.Replace("        video/basic/screen_mode          = 2\r\n", "");
            string ins = Graphics.ApplyAxr(axr2, m, null);
            m = Graphics.Build(new GfxInput { UserLtx = ltx, AxrText = axr2, Script = script, Hw = gi.Hw, Modes = gi.Modes });
            GR(m, "rs_screenmode").Cur = "windowed";
            string ins3 = Graphics.ApplyAxr(axr2, m, null);
            if (ins3 != axr2.Replace("tf_aniso          = 9", "tf_aniso          = 16") + "        video/basic/screen_mode          = 3\r\n") return TFail("screen_mode: вставка: " + ins3.Replace("\r", "\r"));
            GR(m, "rs_screenmode").Cur = "borderless";
            if (Graphics.ApplyAxr(axr2, m, null) != axr2.Replace("tf_aniso          = 9", "tf_aniso          = 16")) return TFail("screen_mode: borderless не должен добавляться");
            if (ins.Contains("screen_mode")) return TFail("screen_mode: вставка без выбора");
            // an unchanged row whose menu value differs is fixed on save; MarkSaved remembers it
            m = Graphics.Build(gi);
            if (Graphics.ApplyAxr(axr, m, null) != axr.Replace("tf_aniso          = 9", "tf_aniso          = 16")) return TFail("axr: расхождение без изменения строки");
            Graphics.MarkSaved(m);
            if (Graphics.AxrAsUser(GR(m, "r__tf_aniso")) != "16" || Graphics.ApplyAxr(axr.Replace("tf_aniso          = 9", "tf_aniso          = 16"), m, null) != axr.Replace("tf_aniso          = 9", "tf_aniso          = 16")) return TFail("axr: после сохранения");

            // a missing axr file / a missing option: user.ltx only, no exception
            m = Graphics.Build(gi);
            Graphics.ApplyPreset(m, 3);
            string ux = Graphics.ApplyUserLtx("", m);
            if (!ux.Contains("r__detail_density 0.3\r\n") || Graphics.ApplyAxr("", m, null) != "") return TFail("пустые файлы");
            GfxInput gn = new GfxInput();
            gn.UserLtx = ltx; gn.Hw = gi.Hw;
            GfxModel mn = Graphics.Build(gn);
            Graphics.ApplyPreset(mn, 3);
            if (GR(mn, "r__detail_density").InAxr || Graphics.ApplyUserLtx(ltx, mn) == ltx || Graphics.ApplyAxr("[options]\r\n", mn, null) != "[options]\r\n") return TFail("без меню и axr");
            // a file without a trailing line break: the new line still gets its own
            string lt2 = Graphics.ApplyUserLtx("fov 95.", m);
            if (!lt2.StartsWith("fov 95.\r\nrs_vis_distance 1.3\r\n") || lt2.EndsWith("\r\n") || lt2.Contains("\r\n\r\n")) return TFail("файл без перевода строки в конце: " + lt2.Replace("\r", "\r"));

            // grass density: shown in percent, inverted, and back
            for (int p = 0; p <= 100; p++) if (Graphics.DensityPct(Graphics.DensityRaw(p)) != p) return TFail("густота травы: " + p + "%");
            if (Graphics.DensityRaw(100) != 0.04 || Graphics.DensityRaw(0) != 1.0 || Graphics.DensityPct(1.0) != 0 || Graphics.DensityPct(0.04) != 100 || Graphics.DensityPct(0.8) != 21) return TFail("густота травы: границы");

            // recommendation: below 4 GB or 12 GB RAM = weak; < 6 medium; < 10 high; else ultra
            if (Graphics.Recommend(3.9, 32) != 0 || Graphics.Recommend(4, 32) != 1 || Graphics.Recommend(5.9, 16) != 1 || Graphics.Recommend(6, 16) != 2 || Graphics.Recommend(9.9, 16) != 2
                || Graphics.Recommend(10, 16) != 3 || Graphics.Recommend(12, 8) != 0 || Graphics.Recommend(12, 11) != 0 || Graphics.Recommend(12, 12) != 3 || Graphics.Recommend(5.98, 16) != 2) return TFail("рекомендация: границы");
            GfxInput gu = new GfxInput();
            GfxModel mu = Graphics.Build(gu);
            if (mu.Reco != 1 || mu.HwKnown || !Graphics.HwLine1(mu.Hw).Contains("не удалось определить")) return TFail("железо не определилось");
            if (!Graphics.HwLine1(m.Hw).Contains("Test GPU (12 ГБ)") || !Graphics.HwLine1(m.Hw).Contains("2560x1440 180 Гц")) return TFail("строка железа: " + Graphics.HwLine1(m.Hw));

            // the build sync keeps the receiver's own video / sound / controls and MCM keys; the host's gameplay and other MCM values win
            string host = "[mcm]\r\n        a/b_key                          = 10\r\n        a/other                          = 1\r\n\r\n[options]\r\n        gameplay/x                       = host\r\n        video/advanced/detail_density    = 0.3\r\n"
                + "        sound/general/master_volume      = 1\r\n        control/general/mouse_sens       = 0.1\r\n        mod/foo                          = hostval\r\n";
            string own = "[mcm]\r\n        a/b_key                          = 77\r\n        a/other                          = 5\r\n\r\n[options]\r\n        gameplay/x                       = own\r\n        video/advanced/detail_density    = 0.8\r\n"
                + "        sound/general/master_volume      = 0.5\r\n        control/general/mouse_sens       = 0.06\r\n        video/basic/own_extra            = 1\r\n";
            string mg = Coop.MergeMcm(host, Coop.HostMcmOwn(own, false));
            Dictionary<string, string> mm = new Dictionary<string, string>(), mo = new Dictionary<string, string>();
            foreach (string[] e in Keys.ParseMcm(mg)) mm[e[0]] = e[1];
            foreach (string[] e in Keys.ParseSection(mg, "options")) mo[e[0]] = e[1];
            if (mm["a/b_key"] != "77" || mm["a/other"] != "1") return TFail("слияние MCM: " + mm["a/b_key"] + "/" + mm["a/other"]);
            if (mo["gameplay/x"] != "host" || mo["mod/foo"] != "hostval" || mo["video/advanced/detail_density"] != "0.8" || mo["sound/general/master_volume"] != "0.5" || mo["control/general/mouse_sens"] != "0.06" || mo["video/basic/own_extra"] != "1")
                return TFail("слияние [options]");
            Dictionary<string, string> mk = new Dictionary<string, string>();
            foreach (string[] e in Keys.ParseMcm(Coop.MergeMcm(host, Coop.HostMcmOwn(own, true)))) mk[e[0]] = e[1];
            if (mk["a/b_key"] != "10" || Coop.HostMcmOwn(null, false) != "" || !Coop.HostMcmOwn(own, true).StartsWith("[options]")) return TFail("слияние: клавиши хоста / нет файла");
            return "OK";
        }

        // the app inside the build: a build from appDir carries app/ + appHash; applying it updates a differing installed app (per-machine files stay),
        // rebuilds the exe, does nothing the second time / for an old build / for the developer's copy; a locked exe keeps the old one and is retried later
        string TestAppUpdate(string tmp)
        {
            Action<string> nolog = delegate (string s) { };
            string hostApp = Path.Combine(tmp, @"ah\installer");
            foreach (string f in Directory.GetFiles(Path.Combine(appDir, "launcher"), "*.cs")) { string d = Path.Combine(hostApp, @"launcher\" + Path.GetFileName(f)); Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(f, d, true); }
            WF(hostApp, "Coop.cs", "// v2\r\nline\r\n");
            WF(hostApp, @"passport\modlist.stock.txt", "+Stock\r\n");
            WF(hostApp, @"passport\passport.json", "{\"repos\":{}}");
            WF(hostApp, "version.txt", "Alpha 9\r\n");
            WF(hostApp, "last_root.txt", "HOSTROOT");
            WF(hostApp, @"logs\x.log", "log");
            WF(Path.Combine(tmp, "ah"), "GAMMA Coop.bat", "@echo off\r\n");
            WF(Path.Combine(tmp, "ah"), "README.txt", "read\r\n");
            string host = Path.Combine(tmp, "au_host");
            MakeTree(host);
            foreach (string b in Coop.BinFiles) WF(host, @"ANOMALY\bin\" + b, "x");
            WF(host, @"ANOMALY\gamedata\configs\g.ltx", "[g]\r\n");
            string zip = Path.Combine(tmp, @"au_out\with_app.zip"), zipOld = Path.Combine(tmp, @"au_out\no_app.zip");
            Coop.Build(host, zip, nolog, Path.Combine(hostApp, "passport"), null, null, null, hostApp);
            Coop.Build(host, zipOld, nolog, Path.Combine(hostApp, "passport"), null, null, null, null);
            string hh = Coop.AppHash(hostApp);
            string man;
            using (ZipArchive z = ZipFile.OpenRead(zip))
            {
                if (z.GetEntry("app/installer/Coop.cs") == null || z.GetEntry("app/installer/launcher/Launcher.cs") == null || z.GetEntry("app/GAMMA Coop.bat") == null) return TFail("в сборке нет app/");
                if (z.GetEntry("app/installer/last_root.txt") != null || z.GetEntry("app/installer/logs/x.log") != null) return TFail("в app/ попали личные файлы");
                using (StreamReader sr = new StreamReader(z.GetEntry("manifest.json").Open())) man = sr.ReadToEnd();
            }
            if (!man.Contains("\"appHash\":\"" + hh + "\"")) return TFail("нет appHash в manifest.json");
            if (!man.Contains("\"appVersion\":\"Alpha 9\"")) return TFail("нет appVersion == version.txt в manifest.json");
            PackInfo pv = Coop.Probe(zip);
            if (pv == null || pv.AppVersion != "Alpha 9") return TFail("Probe не прочитал appVersion");
            string realVer = Coop.AppVersion(appDir);
            if (realVer == "?" || realVer.Length == 0 || realVer.Contains("0.95")) return TFail("installer\\version.txt не читается: " + realVer);
            using (ZipArchive z = ZipFile.OpenRead(zipOld)) { if (z.GetEntry("app/installer/Coop.cs") != null) return TFail("в сборке без приложения есть app/"); }
            if (Coop.Probe(zip) == null) return TFail("сборка с app/ не открывается");
            // line endings do not change the hash
            string probe = Path.Combine(tmp, @"au_probe\GAMMA Coop\app\installer");
            Coop.CopyApp(hostApp, Path.Combine(tmp, "au_probe"), nolog);
            if (Coop.AppHash(probe) != hh) return TFail("хэш копии не совпал с хостом");
            File.WriteAllText(Path.Combine(probe, "Coop.cs"), "// v2\nline\n", new UTF8Encoding(false));
            if (Coop.AppHash(probe) != hh) return TFail("хэш зависит от переводов строк");

            // the friend: installed app is older
            string fr = Path.Combine(tmp, "au_friend");
            Coop.CopyApp(hostApp, fr, nolog);
            string fapp = Path.Combine(fr, @"GAMMA Coop\app\installer");
            File.WriteAllText(Path.Combine(fapp, "Coop.cs"), "// v1\r\n", new UTF8Encoding(false));
            WF(fapp, "version.txt", "Alpha 8");
            WF(fapp, "old_file.txt", "gone");
            WF(fapp, "last_root.txt", "MYROOT");
            WF(fapp, @"logs\y.log", "mine");
            string exe = Path.Combine(fr, "GAMMA Coop.exe");
            if (Coop.AppHash(fapp) == hh) return TFail("приложение друга не отличается");
            if (Coop.UpdateApp(zip, hostApp, fr, exe, 1, nolog) != 0) return TFail("копия разработчика обновилась");
            if (Coop.UpdateApp(zipOld, fapp, fr, exe, 1, nolog) != 0 || File.Exists(exe)) return TFail("сборка без app/ что-то сделала");
            if (Coop.UpdateApp(zip, fapp, fr, exe, 3, nolog) != 1) return TFail("обновление не прошло");
            if (Coop.AppHash(fapp) != hh) return TFail("после обновления хэши разные");
            if (File.ReadAllText(Path.Combine(fapp, "Coop.cs")) != "// v2\r\nline\r\n" || File.Exists(Path.Combine(fapp, "old_file.txt"))) return TFail("файлы не заменились / старый не убран");
            if (File.ReadAllText(Path.Combine(fapp, "last_root.txt")) != "MYROOT" || !File.Exists(Path.Combine(fapp, @"logs\y.log"))) return TFail("личные файлы затёрты");
            if (!File.Exists(exe) || new FileInfo(exe).Length < 10000) return TFail("exe не собрался");
            byte[] head = new byte[2];
            using (FileStream fs = File.OpenRead(exe)) fs.Read(head, 0, 2);
            if (head[0] != 'M' || head[1] != 'Z' || File.Exists(exe + ".new")) return TFail("exe не exe / остался .new");
            if (Coop.AppVersion(fapp) != "Alpha 9") return TFail("version.txt друга не обновился");
            byte[] exeBytes = File.ReadAllBytes(exe);
            if (IndexOf(exeBytes, Encoding.Unicode.GetBytes("Alpha 9")) < 0) return TFail("в exe лаунчера не зашита версия Alpha 9");
            DateTime t0 = File.GetLastWriteTimeUtc(exe);
            if (Coop.UpdateApp(zip, fapp, fr, exe, 3, nolog) != 0 || File.GetLastWriteTimeUtc(exe) != t0) return TFail("повторное применение что-то сделало");
            if (Directory.GetDirectories(Path.Combine(fr, "GAMMA Coop"), "app_new_*").Length != 0) return TFail("остался временный каталог");

            // exe locked: files are swapped, the old exe stays, the next apply rebuilds it
            File.WriteAllText(Path.Combine(fapp, "Coop.cs"), "// v1\r\n", new UTF8Encoding(false));
            byte[] before = File.ReadAllBytes(exe);
            int lockRes;
            using (FileStream lk = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.None))
                lockRes = Coop.UpdateApp(zip, fapp, fr, exe, 2, nolog);
            if (lockRes != 2 || Coop.AppHash(fapp) != hh || !SameArr(before, File.ReadAllBytes(exe)) || File.Exists(exe + ".new")) return TFail("занятый exe: " + lockRes);
            File.Delete(exe);
            if (Coop.UpdateApp(zip, fapp, fr, exe, 3, nolog) != 1 || !File.Exists(exe)) return TFail("повторная сборка exe не удалась");
            if (Coop.UpdateApp(zip, fapp, fr, exe, 3, nolog) != 0) return TFail("после повторной сборки снова что-то делает");
            return "OK";
        }

        // self-update from GitHub, offline: a fake repo zip (repo layout) and version.txt as local files
        string TestSelfUpdate(string tmp)
        {
            string[][] cmp = new string[][] { new string[] { "Alpha 3", "Alpha 2", "1" }, new string[] { "Alpha 2", "Alpha 2", "0" }, new string[] { "Alpha 2", "Alpha 3", "0" }, new string[] { "Alpha 10", "Alpha 9", "1" },
                new string[] { "Beta 1", "Alpha 9", "1" }, new string[] { "Alpha 9", "Beta 1", "0" }, new string[] { "Release 1", "Beta 5", "1" }, new string[] { "garbage", "Alpha 1", "0" }, new string[] { "Alpha 2", "?", "0" }, new string[] { "", "Alpha 1", "0" } };
            foreach (string[] c in cmp) if (SelfUpdate.IsNewer(c[0], c[1]) != (c[2] == "1")) return TFail("сравнение версий: " + c[0] + " / " + c[1]);

            string su = Path.Combine(tmp, "su"), fr = Path.Combine(su, "friend"), fapp = Path.Combine(fr, @"GAMMA Coop\app\installer");
            foreach (string f in Directory.GetFiles(Path.Combine(appDir, "launcher"), "*.cs")) { WF(fapp, @"launcher\" + Path.GetFileName(f), File.ReadAllText(f)); }
            WF(fapp, "Coop.cs", "// v1\r\n"); WF(fapp, "version.txt", "Alpha 8\r\n"); WF(fapp, "old_file.txt", "gone"); WF(fapp, "last_root.txt", "MYROOT"); WF(fapp, @"logs\y.log", "mine");
            WF(Path.Combine(fr, @"GAMMA Coop\app"), "GAMMA Coop.bat", "@echo off\r\n");
            string verFile = Path.Combine(su, "ver_remote.txt");
            WF(su, "ver_remote.txt", "Alpha 9\r\n");
            SelfUpdate.CheckResult ck = SelfUpdate.Check(fapp, verFile);
            if (ck.Current != "Alpha 8" || ck.Latest != "Alpha 9" || !ck.Newer || ck.Error.Length > 0) return TFail("Check: " + ck.Current + "/" + ck.Latest + "/" + ck.Newer + "/" + ck.Error);
            ck = SelfUpdate.Check(fapp, Path.Combine(su, "nope.txt"));
            if (ck.Error.Length == 0 || ck.Newer) return TFail("Check без файла не дал ошибку");

            // the fake repo zip
            string repoZip = Path.Combine(su, "repo.zip");
            using (ZipArchive z = ZipFile.Open(repoZip, ZipArchiveMode.Create))
            {
                Action<string, string> add = delegate (string n, string t) { using (StreamWriter w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false))) w.Write(t); };
                foreach (string f in Directory.GetFiles(Path.Combine(appDir, "launcher"), "*.cs")) add("gamma-coop-installer-main/installer/launcher/" + Path.GetFileName(f), File.ReadAllText(f));
                add("gamma-coop-installer-main/installer/Coop.cs", "// v2\r\nline\r\n");
                add("gamma-coop-installer-main/installer/version.txt", "Alpha 9\r\n");
                add("gamma-coop-installer-main/installer/gamma_coop.ps1", "# ps\r\n");
                add("gamma-coop-installer-main/GAMMA Coop.bat", "@echo off\r\n");
                add("gamma-coop-installer-main/README.md", "not app");
            }
            string rootBadZip = Path.Combine(su, "bad.zip");
            using (ZipArchive z = ZipFile.Open(rootBadZip, ZipArchiveMode.Create))
            {
                using (StreamWriter w = new StreamWriter(z.CreateEntry("r/installer/version.txt").Open())) w.Write("Alpha 9");
                using (StreamWriter w = new StreamWriter(z.CreateEntry("r/installer/gamma_coop.ps1").Open())) w.Write("x");
                using (StreamWriter w = new StreamWriter(z.CreateEntry("r/installer/../../evil.txt").Open())) w.Write("x");
            }
            string noVerZip = Path.Combine(su, "nover.zip");
            using (ZipArchive z = ZipFile.Open(noVerZip, ZipArchiveMode.Create))
                using (StreamWriter w = new StreamWriter(z.CreateEntry("r/installer/gamma_coop.ps1").Open())) w.Write("x");

            string hashBefore = Coop.AppHash(fapp);
            Action<string, double> np = delegate (string a, double b) { };
            SelfUpdate.ApplyResult bad = SelfUpdate.Apply(fapp, fr, np, null, rootBadZip, verFile, 1);
            if (bad.Ok || Coop.AppHash(fapp) != hashBefore || File.Exists(Path.Combine(su, "evil.txt"))) return TFail("архив с .. принят");
            bad = SelfUpdate.Apply(fapp, fr, np, null, noVerZip, verFile, 1);
            if (bad.Ok || Coop.AppHash(fapp) != hashBefore) return TFail("архив без version.txt принят");
            WF(su, "ver_other.txt", "Alpha 10\r\n");
            bad = SelfUpdate.Apply(fapp, fr, np, null, repoZip, Path.Combine(su, "ver_other.txt"), 1);
            if (bad.Ok || Coop.AppHash(fapp) != hashBefore) return TFail("версия архива не совпала с последней, но принят");

            SelfUpdate.ApplyResult ar = SelfUpdate.Apply(fapp, fr, np, null, repoZip, verFile, 12345);
            if (!ar.Ok) return TFail("Apply: " + ar.Message);
            if (Coop.AppVersion(fapp) != "Alpha 9") return TFail("version.txt не обновился");
            if (File.ReadAllText(Path.Combine(fapp, "Coop.cs")) != "// v2\r\nline\r\n" || File.Exists(Path.Combine(fapp, "old_file.txt"))) return TFail("файлы не заменились / убранный остался");
            if (File.Exists(Path.Combine(fapp, "README.md")) || File.Exists(Path.Combine(Path.GetDirectoryName(fapp), "README.md"))) return TFail("лишний файл репозитория попал в app");
            if (File.ReadAllText(Path.Combine(fapp, "last_root.txt")) != "MYROOT" || !File.Exists(Path.Combine(fapp, @"logs\y.log"))) return TFail("личные файлы затёрты");
            string exe = Path.Combine(fr, "GAMMA Coop.exe");
            if (!File.Exists(exe) || new FileInfo(exe).Length < 10000 || IndexOf(File.ReadAllBytes(exe), Encoding.Unicode.GetBytes("Alpha 9")) < 0) return TFail("exe не пересобран с версией Alpha 9");
            if (Directory.GetDirectories(Path.Combine(fr, "GAMMA Coop"), "app_*").Length != 0 || File.Exists(Path.Combine(fr, @"GAMMA Coop\incoming\selfupdate.zip.part"))) return TFail("остался временный мусор");
            if (!File.Exists(ar.RestartBat)) return TFail("нет RestartBat");
            string bt = File.ReadAllText(ar.RestartBat);
            File.Delete(ar.RestartBat);
            if (!bt.Contains("12345") || !bt.Contains(Path.Combine(Path.GetDirectoryName(fapp), "GAMMA Coop.bat"))) return TFail("RestartBat без pid / пути");
            SelfUpdate.ApplyResult again = SelfUpdate.Apply(fapp, fr, np, null, repoZip, verFile, 1);
            if (again.Ok || again.RestartBat.Length > 0) return TFail("повторное применение что-то сделало");
            if (SelfUpdate.Check(fapp, verFile).Newer) return TFail("после обновления всё ещё Newer");
            return "OK";
        }
        static int IndexOf(byte[] h, byte[] n)
        {
            for (int i = 0; i + n.Length <= h.Length; i++)
            {
                int j = 0;
                while (j < n.Length && h[i + j] == n[j]) j++;
                if (j == n.Length) return i;
            }
            return -1;
        }

        static bool SameArr(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        Action<string> selfEmit;   // draws a frame of the current screen into frames_install.txt

        string RunSelfTests(Action<string> emit)
        {
            selfEmit = emit;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_selftest_" + Guid.NewGuid().ToString("N"));
            string integ, repair, a5;
            string[] guard;
            string gitBase, keys, gfx, crash, prof, sync, appUpd, fileApply, fastBuild, selfUpd, mvRen, mvCopy, mvRes, mvChk, nick, lSet, teamCl;
            try
            {
                Directory.CreateDirectory(tmp);
                try { integ = TestIntegrity(tmp); } catch (Exception e) { integ = TFail("исключение " + e); }
                try { repair = TestRepair(tmp); } catch (Exception e) { repair = TFail("исключение " + e); }
                try { a5 = RunA5Tests(tmp); } catch (Exception e) { a5 = "\"a5Report\":\"" + Esc(TFail("исключение " + e)) + "\""; }
                try { guard = TestGuard(tmp); } catch (Exception e) { guard = new string[] { TFail("исключение " + e), "", "", "", "" }; }
                try { gitBase = TestBase(tmp); } catch (Exception e) { gitBase = TFail("исключение " + e); }
                try { keys = TestKeys(tmp); } catch (Exception e) { keys = TFail("исключение " + e); }
                try { gfx = TestGraphics(); } catch (Exception e) { gfx = TFail("исключение " + e); }
                try { crash = TestCrashLogs(tmp); } catch (Exception e) { crash = TFail("исключение " + e); }
                try { prof = TestProfileRename(tmp); } catch (Exception e) { prof = TFail("исключение " + e); }
                try { sync = TestSyncCheck(tmp); } catch (Exception e) { sync = TFail("исключение " + e); }
                try { appUpd = TestAppUpdate(tmp); } catch (Exception e) { appUpd = TFail("исключение " + e); }
                try { fileApply = TestFileApply(tmp); } catch (Exception e) { fileApply = TFail("исключение " + e); }
                try { fastBuild = TestFastBuild(tmp); } catch (Exception e) { fastBuild = TFail("исключение " + e); }
                try { selfUpd = TestSelfUpdate(tmp); } catch (Exception e) { selfUpd = TFail("исключение " + e); }
                try { mvRen = TestMoveRename(tmp); } catch (Exception e) { mvRen = TFail("исключение " + e); }
                try { mvCopy = TestMoveCopy(tmp); } catch (Exception e) { mvCopy = TFail("исключение " + e); }
                try { mvRes = TestMoveResume(tmp); } catch (Exception e) { mvRes = TFail("исключение " + e); }
                try { mvChk = TestMoveCheck(tmp); } catch (Exception e) { mvChk = TFail("исключение " + e); }
                try { nick = TestNick(tmp); } catch (Exception e) { nick = TFail("исключение " + e); }
                try { lSet = TestLauncherSettings(tmp); } catch (Exception e) { lSet = TFail("исключение " + e); }
                try { teamCl = TestTeamClient(tmp); } catch (Exception e) { teamCl = TFail("исключение " + e); }
            }
            finally { try { Directory.Delete(tmp, true); } catch (Exception) { } }
            return "\"selfTests\":{\"integrity\":\"" + Esc(integ) + "\",\"repairZip\":\"" + Esc(repair) + "\",\"updatePlan\":\"" + Esc(guard[0]) + "\",\"updateRestore\":\"" + Esc(guard[1])
                + "\",\"journalOffer\":\"" + Esc(guard[2]) + "\",\"updateCommit\":\"" + Esc(guard[3]) + "\",\"spaceRefusal\":\"" + Esc(guard[4]) + "\",\"gitBase\":\"" + Esc(gitBase) + "\",\"keys\":\"" + Esc(keys) + "\",\"graphics\":\"" + Esc(gfx) + "\",\"crashlogs\":\"" + Esc(crash) + "\",\"profileRename\":\"" + Esc(prof) + "\",\"syncCheck\":\"" + Esc(sync) + "\",\"appUpdate\":\"" + Esc(appUpd) + "\",\"fileApply\":\"" + Esc(fileApply) + "\",\"fastBuild\":\"" + Esc(fastBuild) + "\",\"selfUpdate\":\"" + Esc(selfUpd) + "\",\"moveRename\":\"" + Esc(mvRen) + "\",\"moveCopy\":\"" + Esc(mvCopy)
                + "\",\"moveResume\":\"" + Esc(mvRes) + "\",\"moveCheck\":\"" + Esc(mvChk) + "\",\"nick\":\"" + Esc(nick) + "\",\"launcherSettings\":\"" + Esc(lSet) + "\",\"teamClient\":\"" + Esc(teamCl) + "\"," + RunAddModTests() + "," + a5 + "}";
        }

        // a game folder + a build zip made from it (manifest.json + files.manifest) and installed.json with the same buildId
        static string MakeSyncZip(string zip, string d, string buildId, string created)
        {
            string g = Path.Combine(d, "GAMMA");
            string ft = Integrity.BuildManifestText(g, Integrity.EnabledMods(Path.Combine(g, @"profiles\G.A.M.M.A\modlist.txt")), null, null, null);
            Directory.CreateDirectory(Path.GetDirectoryName(zip));
            if (File.Exists(zip)) File.Delete(zip);
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                byte[] fb = new UTF8Encoding(false).GetBytes(ft);
                using (Stream o = z.CreateEntry("files.manifest").Open()) o.Write(fb, 0, fb.Length);
                byte[] mb = new UTF8Encoding(false).GetBytes("{\"format\":3,\"buildId\":\"" + buildId + "\",\"created\":\"" + created + "\",\"profile\":\"G.A.M.M.A\"}");
                using (Stream o = z.CreateEntry("manifest.json").Open()) o.Write(mb, 0, mb.Length);
            }
            return zip;
        }

        static void MakeSyncRoot(string d)
        {
            MakeTree(d);
            WF(d, @"GAMMA\profiles\G.A.M.M.A\modlist.txt", "# list\r\n+ModA\r\n+ModB\r\n+ModC\r\n+ModD\r\n-Off\r\n+Sec_separator\r\n");
            MakeSyncZip(Path.Combine(d, @"GAMMA Coop\builds\GAMMA_Coop_build_a.zip"), d, "bid1", "2026-11-20T10:00:00Z");
            WF(d, @"GAMMA Coop\installed.json", "{\"buildId\":\"bid1\"}");
            // the per-user MCM mod and the coop MCM mod are on locally; they must not count as extra mods
            string ml = Path.Combine(d, @"GAMMA\profiles\G.A.M.M.A\modlist.txt");
            File.AppendAllText(ml, "+" + Coop.McmModName + "\r\n+" + Coop.CoopMcmMod + "\r\n", new UTF8Encoding(false));
            WF(d, @"GAMMA\mods\" + Coop.CoopMcmMod + @"\gamedata\configs\axr_options.ltx", "coop=1\r\n");
        }

        static string SyncKinds(SyncResult r)
        {
            string s = "";
            foreach (SyncProblem p in r.Problems) s += p.Mod + ":" + p.Kind + ";";
            return s;
        }

        // the pre-launch check: untouched / text changed / CRLF only / file gone / mod off / extra mod / host role
        string TestSyncCheck(string tmp)
        {
            string d = Path.Combine(tmp, "sync");
            MakeSyncRoot(d);
            string ml = Path.Combine(d, @"GAMMA\profiles\G.A.M.M.A\modlist.txt");
            string mlText = File.ReadAllText(ml);
            SyncResult r = SyncCheck.Run(d);
            if (r.Error.Length > 0 || r.NoReference || r.Role != "friend" || r.Problems.Count != 0 || r.ModsChecked != 4) return TFail("нетронутая игра: " + r.Error + " " + r.Role + " " + SyncKinds(r) + " " + r.ModsChecked);
            WF(d, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=BBBB\r\n");
            r = SyncCheck.Run(d);
            if (SyncKinds(r) != "ModD:содержимое другое;") return TFail("изменённый текст: " + SyncKinds(r));
            WF(d, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=AAAA\r\n");
            WF(d, @"GAMMA\mods\ModC\gamedata\c.ltx", "[c]\nv=1\n");
            r = SyncCheck.Run(d);
            if (r.Problems.Count != 0) return TFail("только CRLF: " + SyncKinds(r));
            string sc = Path.Combine(d, @"GAMMA\mods\ModA\gamedata\scripts\s.script");
            string keep = File.ReadAllText(sc);
            File.Delete(sc);
            r = SyncCheck.Run(d);
            if (SyncKinds(r) != "ModA:нет файла;") return TFail("нет файла: " + SyncKinds(r));
            File.WriteAllText(sc, keep, new UTF8Encoding(false));
            File.WriteAllText(ml, mlText.Replace("+ModC", "-ModC"), new UTF8Encoding(false));
            r = SyncCheck.Run(d);
            if (SyncKinds(r) != "ModC:выключен;") return TFail("мод выключен: " + SyncKinds(r));
            File.WriteAllText(ml, mlText + "+ModE\r\n", new UTF8Encoding(false));
            r = SyncCheck.Run(d);
            if (r.Problems.Count != 0) return TFail("мод без папки посчитан лишним: " + SyncKinds(r));
            WF(d, @"GAMMA\mods\ModE\gamedata\e.ltx", "[e]\r\n");
            r = SyncCheck.Run(d);
            if (SyncKinds(r) != "ModE:лишний мод;") return TFail("лишний мод: " + SyncKinds(r));
            if (!r.Summary(5).StartsWith("1 мод: ModE (лишний мод)")) return TFail("краткий итог: " + r.Summary(5));
            File.WriteAllText(ml, mlText, new UTF8Encoding(false));

            // a build the host saved later: the role is host, and the same comparison runs against it
            string hz = MakeSyncZip(Path.Combine(tmp, @"sync_saved\GAMMA_Coop_build_x.zip"), d, "bid2", "2026-11-28T10:00:00Z");
            SyncCheck.SetLastSaved(d, hz);
            r = SyncCheck.Run(d);
            if (r.Role != "host" || r.Problems.Count != 0 || r.ReferenceZip != hz) return TFail("роль хоста: " + r.Role + " " + SyncKinds(r));
            WF(d, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=CCCC\r\n");
            r = SyncCheck.Run(d);
            if (r.Role != "host" || SyncKinds(r) != "ModD:содержимое другое;") return TFail("хост изменил мод: " + SyncKinds(r));
            // an older saved build loses against the applied one
            string oz = MakeSyncZip(Path.Combine(tmp, @"sync_saved\GAMMA_Coop_build_old.zip"), d, "bid0", "2026-11-01T10:00:00Z");
            SyncCheck.SetLastSaved(d, oz);
            if (SyncCheck.Run(d).Role != "friend") return TFail("старая сохранённая сборка перебила применённую");
            // nothing to compare with
            string e = Path.Combine(tmp, "sync_empty");
            Directory.CreateDirectory(e);
            r = SyncCheck.Run(e);
            if (!r.NoReference || r.Error.Length > 0) return TFail("нет сборки: " + r.Error);
            if (SyncCheck.Run(Path.Combine(tmp, "no-such-folder")).Role != "") return TFail("нет папки");
            return "OK";
        }

        // a light zip = the full zip minus some files + omitted.txt
        static void MakeLight(string full, string light, string[] drop)
        {
            if (File.Exists(light)) File.Delete(light);
            using (ZipArchive src = ZipFile.OpenRead(full))
            using (ZipArchive dst = ZipFile.Open(light, ZipArchiveMode.Create))
            {
                foreach (ZipArchiveEntry e in src.Entries)
                {
                    if (Array.IndexOf(drop, e.FullName) >= 0) continue;
                    ZipArchiveEntry n = dst.CreateEntry(e.FullName);
                    n.LastWriteTime = e.LastWriteTime;
                    using (Stream a = e.Open())
                    using (Stream b = n.Open()) a.CopyTo(b);
                }
                using (StreamWriter w = new StreamWriter(dst.CreateEntry("omitted.txt").Open(), new UTF8Encoding(false))) w.Write(string.Join("\n", drop) + "\n");
            }
        }

        static int CountFiles(string dir) { return Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length : 0; }

        // applying a build file by file: same files stay, only differing ones are written (old ones go to the backup), extra ones go to the backup,
        // noise (meta.ini, *.log) is left alone; light zips (omitted.txt) are accepted only when the omitted files already match
        string TestFileApply(string tmp)
        {
            Action<string> nolog = delegate (string s) { };
            Action<double, string> noprog = delegate (double f, string w) { };
            Func<bool> never = delegate () { return false; };
            string pass = Path.Combine(tmp, @"fa\passport");
            WF(pass, "modlist.stock.txt", "+Stock\r\n");
            WF(pass, "passport.json", "{\"repos\":{}}");
            string host = Path.Combine(tmp, @"fa\host"), fr = Path.Combine(tmp, @"fa\friend");
            MakeTree(host);
            foreach (string b in Coop.BinFiles) WF(host, @"ANOMALY\bin\" + b, "x");
            WF(host, @"ANOMALY\gamedata\configs\g.ltx", "[g]\r\n");
            WF(host, @"GAMMA\mods\ModA\voice\voice.log", "runtime log");
            string zip1 = Path.Combine(tmp, @"fa\out\one.zip"), zip2 = Path.Combine(tmp, @"fa\out\two.zip"), light = Path.Combine(tmp, @"fa\out\two_light.zip");
            Coop.Build(host, zip1, nolog, pass, null, null, null, null);

            // 6: no logs in the build, sync fields in the manifest
            string man;
            using (ZipArchive z = ZipFile.OpenRead(zip1))
            {
                foreach (ZipArchiveEntry e in z.Entries) if (e.FullName.StartsWith("mods/") && e.FullName.EndsWith(".log")) return TFail("в сборке есть лог " + e.FullName);
                if (z.GetEntry("mods/ModA/meta.ini") == null) return TFail("в сборке нет meta.ini мода");
                using (StreamReader sr = new StreamReader(z.GetEntry("manifest.json").Open())) man = sr.ReadToEnd();
            }
            if (!man.Contains("\"syncPort\":27070") || !man.Contains("\"hostAddresses\":[")) return TFail("в manifest.json нет syncPort / hostAddresses");

            // 1: full build onto an empty game
            Directory.CreateDirectory(fr);
            string anomaly = Path.Combine(fr, "ANOMALY"), gamma = Path.Combine(fr, "GAMMA");
            PackPlan p1 = Coop.Verify(zip1, anomaly, gamma, nolog, noprog, never);
            if (p1 == null || p1.Omitted.Count != 0) return TFail("полная сборка не прошла проверку");
            Coop.Apply(zip1, p1, anomaly, gamma, fr, nolog, noprog, never);
            int nWant = 0;
            foreach (string p in p1.Paths)
            {
                if (!p.StartsWith("mods/") && !p.StartsWith("anomaly/")) continue;
                nWant++;
                string f = p.StartsWith("mods/") ? Path.Combine(gamma, @"mods\" + p.Substring(5).Replace('/', '\\')) : Path.Combine(anomaly, p.Substring(8).Replace('/', '\\'));
                if (!File.Exists(f)) return TFail("не записан " + p);
            }
            if (nWant < 10) return TFail("в сборке мало файлов: " + nWant);

            // 2: the same build again: nothing is written, no backup folder
            DateTime old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            foreach (string f in Directory.GetFiles(fr, "*", SearchOption.AllDirectories)) if (f.IndexOf(@"\GAMMA Coop\", StringComparison.OrdinalIgnoreCase) < 0) File.SetLastWriteTimeUtc(f, old);
            List<string> lg = new List<string>();
            Action<string> cap = delegate (string s) { lg.Add(s); };
            PackPlan p1b = Coop.Verify(zip1, anomaly, gamma, nolog, noprog, never);
            Coop.Apply(zip1, p1b, anomaly, gamma, fr, cap, noprog, never);
            foreach (string f in Directory.GetFiles(fr, "*", SearchOption.AllDirectories))
                if (f.IndexOf(@"\GAMMA Coop\", StringComparison.OrdinalIgnoreCase) < 0 && File.GetLastWriteTimeUtc(f) != old) return TFail("повторное применение переписало " + f);
            if (Directory.Exists(Path.Combine(fr, @"GAMMA Coop\backup"))) return TFail("повторное применение создало резерв");
            if (!lg.Exists(delegate (string s) { return s.StartsWith("Файлы: совпало " + nWant + " (не трогал), заменено 0, добавлено 0, убрано лишних 0"); })) return TFail("строка итога: " + string.Join(" | ", lg.ToArray()));

            // 3: a light zip of a newer build: one changed file, others omitted (they match locally)
            WF(host, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=NEW\r\n");
            Coop.Build(host, zip2, nolog, pass, null, null, null, null);
            string[] drop = new string[] { "mods/ModB/gamedata/textures/big.dds", "mods/ModC/gamedata/c.ltx", "anomaly/gamedata/configs/g.ltx" };
            MakeLight(zip2, light, drop);
            string cc = Path.Combine(gamma, @"mods\ModC\gamedata\c.ltx");
            string ccText = File.ReadAllText(cc);
            // 4: an omitted file differs locally: refused
            WF(fr, @"GAMMA\mods\ModC\gamedata\c.ltx", "[c]\r\nv=LOCAL\r\n");
            try { Coop.Verify(light, anomaly, gamma, nolog, noprog, never); return TFail("лёгкая сборка с чужим файлом принята"); }
            catch (Exception e) { if (!e.Message.Contains("Нужна полная сборка") || !e.Message.Contains("mods/ModC/gamedata/c.ltx")) return TFail("не то сообщение: " + e.Message); }
            File.WriteAllText(cc, ccText, new UTF8Encoding(false));
            PackPlan p3 = Coop.Verify(light, anomaly, gamma, nolog, noprog, never);
            if (p3 == null || p3.Omitted.Count != 3) return TFail("лёгкая сборка: пропущено " + (p3 == null ? -1 : p3.Omitted.Count));
            Coop.Apply(light, p3, anomaly, gamma, fr, nolog, noprog, never);
            if (File.ReadAllText(Path.Combine(gamma, @"mods\ModD\gamedata\d.ltx")) != "value=NEW\r\n") return TFail("изменённый файл не заменён");
            string bdir = null;
            foreach (string bd in Directory.GetDirectories(Path.Combine(fr, @"GAMMA Coop\backup"))) bdir = bd;
            if (bdir == null || File.ReadAllText(Path.Combine(bdir, @"GAMMA\mods\ModD\gamedata\d.ltx")) != "value=AAAA\r\n") return TFail("старый файл не в резерве");
            if (CountFiles(bdir) != 1) return TFail("в резерве " + CountFiles(bdir) + " файлов вместо 1");
            if (File.GetLastWriteTimeUtc(Path.Combine(gamma, @"mods\ModB\gamedata\textures\big.dds")) != old) return TFail("пропущенный файл тронут");

            // 5: extra file -> backup; noise (meta.ini, *.log) untouched; a path longer than 300 chars is seen
            WF(fr, @"GAMMA\mods\ModA\extra.txt", "extra");
            WF(fr, @"GAMMA\mods\ModA\meta.ini", "[General]\r\nmodid=99\r\n");
            string deep = Path.Combine(gamma, @"mods\ModA\gamedata");
            for (int i = 0; i < 6; i++) deep = Path.Combine(deep, new string((char)('a' + i), 45));
            string deepFile = Path.Combine(deep, "deep.txt");
            bool longOk = false;
            try { Directory.CreateDirectory(deep); File.WriteAllText(deepFile, "deep"); longOk = deepFile.Length > 300; } catch (Exception) { }
            Directory.CreateDirectory(Path.Combine(gamma, @"mods\ModA\voice"));
            File.WriteAllText(Path.Combine(gamma, @"mods\ModA\voice\voice.log"), "mine");
            lg.Clear();
            PackPlan p5 = Coop.Verify(zip2, anomaly, gamma, nolog, noprog, never);
            Coop.Apply(zip2, p5, anomaly, gamma, fr, cap, noprog, never);
            if (File.Exists(Path.Combine(gamma, @"mods\ModA\extra.txt"))) return TFail("лишний файл остался");
            string b2 = null;
            foreach (string bd in Directory.GetDirectories(Path.Combine(fr, @"GAMMA Coop\backup"))) if (File.Exists(Path.Combine(bd, @"GAMMA\mods\ModA\extra.txt"))) b2 = bd;
            if (b2 == null) return TFail("лишний файл не в резерве");
            if (File.ReadAllText(Path.Combine(gamma, @"mods\ModA\meta.ini")) != "[General]\r\nmodid=99\r\n") return TFail("meta.ini тронут");
            if (File.ReadAllText(Path.Combine(gamma, @"mods\ModA\voice\voice.log")) != "mine" || File.Exists(Path.Combine(b2, @"GAMMA\mods\ModA\voice\voice.log"))) return TFail("лог тронут");
            if (longOk && (File.Exists(deepFile) || !File.Exists(Path.Combine(b2, deepFile.Substring(fr.Length + 1))))) return TFail("файл с длинным путём не замечен");
            if (!lg.Exists(delegate (string s) { return s.StartsWith("Файлы: совпало ") && s.Contains("убрано лишних " + (longOk ? 2 : 1)); })) return TFail("строка итога 5: " + string.Join(" | ", lg.ToArray()));
            return "OK" + (longOk ? "" : " (длинный путь не создался, не проверен)");
        }

        // fast build: unchanged files are copied from the previous zip (last_saved_build.txt) without deflating; every zip stays readable and verifiable
        static string FbCheckZip(string zip, int expectCount)
        {
            using (ZipArchive z = ZipFile.OpenRead(zip))
            {
                string json;
                using (StreamReader sr = new StreamReader(z.GetEntry("manifest.json").Open(), Encoding.UTF8)) json = sr.ReadToEnd();
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                Dictionary<string, object> m = js.Deserialize<Dictionary<string, object>>(json);
                System.Collections.ArrayList files = (System.Collections.ArrayList)m["files"];
                if (expectCount >= 0 && files.Count != expectCount) return "в манифесте " + files.Count + " файлов вместо " + expectCount;
                foreach (object o in files)
                {
                    Dictionary<string, object> f = (Dictionary<string, object>)o;
                    ZipArchiveEntry e = z.GetEntry((string)f["path"]);
                    if (e == null) return "нет записи " + f["path"];
                    using (Stream s = e.Open())
                    using (SHA256 h = SHA256.Create())
                    {
                        string sha = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
                        if (sha != (string)f["sha256"] || e.Length != Convert.ToInt64(f["size"])) return "не совпал хэш / размер у " + f["path"];
                    }
                }
            }
            return null;
        }

        string TestFastBuild(string tmp)
        {
            List<string> lg = new List<string>();
            Action<string> cap = delegate (string s) { lg.Add(s); };
            Action<double, string> noprog = delegate (double f, string w) { };
            Func<bool> never = delegate () { return false; };
            string pass = Path.Combine(tmp, @"fb\passport");
            WF(pass, "modlist.stock.txt", "+Stock\r\n");
            WF(pass, "passport.json", "{\"repos\":{}}");
            string host = Path.Combine(tmp, @"fb\host"), fr = Path.Combine(tmp, @"fb\friend"), outDir = Path.Combine(tmp, @"fb\out");
            MakeTree(host);
            foreach (string b in Coop.BinFiles) WF(host, @"ANOMALY\bin\" + b, "x");
            WF(host, @"ANOMALY\gamedata\configs\g.ltx", "[g]\r\n");
            WF(host, @"GAMMA\mods\ModA\gamedata\configs\тест.ltx", "[t]\r\n");
            WF(host, @"GAMMA\mods\ModA\empty.txt", "");
            string last = Path.Combine(host, @"GAMMA Coop\last_saved_build.txt");
            string zA = Path.Combine(outDir, "a.zip"), zB = Path.Combine(outDir, "b.zip"), zC = Path.Combine(outDir, "c.zip"), zD = Path.Combine(outDir, "d.zip"), zE = Path.Combine(outDir, "e.zip"), zF = Path.Combine(outDir, "f.zip");
            Directory.CreateDirectory(fr);
            string anomaly = Path.Combine(fr, "ANOMALY"), gamma = Path.Combine(fr, "GAMMA");
            string err;

            // 1: no previous build: everything fresh, every entry readable
            string[] ra = Coop.Build(host, zA, cap, pass, null, null, null, null).Split('|');
            int n = int.Parse(ra[0]);
            if ((err = FbCheckZip(zA, n)) != null) return TFail("сборка A: " + err);
            if (!lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: 0 файлов") && s.Contains("сжато заново: " + n + " файлов"); })) return TFail("итог A: " + string.Join(" | ", lg.ToArray()));
            string idA = ReadBuildId(zA);

            // 2: the same files: all taken from the previous build, same buildId
            WF(host, @"GAMMA Coop\last_saved_build.txt", zA);
            lg.Clear();
            Coop.Build(host, zB, cap, pass, null, null, null, null);
            if (ReadBuildId(zB) != idA) return TFail("buildId изменился без изменений файлов");
            if (!lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: " + n + " файлов") && s.Contains("сжато заново: 0 файлов"); })) return TFail("итог B: " + string.Join(" | ", lg.ToArray()));
            if ((err = FbCheckZip(zB, n)) != null) return TFail("сборка B: " + err);
            if (Coop.Verify(zB, anomaly, gamma, cap, noprog, never) == null) return TFail("Verify не принял B");

            // 3: one mod file changed (same size, newer time): only it is deflated again
            string dl = Path.Combine(host, @"GAMMA\mods\ModD\gamedata\d.ltx");
            File.WriteAllText(dl, "value=BBBB\r\n", new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(dl, DateTime.UtcNow.AddMinutes(5));
            WF(host, @"GAMMA Coop\last_saved_build.txt", zB);
            lg.Clear();
            Coop.Build(host, zC, cap, pass, null, null, null, null);
            if (!lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: " + (n - 1) + " файлов") && s.Contains("сжато заново: 1 файлов"); })) return TFail("итог C: " + string.Join(" | ", lg.ToArray()));
            if ((err = FbCheckZip(zC, n)) != null) return TFail("сборка C: " + err);
            if (Coop.Verify(zC, anomaly, gamma, cap, noprog, never) == null) return TFail("Verify не принял C");
            using (ZipArchive z = ZipFile.OpenRead(zC))
            using (StreamReader sr = new StreamReader(z.GetEntry("mods/ModD/gamedata/d.ltx").Open())) if (sr.ReadToEnd() != "value=BBBB\r\n") return TFail("в C старое содержимое файла");
            if (ReadBuildId(zC) == idA) return TFail("buildId C не изменился");

            // 4: broken / missing previous zip: a full fresh build
            File.WriteAllText(last, Path.Combine(outDir, "nope.zip"), new UTF8Encoding(false));
            lg.Clear();
            Coop.Build(host, zD, cap, pass, null, null, null, null);
            if ((err = FbCheckZip(zD, n)) != null || !lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: 0 файлов"); })) return TFail("нет прошлой сборки: " + err);
            File.WriteAllBytes(Path.Combine(outDir, "broken.zip"), new byte[] { 1, 2, 3, 4, 5 });
            File.WriteAllText(last, Path.Combine(outDir, "broken.zip"), new UTF8Encoding(false));
            lg.Clear();
            Coop.Build(host, zD, cap, pass, null, null, null, null);
            if ((err = FbCheckZip(zD, n)) != null || !lg.Exists(delegate (string s) { return s.StartsWith("Прошлую сборку использовать нельзя"); }) || !lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: 0 файлов"); })) return TFail("битая прошлая сборка: " + err);

            // 5: forced zip64 writer (also copying raw entries and reading its own zip64 directory)
            FastZipWriter.ForceZip64 = true;
            try
            {
                WF(host, @"GAMMA Coop\last_saved_build.txt", zC);
                lg.Clear();
                Coop.Build(host, zE, cap, pass, null, null, null, null);
                if ((err = FbCheckZip(zE, n)) != null) return TFail("zip64: " + err);
                if (!lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: " + n + " файлов"); })) return TFail("zip64, итог: " + string.Join(" | ", lg.ToArray()));
                WF(host, @"GAMMA Coop\last_saved_build.txt", zE);
                lg.Clear();
                Coop.Build(host, zF, cap, pass, null, null, null, null);
                if ((err = FbCheckZip(zF, n)) != null) return TFail("zip64 из zip64: " + err);
                if (!lg.Exists(delegate (string s) { return s.StartsWith("Из прошлой сборки взято готовым: " + n + " файлов"); })) return TFail("zip64 из zip64, итог: " + string.Join(" | ", lg.ToArray()));
            }
            finally { FastZipWriter.ForceZip64 = false; }
            return "OK";
        }

        static string ReadBuildId(string zip)
        {
            using (ZipArchive z = ZipFile.OpenRead(zip))
            using (StreamReader sr = new StreamReader(z.GetEntry("manifest.json").Open(), Encoding.UTF8))
            {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(sr.ReadToEnd(), "\"buildId\":\"([0-9a-f]+)\"");
                return m.Success ? m.Groups[1].Value : "";
            }
        }

        // renaming an MO2 profile: folder moves, ModOrganizer.ini and play_profile.txt follow, bad names change nothing
        string TestProfileRename(string tmp)
        {
            string d = Path.Combine(tmp, "prof");
            MakeTree(d);
            WF(d, @"GAMMA\profiles\Other\modlist.txt", "+ModA\r\n");
            WF(d, @"GAMMA Coop\play_profile.txt", "G.A.M.M.A");
            Action<string> nolog = delegate (string s) { };
            string g = Path.Combine(d, "GAMMA");
            if (Coop.Profiles(g).Count != 2) return TFail("профилей не 2");
            string bn = Coop.NewBuildName("GAMMA ALYA|COOP");
            if (!bn.StartsWith("GAMMA_Coop_build_GAMMA ALYA_COOP_") || !bn.EndsWith(".zip") || bn.Length != "GAMMA_Coop_build_GAMMA ALYA_COOP_".Length + 17) return TFail("имя файла сборки: " + bn);
            if (Coop.RenameProfile(d, "G.A.M.M.A", "Other", nolog) == null) return TFail("переименовал в занятое имя");
            if (Coop.RenameProfile(d, "G.A.M.M.A", "Кооп", nolog) == null) return TFail("принял кириллицу");
            if (Coop.RenameProfile(d, "G.A.M.M.A", "a|b", nolog) == null) return TFail("принял |");
            if (!Directory.Exists(Path.Combine(g, @"profiles\G.A.M.M.A"))) return TFail("после отказа профиль пропал");
            string err = Coop.RenameProfile(d, "G.A.M.M.A", "My Coop 1", nolog);
            if (err != null) return TFail("не переименовал: " + err);
            if (!File.Exists(Path.Combine(g, @"profiles\My Coop 1\modlist.txt")) || Directory.Exists(Path.Combine(g, @"profiles\G.A.M.M.A"))) return TFail("папка не переехала");
            if (Coop.ActiveProfile(g) != "My Coop 1") return TFail("ModOrganizer.ini не обновлён");
            if (File.ReadAllText(Coop.PlayProfileFile(d)).Trim() != "My Coop 1") return TFail("play_profile.txt не обновлён");
            err = Coop.RenameProfile(d, "Other", "OTHER", nolog);
            if (err != null || !Directory.Exists(Path.Combine(g, @"profiles\OTHER")) || Coop.ActiveProfile(g) != "My Coop 1") return TFail("смена регистра: " + err);
            return "OK";
        }

        // ------------------------------------------------------------ the move (Mover.cs) and the nickname (Settings.cs)
        static string MoveIni(string r, string decoy)
        {
            string dbl = r.Replace("\\", "\\\\"), fwd = r.Replace('\\', '/');
            return "[General]\r\ngamePath=@ByteArray(" + dbl + "\\\\ANOMALY)\r\ncustomExecutables\\1\\binary=" + fwd + "/ANOMALY/bin/AnomalyDX11.exe\r\ncustomExecutables\\1\\workingDirectory=" + fwd + "/ANOMALY/bin\r\n"
                + "customExecutables\\10\\arguments=\\\"" + dbl + "\\\\ANOMALY\\\"\r\nplain=" + r + "\\ANOMALY\r\ndecoy=" + decoy + "2\\ANOMALY\r\ndecoy2=" + decoy.Replace("\\", "\\\\") + "2\\\\ANOMALY\r\nselected_profile=@ByteArray(G.A.M.M.A)\r\n";
        }

        static byte[] FastCopyIni(string r)
        {
            List<byte> b = new List<byte>(new byte[] { 0x3B, 0x20, 0xC8, 0xE3, 0xF0, 0xE0, 0x0D, 0x0A });   // "; " + non-UTF-8 bytes (the file is in the system code page)
            b.AddRange(Encoding.ASCII.GetBytes("Dir=" + r + "\\ANOMALY\r\n"));
            return b.ToArray();
        }

        // a game folder for the move tests: the root in every spelling, a look-alike folder name, the coop folder, an old-code-page file, a hidden folder, one path longer than 260
        static void MakeMoveTree(string d, out string deepFile)
        {
            MakeTree(d);
            WF(d, @"GAMMA\ModOrganizer.ini", MoveIni(d, d));
            string fc = Path.Combine(d, @"GAMMA\.Grok's Modpack Installer\resources\Data\FCConfig\FastCopy2.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(fc));
            File.WriteAllBytes(fc, FastCopyIni(d));
            WF(d, @"GAMMA Coop\launcher.json", "{\"host\":\"192.168.1.5:7777\",\"nick\":\"Old\",\"skipped\":[\"a\",\"b\"],\"n\":5}");
            WF(d, @"GAMMA Coop\installed.json", "{\"root\":\"" + d.Replace("\\", "\\\\") + "\",\"buildId\":\"x1\"}");
            WF(d, @"GAMMA Coop\crash_logs\20261101-000000\a.txt", "root was " + d + "\\ANOMALY\r\n");
            WF(d, @"GAMMA Coop\app\installer\last_root.txt", d);
            WF(d, @"GAMMA Coop.exe", "exe");
            Directory.CreateDirectory(Path.Combine(d, ".stfolder"));
            File.SetAttributes(Path.Combine(d, ".stfolder"), FileAttributes.Hidden);
            string deep = Path.Combine(d, @"GAMMA\mods\ModA\gamedata");
            for (int i = 0; i < 6; i++) deep = Path.Combine(deep, new string((char)('a' + i), 45));
            deepFile = Path.Combine(deep, "deep.txt");
            try { Directory.CreateDirectory(deep); File.WriteAllText(deepFile, "deep"); if (deepFile.Length <= 300) deepFile = null; }
            catch (Exception) { deepFile = null; }
        }

        // the statics of Mover that the tests replace: put back afterwards
        string MoveTestWrap(Func<string> body)
        {
            string jp = Mover.JournalPath; Func<List<string>> dk = Mover.Desktops; Func<string, List<string>> rn = Mover.Running; Func<bool> lp = Mover.LongPaths;
            Func<string, long> fs = Mover.FreeSpace; bool fc = Mover.ForceCopy; int rt = Mover.RetryDelayMs;
            try { return body(); }
            catch (Exception e) { return TFail("исключение " + e); }
            finally
            {
                Mover.JournalPath = jp; Mover.Desktops = dk; Mover.Running = rn; Mover.LongPaths = lp; Mover.FreeSpace = fs; Mover.ForceCopy = fc; Mover.RetryDelayMs = rt;
            }
        }

        // mode rename | copy; resume: the journal says "copying" and half of the files are in the new folder already
        string MoveScenario(string tmp, string name, string mode, bool resume)
        {
            string b = Path.Combine(tmp, name);
            string from = Path.Combine(b, "old game"), to = Path.Combine(b, "new game"), desk = Path.Combine(b, "desk"), appd = Path.Combine(b, "app");
            string deep;
            MakeMoveTree(from, out deep);
            Directory.CreateDirectory(desk); Directory.CreateDirectory(appd);
            File.WriteAllText(Path.Combine(appd, "last_root.txt"), from);
            Coop.MakeShortcut(Path.Combine(desk, "GAMMA Coop.lnk"), Path.Combine(from, "GAMMA Coop.exe"), from);
            Coop.MakeShortcut(Path.Combine(desk, "Notepad.lnk"), @"C:\Windows\notepad.exe", @"C:\Windows");
            Mover.JournalPath = Path.Combine(b, "move.json");
            Mover.Desktops = delegate () { return new List<string>(new string[] { desk }); };
            Mover.RetryDelayMs = 50;
            Mover.ForceCopy = mode == "copy";
            Dictionary<string, string> sA = TreeSig(Path.Combine(from, "ANOMALY")), sB = TreeSig(Path.Combine(from, @"GAMMA\mods\ModB")), sP = TreeSig(Path.Combine(from, @"GAMMA\profiles"));
            string launcherBefore = File.ReadAllText(Path.Combine(from, @"GAMMA Coop\launcher.json"));
            MoveJournal j = new MoveJournal();
            j.From = from; j.To = to; j.Mode = mode; j.State = resume ? "copying" : "planned"; j.Pid = 1;
            if (resume)
            {
                string src = Path.Combine(from, "ANOMALY");
                foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    string t = Path.Combine(to, @"ANOMALY\" + f.Substring(src.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(t));
                    File.Copy(f, t, true);
                }
                string big = Path.Combine(to, @"GAMMA\mods\ModB\gamedata\textures\big.dds");
                Directory.CreateDirectory(Path.GetDirectoryName(big));
                File.WriteAllBytes(big, new byte[1000]);   // a half-copied file
            }
            Mover.Save(j);
            double lastPct = 0; int calls = 0;
            MoveReport r = Mover.Run(j, appd, delegate (double f, string l) { calls++; lastPct = f; }, delegate () { return false; });
            if (r.Error.Length > 0) return TFail("ошибка: " + r.Error);
            if (Directory.Exists(from)) return TFail("старая папка осталась");
            if (!Directory.Exists(to)) return TFail("новой папки нет");
            if (mode == "copy" && !r.OldDeleted) return TFail("OldDeleted = false");
            if (calls == 0 || lastPct < 0.99) return TFail("прогресс не дошёл до конца: " + lastPct);
            string e1 = SameSig(sA, TreeSig(Path.Combine(to, "ANOMALY"))) ?? SameSig(sB, TreeSig(Path.Combine(to, @"GAMMA\mods\ModB"))) ?? SameSig(sP, TreeSig(Path.Combine(to, @"GAMMA\profiles")));
            if (e1 != null) return TFail("файлы переехали не так: " + e1);
            if (deep != null)
            {
                string dn = to + deep.Substring(from.Length);
                if (!File.Exists(dn) || File.ReadAllText(dn) != "deep") return TFail("файл с длинным путём не переехал");
            }
            if (!Directory.Exists(Path.Combine(to, ".stfolder"))) return TFail("скрытая папка не переехала");
            if (File.ReadAllText(Path.Combine(to, @"GAMMA\ModOrganizer.ini")) != MoveIni(to, from)) return TFail("ModOrganizer.ini: " + File.ReadAllText(Path.Combine(to, @"GAMMA\ModOrganizer.ini")));
            string bk = null;
            foreach (string f in Directory.GetFiles(Path.Combine(to, @"GAMMA Coop\backup"), "ModOrganizer.ini", SearchOption.AllDirectories)) bk = f;
            if (bk == null || File.ReadAllText(bk) != MoveIni(from, from)) return TFail("резерв ModOrganizer.ini");
            byte[] fcb = File.ReadAllBytes(Path.Combine(to, @"GAMMA\.Grok's Modpack Installer\resources\Data\FCConfig\FastCopy2.ini"));
            byte[] fcw = FastCopyIni(to);
            if (!SameArr(fcb, fcw)) return TFail("FastCopy2.ini (старая кодировка) переписан не байт в байт");
            if (File.ReadAllText(Path.Combine(to, @"GAMMA Coop\launcher.json")) != launcherBefore) return TFail("launcher.json изменился");
            string inst = File.ReadAllText(Path.Combine(to, @"GAMMA Coop\installed.json"));
            if (!inst.Contains(to.Replace("\\", "\\\\")) || inst.ToLowerInvariant().Contains(from.Replace("\\", "\\\\").ToLowerInvariant())) return TFail("installed.json: " + inst);
            if (!File.ReadAllText(Path.Combine(to, @"GAMMA Coop\crash_logs\20261101-000000\a.txt")).Contains(from)) return TFail("старый отчёт о вылете тронут");
            if (File.ReadAllText(Path.Combine(to, @"GAMMA Coop\app\installer\last_root.txt")) != to || File.ReadAllText(Path.Combine(appd, "last_root.txt")) != to) return TFail("last_root.txt");
            string tg, wk, ar, ic;
            Mover.ReadLink(Path.Combine(desk, "GAMMA Coop.lnk"), out tg, out wk, out ar, out ic);
            if (!string.Equals(tg, Path.Combine(to, "GAMMA Coop.exe"), StringComparison.OrdinalIgnoreCase) || !string.Equals(wk, to, StringComparison.OrdinalIgnoreCase)) return TFail("ярлык: " + tg + " | " + wk);
            Mover.ReadLink(Path.Combine(desk, "Notepad.lnk"), out tg, out wk, out ar, out ic);
            if (!tg.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase)) return TFail("чужой ярлык тронут: " + tg);
            if (r.FixedLinks.Count != 1 || !r.FixedFiles.Contains("ModOrganizer.ini") || !r.FixedFiles.Contains("FastCopy2.ini") || !r.FixedFiles.Contains("installed.json")) return TFail("отчёт: " + string.Join(",", r.FixedFiles.ToArray()) + " / " + r.FixedLinks.Count);
            MoveJournal jd = Mover.Load();
            if (jd == null || jd.State != "done" || jd.DoneAt.Length == 0) return TFail("журнал: " + (jd == null ? "нет" : jd.State));
            // again, as after a crash in the middle of the fixing: nothing is rewritten twice, the 2-look-alike stays
            j.State = "fixing";
            MoveReport r2 = Mover.Run(j, appd, delegate (double f, string l) { }, delegate () { return false; });
            if (r2.Error.Length > 0 || r2.FixedFiles.Count != 0 || r2.FixedLinks.Count != 0) return TFail("повторное правление: " + r2.Error + " " + r2.FixedFiles.Count + " " + r2.FixedLinks.Count);
            if (File.ReadAllText(Path.Combine(to, @"GAMMA\ModOrganizer.ini")) != MoveIni(to, from)) return TFail("повторное правление изменило ModOrganizer.ini");
            return "OK" + (deep == null ? " (длинный путь не создался, не проверен)" : "");
        }

        string TestMoveRename(string tmp) { return MoveTestWrap(delegate () { return MoveScenario(tmp, "mv_rename", "rename", false); }); }
        string TestMoveCopy(string tmp) { return MoveTestWrap(delegate () { return MoveScenario(tmp, "mv_copy", "copy", false); }); }
        string TestMoveResume(string tmp) { return MoveTestWrap(delegate () { return MoveScenario(tmp, "mv_resume", "copy", true); }); }

        static bool HasLine(MovePlan p, string tone, string sub)
        {
            foreach (MoveLine l in p.Lines) if (l.Tone == tone && l.Text.Contains(sub)) return true;
            return false;
        }

        static string PlanText(MovePlan p)
        {
            StringBuilder sb = new StringBuilder();
            foreach (MoveLine l in p.Lines) sb.Append(l.Tone).Append(':').Append(l.Text).Append(" | ");
            return sb.ToString();
        }

        string TestMoveCheck(string tmp)
        {
            return MoveTestWrap(delegate ()
            {
                string b = Path.Combine(tmp, "mv_check");
                string from = Path.Combine(b, "old"), to = Path.Combine(b, "new");
                MakeTree(from);
                Func<string, List<string>> realRunning = Mover.Running;
                Mover.Running = delegate (string r) { return new List<string>(); };
                Mover.Desktops = delegate () { return new List<string>(); };
                Mover.LongPaths = delegate () { return true; };
                Func<bool> never = delegate () { return false; };
                Func<string, string, string> fine = delegate (string t, string a) { return null; };
                MovePlan p = Mover.Check(from, to, null, fine, never, null);
                if (!p.CanGo || p.Mode != "rename" || !p.SameDrive || !HasLine(p, "ok", "мгновенный") || p.Files < 10) return TFail("хороший переезд: " + PlanText(p));
                p = Mover.Check(from, Path.Combine(from, @"GAMMA\inside"), null, fine, never, null);
                if (p.CanGo || !HasLine(p, "bad", "внутри текущей")) return TFail("внутри старой: " + PlanText(p));
                p = Mover.Check(Path.Combine(from, "GAMMA"), from, null, fine, never, null);
                if (p.CanGo || !HasLine(p, "bad", "внутри новой")) return TFail("старая внутри новой: " + PlanText(p));
                p = Mover.Check(from, from + "\\", null, fine, never, null);
                if (p.CanGo || !HasLine(p, "bad", "та же")) return TFail("та же папка: " + PlanText(p));
                Directory.CreateDirectory(to); File.WriteAllText(Path.Combine(to, "x.txt"), "x");
                p = Mover.Check(from, to, null, fine, never, null);
                if (p.CanGo || !HasLine(p, "bad", "лежат файлы")) return TFail("непустая цель: " + PlanText(p));
                File.Delete(Path.Combine(to, "x.txt"));
                p = Mover.Check(from, to, null, fine, never, null);
                if (!p.CanGo) return TFail("пустая цель: " + PlanText(p));
                p = Mover.Check(from, to, null, delegate (string t, string a) { return "Только латиница, цифры, _ и -"; }, never, null);
                if (p.CanGo || !HasLine(p, "bad", "Только латиница")) return TFail("плохой путь: " + PlanText(p));
                p = Mover.Check(Path.Combine(b, "nothing"), to, null, fine, never, null);
                if (p.CanGo || !HasLine(p, "bad", "не найдена")) return TFail("нет исходной: " + PlanText(p));
                if (!Mover.Check(from, to, null, Safety.PathProblem, never, null).Lines.Exists(delegate (MoveLine l) { return l.Tone == "bad"; })) return TFail("настоящее правило путей пропустило папку в %TEMP%");

                // other drive (forced): the space, the time estimate, the Syncthing warning
                Directory.CreateDirectory(Path.Combine(from, ".stfolder"));
                Mover.ForceCopy = true;
                Mover.FreeSpace = delegate (string s) { return 1000000; };
                p = Mover.Check(from, to, null, fine, never, null);
                if (p.CanGo || p.Mode != "copy" || !HasLine(p, "bad", "свободно 0,0 ГБ, а нужно 2,0") || !HasLine(p, "warn", "Другой диск") || !HasLine(p, "warn", "Syncthing")) return TFail("мало места: " + PlanText(p));
                Mover.FreeSpace = delegate (string s) { return 500L * 1073741824; };
                p = Mover.Check(from, to, null, fine, never, null);
                if (!p.CanGo) return TFail("места хватает: " + PlanText(p));
                Mover.ForceCopy = false;

                // paths longer than 259 on the new place
                string b2 = Path.Combine(tmp, "mv_check2");
                string f2 = Path.Combine(b2, "old");
                string rel = @"GAMMA\" + new string('a', 45) + @"\" + new string('b', 45) + @"\" + new string('c', 45);
                WF(f2, rel + @"\f.txt", "x");
                string longTo = Path.Combine(b2, new string('n', 130));
                Mover.LongPaths = delegate () { return false; };
                p = Mover.Check(f2, longTo, null, fine, never, null);
                if (p.CanGo || !HasLine(p, "bad", "слишком длинный путь")) return TFail("длинный путь: " + PlanText(p));
                Mover.LongPaths = delegate () { return true; };
                p = Mover.Check(f2, longTo, null, fine, never, null);
                if (!p.CanGo || HasLine(p, "bad", "длинный")) return TFail("длинные пути включены: " + PlanText(p));

                // a program that runs from the folder (a real process of ours: a copy of ping.exe)
                string ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
                if (File.Exists(ping))
                {
                    Mover.Running = realRunning;
                    string probe = Path.Combine(from, @"GAMMA\gc_probe.exe");
                    File.Copy(ping, probe, true);
                    System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(probe, "-n 30 127.0.0.1");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    using (System.Diagnostics.Process pr = System.Diagnostics.Process.Start(psi))
                    {
                        try
                        {
                            bool seen = false;
                            for (int i = 0; i < 20 && !seen; i++)
                            {
                                System.Threading.Thread.Sleep(150);
                                p = Mover.Check(from, to, null, fine, never, null);
                                seen = HasLine(p, "bad", "gc_probe.exe");
                            }
                            if (!seen || p.CanGo) return TFail("работающая программа не замечена: " + PlanText(p));
                        }
                        finally { try { pr.Kill(); pr.WaitForExit(3000); } catch (Exception) { } }
                    }
                }
                return "OK";
            });
        }

        string TestNick(string tmp)
        {
            string d = Path.Combine(tmp, "nick");
            Directory.CreateDirectory(d);
            string c;
            if (NickProblem("", out c) == null || NickProblem("   ", out c) == null) return TFail("пустой ник принят");
            if (NickProblem(new string('x', 33), out c) == null) return TFail("33 символа приняты");
            if (NickProblem("a\tb", out c) == null || NickProblem("a\u0001b", out c) == null) return TFail("управляющие символы приняты");
            if (NickProblem("  Сталкер  ", out c) != null || c != "Сталкер") return TFail("обрезка пробелов");
            if (NickProblem(new string('я', 32), out c) != null) return TFail("32 символа не приняты");
            if (ReadNick(d) != DefaultNick()) return TFail("нет файла: ник не стандартный");
            string f = NickFile(d);
            if (WriteNick(d, "Сталкер") != null) return TFail("не записал в пустую папку");
            if (ReadNick(d) != "Сталкер") return TFail("не прочитал то, что записал");
            File.WriteAllText(f, "{\"host\":\"10.1.1.1:7777\",\"skipped\":[\"a\",\"b\"],\"obj\":{\"k\":1},\"n\":5,\"nick\":\"Old\"}", new UTF8Encoding(false));
            if (ReadNick(d) != "Old") return TFail("старый ник не прочитан");
            if (WriteNick(d, "Новый ник") != null) return TFail("не записал ник");
            string txt = File.ReadAllText(f, Encoding.UTF8);
            Dictionary<string, object> o = new JavaScriptSerializer().DeserializeObject(txt) as Dictionary<string, object>;
            if (o == null || (string)o["nick"] != "Новый ник" || (string)o["host"] != "10.1.1.1:7777" || ((System.Collections.IList)o["skipped"]).Count != 2 || !(o["obj"] is Dictionary<string, object>) || Convert.ToInt32(o["n"]) != 5) return TFail("другие ключи пострадали: " + txt);
            byte[] bytes = File.ReadAllBytes(f);
            if (bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB) return TFail("запись с BOM");
            if (File.Exists(f + ".tmp")) return TFail("остался .tmp");
            foreach (string bad in new string[] { "{ not json", "[1,2,3]", "\"text\"" })
            {
                File.WriteAllText(f, bad, new UTF8Encoding(false));
                string err = WriteNick(d, "X");
                if (err == null || File.ReadAllText(f) != bad) return TFail("файл «" + bad + "» перезаписан");
                if (ReadNick(d) != DefaultNick()) return TFail("плохой файл: ник не стандартный");
            }
            File.WriteAllText(f, "  \r\n", new UTF8Encoding(false));
            if (WriteNick(d, "Пустой") != null || ReadNick(d) != "Пустой") return TFail("пустой файл");
            return "OK";
        }

        // ------------------------------------------------------------ Alpha 4 F-U: the request file, the daemon shortcut, the daemon vs mover / add-mod, the role switch
        string RunFuSim()
        {
            string rq, lk, rn, rl, ml, ri, sl;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_fu_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try { rq = FuRequest(tmp); } catch (Exception e) { rq = "исключение " + e.Message; }
            try { lk = FuLnk(tmp); } catch (Exception e) { lk = "исключение " + e.Message; }
            try { rn = FuRunning(); } catch (Exception e) { rn = "исключение " + e.Message; }
            try { rl = FuRole(tmp); } catch (Exception e) { rl = "исключение " + e.Message; }
            try { ml = FuModdbLimit(); } catch (Exception e) { ml = "исключение " + e.Message; }
            try { ri = FuReinstall(tmp); } catch (Exception e) { ri = "исключение " + e.Message; }
            try { sl = FuStuckLoad(tmp); } catch (Exception e) { sl = "исключение " + e.Message; }
            try { Directory.Delete(tmp, true); } catch (Exception) { }
            return "\"fuRequest\":\"" + Esc(rq) + "\",\"fuLnk\":\"" + Esc(lk) + "\",\"fuRunning\":\"" + Esc(rn) + "\",\"fuRole\":\"" + Esc(rl) + "\",\"fuModdbLimit\":\"" + Esc(ml) + "\",\"fuReinstall\":\"" + Esc(ri) + "\",\"fuStuckLoad\":\"" + Esc(sl) + "\"";
        }

        // a second instance leaves load_request.txt alone; the running one takes it when idle and waits when busy
        string FuRequest(string tmp)
        {
            string dir = Path.Combine(tmp, "req");
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, "build.zip"), req = Path.Combine(dir, "load_request.txt");
            File.WriteAllText(zip, "x");
            string sf = loadFile, sr = loadRoot, rd = reqDir;
            bool sa = loadAuto, sh = hAuto, she = hEdit;
            int ss = screen; Page sp = pg; Job sj = job; double sPoll = reqPollAt; Action<string, string> sk = startLoadHook;
            try
            {
                loadFile = null; loadRoot = null; loadAuto = false;
                File.WriteAllText(req, zip + "\r\n" + Path.Combine(tmp, "game") + "\r\nauto\r\n", new UTF8Encoding(false));
                // 1) not the first instance: nothing is read, nothing is deleted
                StartupRequest(dir, false, false);
                if (!File.Exists(req) || loadFile != null) return "второй экземпляр тронул файл";
                // 2) simulation never reads it either
                StartupRequest(dir, true, true);
                if (!File.Exists(req) || loadFile != null) return "симуляция тронула файл";
                // 3) the running instance: busy (an install screen) -> the file stays
                List<string> started = new List<string>();
                startLoadHook = delegate (string f, string r) { started.Add(f + "|" + r); };
                reqDir = dir; pg = null; job = null; hEdit = false; hAuto = false;
                screen = 2; reqPollAt = 0;
                if (PollLoadRequest() || !File.Exists(req) || started.Count != 0) return "занятое окно взяло файл";
                screen = 3; pg = new Page(); reqPollAt = 0;
                if (PollLoadRequest() || !File.Exists(req) || started.Count != 0) return "открытая страница взяла файл";
                pg = null; reqPollAt = clock.Elapsed.TotalSeconds + 100;
                if (PollLoadRequest() || !File.Exists(req)) return "опрос чаще раза в 2 секунды";
                // 4) idle on the hub -> taken, deleted, the load starts with the folder and "auto"
                reqPollAt = 0;
                if (!PollLoadRequest() || File.Exists(req) || started.Count != 1 || started[0] != zip + "|" + Path.Combine(tmp, "game") || !loadAuto) return "свободное окно не взяло файл: " + string.Join(";", started.ToArray());
                // 5) the first instance at start-up takes it
                File.WriteAllText(req, zip + "\r\n", new UTF8Encoding(false));
                loadFile = null; loadAuto = false;
                StartupRequest(dir, true, false);
                if (File.Exists(req) || loadFile != zip || loadRoot != null) return "первый экземпляр не взял файл";
                // 6) a read-only request file is still taken and deleted
                File.WriteAllText(req, zip + "\r\n", new UTF8Encoding(false));
                File.SetAttributes(req, FileAttributes.ReadOnly);
                loadFile = null;
                StartupRequest(dir, true, false);
                if (File.Exists(req) || loadFile != zip) return "файл только для чтения не взят";
                // 7) a file that cannot be deleted is tried once, not again (same mtime); a newer file is tried
                File.WriteAllText(req, zip + "\r\n", new UTF8Encoding(false));
                started.Clear(); loadFile = null; screen = 3; pg = null; reqSkipKey = null;
                using (FileStream hold = new FileStream(req, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    reqPollAt = 0;
                    if (PollLoadRequest() || reqSkipKey == null || started.Count != 0) return "залипший файл: не запомнен";
                }
                reqPollAt = 0;
                if (PollLoadRequest() || !File.Exists(req) || started.Count != 0) return "залипший файл опрошен снова";
                File.SetLastWriteTime(req, DateTime.Now.AddMinutes(5)); reqPollAt = 0;
                if (!PollLoadRequest() || File.Exists(req) || started.Count != 1) return "новый файл после залипшего не взят";
                return "True";
            }
            finally
            {
                loadFile = sf; loadRoot = sr; loadAuto = sa; hAuto = sh; hEdit = she; screen = ss; pg = sp; job = sj; reqPollAt = sPoll; startLoadHook = sk; reqDir = rd;
            }
        }

        // the shortcut for the un-elevated daemon start; the start limit is one start in 30 s even from two threads (the daemon is never started here)
        string FuLnk(string tmp)
        {
            string root = Path.Combine(tmp, "lnkroot");
            Directory.CreateDirectory(root);
            string lnk = DaemonClient.EnsureLnk(root);
            if (lnk == null || !File.Exists(lnk) || lnk != Path.Combine(root, @"GAMMA Coop\net_daemon.lnk")) return "ярлык не создан";
            string target, work, args, icon;
            Mover.ReadLink(lnk, out target, out work, out args, out icon);
            if (!string.Equals(target, Path.Combine(root, "GAMMA Coop.exe"), StringComparison.OrdinalIgnoreCase) || args != "--net" || !string.Equals(work.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)) return "ярлык: " + target + " | " + args + " | " + work;
            File.SetLastWriteTime(lnk, new DateTime(2001, 1, 1));
            if (DaemonClient.EnsureLnk(root) != lnk || File.GetLastWriteTime(lnk).Year != 2001) return "ярлык переписан без нужды";
            // wrong arguments -> rewritten
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t);
            object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            sc.GetType().InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "--old" });
            sc.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            DaemonClient.EnsureLnk(root);
            Mover.ReadLink(lnk, out target, out work, out args, out icon);
            if (args != "--net") return "ярлык с другими аргументами не исправлен";
            // the start limit
            File.WriteAllText(Path.Combine(root, "GAMMA Coop.exe"), "x");
            DaemonClient c = new DaemonClient();
            c.Port = 1; c.Root = root;
            int calls = 0;
            c.Starter = delegate (string r) { System.Threading.Interlocked.Increment(ref calls); return true; };
            System.Threading.Thread[] ths = new System.Threading.Thread[4];
            for (int i = 0; i < ths.Length; i++)
            {
                ths[i] = new System.Threading.Thread(delegate () { try { c.Call("GET", "/gc/local/team", null); } catch (Exception) { } });
                ths[i].Start();
            }
            foreach (System.Threading.Thread th in ths) th.Join();
            if (calls != 1 || c.Starts != 1) return "старт чаще раза в 30 секунд: " + calls + "/" + c.Starts;
            return "True";
        }

        // Mover.Running ignores our own "GAMMA Coop.exe --net" and shows name + path of the rest; the stop before a move kills only that one (fakes, nothing real)
        string FuRunning()
        {
            string root = @"Q:\fake\Game";
            string exe = root + @"\GAMMA Coop.exe", mo = root + @"\GAMMA\ModOrganizer.exe", sub = root + @"\old\GAMMA Coop.exe";
            Func<string, List<string[]>> pr = Mover.Probe; Action<int> kl = Mover.Kill; Action<string> lg = Mover.Log;
            List<string[]> fake = new List<string[]>();
            List<int> killed = new List<int>();
            try
            {
                Mover.Log = delegate (string s) { };
                Mover.Probe = delegate (string r) { return new List<string[]>(fake); };
                Mover.Kill = delegate (int pid) { killed.Add(pid); fake.RemoveAll(delegate (string[] x) { return x[0] == pid.ToString(); }); };
                fake.Add(new string[] { "11", exe, "\"" + exe + "\" --net" });
                if (Mover.RunningFrom(root).Count != 0) return "демон считается помехой";
                fake.Add(new string[] { "12", exe, "\"" + exe + "\"" });
                fake.Add(new string[] { "13", mo, "" });
                fake.Add(new string[] { "14", sub, "--net" });
                List<string> run = Mover.RunningFrom(root);
                if (run.Count != 3 || !run.Contains("ModOrganizer.exe (" + mo + ")") || !run.Contains("GAMMA Coop.exe (" + exe + ")") || !run.Contains("GAMMA Coop.exe (" + sub + ")")) return "список помех: " + string.Join(" | ", run.ToArray());
                int n = Mover.StopDaemon(root);
                if (n != 1 || killed.Count != 1 || killed[0] != 11 || fake.Count != 3) return "остановка: " + n + " / " + string.Join(",", killed.ConvertAll<string>(delegate (int i) { return i.ToString(); }).ToArray());
                if (Mover.StopDaemon(root) != 0 || killed.Count != 1) return "остановка без демона что-то убила";
                // the pid was reused by another program between the list and the kill: nothing is killed
                int calls = 0;
                Mover.Probe = delegate (string r2) { calls++; return calls == 1 ? new List<string[]> { new string[] { "21", exe, "\"" + exe + "\" --net" } } : new List<string[]> { new string[] { "21", mo, "" } }; };
                killed.Clear();
                if (Mover.StopDaemon(root) != 0 || killed.Count != 0) return "убит процесс с переиспользованным pid";
                return "True";
            }
            finally { Mover.Probe = pr; Mover.Kill = kl; Mover.Log = lg; }
        }


        // ------------------------------------------------------------ Alpha 4 F-U 6-8: the friendly ModDB error, the reinstall question, the stuck load
        string FuModdbLimit()
        {
            string raw = "Error downloading ModDb record https://www.moddb.com/mods/x: Too Many Requests\r\n<!DOCTYPE html><html><head><title>Too Many Requests</title><style>body{color:red}</style></head>"
                + "<body><h1>Too Many Requests</h1><p>You are hitting our server repeatedly. Please check back in 59mins</p><script>var a = 1 < 2;</script></body></html>\r\nThe given key 'Added' was not present in the dictionary.";
            string f = FriendlyError(raw);
            if (!f.Contains("ModDB") || !f.Contains("59 мин") || f.Contains("<") || f.Contains(">") || !f.Contains("Повторить с места")) return "с минутами: " + f;
            string f2 = FriendlyError("Error downloading ModDb record: hitting our server repeatedly <p>wait</p>");
            if (!f2.Contains("около часа") || f2.Contains("<") || f2.Contains("мин")) return "без минут: " + f2;
            string html = "<html><head><style>x{}</style></head><body><h1>502 Bad Gateway</h1><p>nginx &amp; co</p><script>alert(1)</script>" + new string('w', 40) + " " + new string('z', 600) + "</body></html>";
            string g = FriendlyError(html);
            if (g.Contains("<") || g.Contains(">") || g.Length > 340 || !g.Contains("502 Bad Gateway") || !g.Contains("nginx & co") || g.Contains("alert") || !g.Contains("подробности в логе")) return "html: " + g;
            if (FriendlyError("Нет места на диске D:") != "Нет места на диске D:") return "короткий текст изменён";
            string longPlain = FriendlyError(new string('q', 50) + " " + new string('r', 500));
            if (longPlain.Length > 340) return "длинный текст не обрезан";
            return "True";
        }

        string FuReinstall(string tmp)
        {
            string sRoot = root; Page sp = pg; int ss = screen; bool sg = loadGuardTest;
            try
            {
                loadGuardTest = true;
                // 1) installed.json -> the question with the safe main button
                string r1 = Path.Combine(tmp, "re1");
                Directory.CreateDirectory(Path.Combine(r1, "GAMMA Coop"));
                File.WriteAllText(Coop.InstalledJson(r1), "{}");
                root = r1; screen = 3; pg = null;
                HubEnter(0);
                if (pg == null || pg.Title != "ИГРА УЖЕ УСТАНОВЛЕНА" || !pg.Keys.StartsWith("[Enter] Не переустанавливать") || !pg.Keys.Contains("[F5] Запустить G.A.M.M.A.") || !pg.Keys.Contains("[Y] Всё равно переустановить")) return "нет вопроса при installed.json";
                if (pg.Lines.Count == 0 || !string.Join(" ", pg.Lines.ToArray()).Contains(r1)) return "в вопросе нет папки";
                if (screen != 3) return "экран сменился до ответа";
                // Enter = back to the hub
                HubKey(Key(ConsoleKey.Enter, '\r'));
                if (pg != null || screen != 3) return "Enter не вернул в меню";
                // Y = the normal start of the install
                HubEnter(0);
                HubKey(Key(ConsoleKey.Y, 'y'));
                if (pg != null || screen != 0) return "[Y] не начал установку";
                // 2) ModOrganizer.exe + 600 mod folders
                string r2 = Path.Combine(tmp, "re2");
                WF(r2, @"GAMMA\ModOrganizer.exe", "x");
                for (int i = 0; i < 600; i++) Directory.CreateDirectory(Path.Combine(r2, @"GAMMA\mods\m" + i));
                root = r2; screen = 3; pg = null;
                HubEnter(0);
                if (pg == null || pg.Title != "ИГРА УЖЕ УСТАНОВЛЕНА" || !string.Join(" ", pg.Lines.ToArray()).Contains("~600")) return "нет вопроса при 600 модах";
                // 3) an unfinished install: no question
                string r3 = Path.Combine(tmp, "re3");
                Directory.CreateDirectory(Path.Combine(r3, "GAMMA Coop"));
                File.WriteAllText(Coop.InstalledJson(r3), "{}");
                ProgressFile.Create(r3, "b", "v");
                root = r3; screen = 3; pg = null;
                HubEnter(0);
                if (pg != null || screen != 0) return "незаконченная установка спросила";
                // 4) an empty folder, and 5) ModOrganizer.exe with few mods
                string r4 = Path.Combine(tmp, "re4");
                Directory.CreateDirectory(r4);
                root = r4; screen = 3; pg = null;
                HubEnter(0);
                if (pg != null || screen != 0) return "пустая папка спросила";
                string r5 = Path.Combine(tmp, "re5");
                WF(r5, @"GAMMA\ModOrganizer.exe", "x");
                Directory.CreateDirectory(Path.Combine(r5, @"GAMMA\mods\a"));
                root = r5; screen = 3; pg = null;
                HubEnter(0);
                if (pg != null || screen != 0) return "малая папка спросила";
                return "True";
            }
            finally { root = sRoot; pg = sp; screen = ss; loadGuardTest = sg; }
        }

        string FuStuckLoad(string tmp)
        {
            // a) the anomaly files the installed build replaced do not count as bad
            string r = Path.Combine(tmp, "st_a");
            Directory.CreateDirectory(Path.Combine(r, @"GAMMA Coop\builds"));
            File.WriteAllText(Coop.InstalledJson(r), "{\"buildId\":\"bid1\"}");
            string zip = Path.Combine(r, @"GAMMA Coop\builds\GAMMA_Coop_build_20261201-1000.zip");
            using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (StreamWriter w = new StreamWriter(z.CreateEntry("manifest.json").Open(), new UTF8Encoding(false))) w.Write("{\"build\":\"GAMMA Coop\",\"format\":2,\"buildId\":\"bid1\",\"created\":\"2026-12-01T10:00:00\"}");
                using (StreamWriter w = new StreamWriter(z.CreateEntry("anomaly/bin/custom.dll").Open())) w.Write("x");
                using (StreamWriter w = new StreamWriter(z.CreateEntry("anomaly/gamedata/scripts/x.script").Open())) w.Write("x");
            }
            Engine e = new Engine(r, null, delegate (string s) { }, true, Path.Combine(tmp, "app"));
            e.Feed("{\"type\":\"checksum\",\"file\":\"bin\\\\CUSTOM.dll\",\"status\":\"Mismatch\"}");
            e.Feed("{\"type\":\"checksum\",\"file\":\"gamedata/scripts/x.script\",\"status\":\"Mismatch\"}");
            if (e.ChkBad != 0 || e.ChkOwned != 2) return "файлы сборки сочтены плохими: " + e.ChkBad + "/" + e.ChkOwned;
            e.Feed("{\"type\":\"checksum\",\"file\":\"bin/other.dll\",\"status\":\"Mismatch\"}");
            e.Feed("{\"type\":\"checksum\",\"file\":\"bin/custom.dll\",\"status\":\"Ok\"}");
            if (e.ChkBad != 1 || e.ChkOwned != 2) return "чужой файл не сочтён плохим: " + e.ChkBad + "/" + e.ChkOwned;
            e.Feed("{\"type\":\"checksum\",\"file\":\"" + Path.Combine(r, @"ANOMALY\bin\custom.dll").Replace("\\", "\\\\") + "\",\"status\":\"Mismatch\"}");   // the CLI may give a full path
            if (e.ChkBad != 1 || e.ChkOwned != 3) return "полный путь файла сборки не узнан: " + e.ChkBad + "/" + e.ChkOwned;
            string r0 = Path.Combine(tmp, "st_none");
            Directory.CreateDirectory(r0);
            Engine e0 = new Engine(r0, null, delegate (string s) { }, true, Path.Combine(tmp, "app"));
            e0.Feed("{\"type\":\"checksum\",\"file\":\"bin/custom.dll\",\"status\":\"Mismatch\"}");
            if (e0.ChkBad != 1 || e0.ChkOwned != 0) return "без сборки поведение изменилось";

            // b) StartLoad over an install that stopped at the Anomaly check
            string sRoot = root; Page sp = pg; int ss = screen; bool sg = loadGuardTest, sj = syncJobs, sh = hStuckLoad;
            try
            {
                loadGuardTest = true; syncJobs = true;
                string g = Path.Combine(tmp, "st_b");
                WF(g, @"GAMMA\ModOrganizer.exe", "x");
                for (int i = 0; i < 120; i++) Directory.CreateDirectory(Path.Combine(g, @"GAMMA\mods\m" + i));
                ProgressFile pf = ProgressFile.Create(g, "b", "v");
                pf.MarkDone("tool"); pf.MarkDone("config"); pf.MarkDone("install");
                screen = 3; pg = null; hStuckLoad = false;
                StartLoad(null, g);
                if (pg == null || pg.Title != "УСТАНОВКА НЕ ЗАКОНЧЕНА" || !pg.Keys.StartsWith("[Enter] Загрузить сборку всё равно") || !pg.Keys.Contains("[1] Сначала доустановить")) return "нет предупреждения: " + (pg == null ? "null" : pg.Title);
                pg.OnEnter(0);
                if (!hStuckLoad || (pg != null && pg.Title == "УСТАНОВКА НЕ ЗАКОНЧЕНА") || pg == null && job == null) return "Enter не продолжил загрузку";
                // the install failed at the Anomaly check: "install" is un-marked, the error says so
                hStuckLoad = false; pg = null; job = null;
                pf.Unmark("install"); pf.SetRunning(false, "Anomaly не прошла проверку (3 из 900 файлов)");
                StartLoad(null, g);
                if (pg == null || pg.Title != "УСТАНОВКА НЕ ЗАКОНЧЕНА") return "после ошибки проверки Anomaly нет предупреждения";
                // an early stage: the old hard block
                string g2 = Path.Combine(tmp, "st_c");
                WF(g2, @"GAMMA\ModOrganizer.exe", "x");
                for (int i = 0; i < 120; i++) Directory.CreateDirectory(Path.Combine(g2, @"GAMMA\mods\m" + i));
                ProgressFile p2 = ProgressFile.Create(g2, "b", "v");
                p2.MarkDone("tool");
                pg = null; hStuckLoad = false;
                StartLoad(null, g2);
                if (pg == null || pg.Title != "НЕЛЬЗЯ ПРИМЕНИТЬ" || hStuckLoad) return "ранняя стадия не заблокирована";
                // no GAMMA base: blocked
                string g3 = Path.Combine(tmp, "st_d");
                ProgressFile p3 = ProgressFile.Create(g3, "b", "v");
                p3.MarkDone("tool"); p3.MarkDone("config"); p3.MarkDone("install");
                pg = null;
                StartLoad(null, g3);
                if (pg == null || pg.Title != "НЕЛЬЗЯ ПРИМЕНИТЬ") return "без базы не заблокировано";
                // success: the install is finished
                if (!FinishStuckLoad(g, null) || !ProgressFile.Load(g).Finished) return "после загрузки установка не закончена";
                return "True";
            }
            finally { root = sRoot; pg = sp; screen = ss; loadGuardTest = sg; syncJobs = sj; hStuckLoad = sh; job = null; hAuto = false; }
        }

        string RoleLine() { foreach (string l in pg.Lines) if (l.StartsWith("Роль этого ПК")) return l; return ""; }

        // role.txt: read / write / unknown, and the settings row
        string FuRole(string tmp)
        {
            string root = Path.Combine(tmp, "rolegame");
            Directory.CreateDirectory(root);
            if (ReadRole(root) != "") return "нет файла";
            if (WriteRole(root, "host") != null || ReadRole(root) != "host") return "host не записан";
            string f = Coop.RoleFile(root);
            byte[] b = File.ReadAllBytes(f);
            if (Encoding.ASCII.GetString(b) != "host" || File.Exists(f + ".tmp")) return "формат файла";
            if (WriteRole(root, "friend") != null || ReadRole(root) != "friend") return "friend не записан";
            if (WriteRole(root, "boss") == null || ReadRole(root) != "friend") return "чужое слово записано";
            File.WriteAllText(f, "banana", new UTF8Encoding(false));
            if (ReadRole(root) != "") return "чужое слово прочитано";
            File.WriteAllText(f, "\uFEFFHost\r\n", new UTF8Encoding(false));
            if (ReadRole(root) != "host") return "BOM / регистр / перевод строки";
            File.Delete(f);
            // the row on the settings page and its keys
            string old = simMediaRoot; int ss = screen; Page sp = pg;
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "GAMMA"));
                simMediaRoot = root; screen = 3; pg = null;
                ShowSettings(root);
                if (RoleLine() != "Роль этого ПК: не задана — определяется сама   ([H] хост, [F] друг)" || (string)pg.Data["role"] != "") return "строка без роли: " + RoleLine();
                pg.Hot[ConsoleKey.H]();
                if (ReadRole(root) != "host" || !RoleLine().StartsWith("Роль этого ПК: Хост") || (string)pg.Data["role"] != "host") return "[H]";
                pg.Hot[ConsoleKey.F]();
                if (ReadRole(root) != "friend" || !RoleLine().StartsWith("Роль этого ПК: Друг")) return "[F]";
                Directory.Delete(Path.Combine(root, "GAMMA"));
                ShowSettings(root);
                if (!RoleLine().StartsWith("Роль этого ПК: Сначала установи игру") || (bool)pg.Data["roleOk"]) return "нет игры: строка не выключена";
                File.Delete(f);
                pg.Hot[ConsoleKey.H]();
                if (File.Exists(f)) return "нет игры, а роль записана";
                return "True";
            }
            finally { simMediaRoot = old; screen = ss; pg = sp; msg = null; }
        }

        // ------------------------------------------------------------ Alpha 6: a friend's [U] «Обновиться от хоста»
        class A6Srv
        {
            public readonly TcpListener L;
            public readonly int Port;
            public volatile int Hits;
            public volatile string LastReq = "";
            readonly string body;
            readonly bool garbage;
            volatile bool stop;

            public A6Srv(string json, bool garbage)
            {
                body = json; this.garbage = garbage;
                L = new TcpListener(IPAddress.Loopback, 0);
                L.Start();
                Port = ((IPEndPoint)L.LocalEndpoint).Port;
                Thread th = new Thread(Loop);
                th.IsBackground = true;
                th.Start();
            }

            void Loop()
            {
                while (!stop)
                {
                    try
                    {
                        using (TcpClient c = L.AcceptTcpClient())
                        {
                            Hits++;
                            NetworkStream ns = c.GetStream();
                            ns.ReadTimeout = 2000;
                            StringBuilder sb = new StringBuilder();
                            byte[] buf = new byte[1024];
                            while (sb.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
                            {
                                int n = ns.Read(buf, 0, buf.Length);
                                if (n <= 0) break;
                                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                            }
                            LastReq = sb.ToString();
                            byte[] resp;
                            if (garbage) { resp = new byte[300]; new Random(5).NextBytes(resp); }
                            else
                            {
                                byte[] b = new UTF8Encoding(false).GetBytes(body);
                                byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\n\r\n");
                                resp = new byte[h.Length + b.Length];
                                Buffer.BlockCopy(h, 0, resp, 0, h.Length); Buffer.BlockCopy(b, 0, resp, h.Length, b.Length);
                            }
                            ns.Write(resp, 0, resp.Length);
                        }
                    }
                    catch (Exception) { if (stop) return; }
                }
            }

            public void Stop() { stop = true; try { L.Stop(); } catch (Exception) { } }
        }

        static int A6ClosedPort()
        {
            TcpListener t = new TcpListener(IPAddress.Loopback, 0);
            t.Start();
            int p = ((IPEndPoint)t.LocalEndpoint).Port;
            t.Stop();
            return p;
        }

        static void A6Zip(string path, string manifest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (FileStream fs = new FileStream(path, FileMode.Create))
            using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                ZipArchiveEntry e = z.CreateEntry("manifest.json");
                using (StreamWriter w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(manifest);
            }
        }

        static HostInfo A6Host(string id, string app)
        {
            HostInfo h = new HostInfo();
            h.Host = "127.0.0.1"; h.Port = 27070; h.BuildId = id; h.Created = "2026-12-09T18:40:00Z"; h.Source = "HOST-PC"; h.App = app;
            return h;
        }

        static HostInfo A6Fail(string why) { HostInfo h = new HostInfo(); h.Fail = why; return h; }

        string RunA6Sim()
        {
            string probe = "no", friend = "no", sett = "no", stay = "no";
            try { probe = RunA6Probe(); } catch (Exception e) { probe = "ошибка " + e.Message; }
            try { friend = RunA6Friend(); } catch (Exception e) { friend = "ошибка " + e.Message; }
            try { sett = RunA6Settings(); } catch (Exception e) { sett = "ошибка " + e.Message; }
            try { stay = RunA6AutoStay(); } catch (Exception e) { stay = "ошибка " + e.Message; }
            string lnk = "no";
            try { lnk = RunA6Shortcut(); } catch (Exception e) { lnk = "ошибка " + e.Message; }
            screen = 3; pg = null; msg = null;
            return "\"a6Probe\":\"" + Esc(probe) + "\",\"a6FriendU\":\"" + Esc(friend) + "\",\"a6Settings\":\"" + Esc(sett) + "\",\"a6AutoStay\":\"" + Esc(stay) + "\",\"a6Shortcut\":\"" + Esc(lnk) + "\"";
        }

        static string LnkDesc(string lnk)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t);
            object l = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            return Convert.ToString(l.GetType().InvokeMember("Description", System.Reflection.BindingFlags.GetProperty, null, l, null));
        }

        // the desktop shortcut «G.A.M.M.A. Coop»: the G.A.M.M.A. icon when the modpack has one, our description, the old «GAMMA Coop» goes only when it is ours
        string RunA6Shortcut()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "gc_a6l_" + Guid.NewGuid().ToString("N"));
            try
            {
                string tg, wk, ar, ic;
                Action<string> lg = delegate (string x) { };
                // 1) an icon in the modpack, the old shortcuts of ours: both go, the new one points to the launcher with the G.A.M.M.A. icon
                string g = Path.Combine(tmp, "g"), desk = Path.Combine(tmp, "desk");
                string ico = Path.Combine(g, @"GAMMA\.Grok's Modpack Installer\G.A.M.M.A.\modpack_data\modpack_icon.ico");
                string exe = Path.Combine(g, "GAMMA Coop.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(ico)); Directory.CreateDirectory(desk);
                File.WriteAllBytes(ico, new byte[] { 0, 0, 1, 0 }); File.WriteAllBytes(exe, new byte[] { 77, 90 });
                Coop.MakeShortcut(Path.Combine(desk, "GAMMA Coop.lnk"), exe, g);
                Coop.MakeShortcut(Path.Combine(desk, "GAMMA Coop — сборка.lnk"), exe, g);
                Engine.PlaceGameShortcut(desk, g, exe, lg);
                string nl = Path.Combine(desk, Engine.GameLnkName);
                if (!File.Exists(nl)) return TFail("нет нового ярлыка");
                if (File.Exists(Path.Combine(desk, "GAMMA Coop.lnk")) || File.Exists(Path.Combine(desk, "GAMMA Coop — сборка.lnk"))) return TFail("старые ярлыки остались");
                Mover.ReadLink(nl, out tg, out wk, out ar, out ic);
                if (!string.Equals(tg, exe, StringComparison.OrdinalIgnoreCase)) return TFail("цель " + tg);
                if (!string.Equals(wk.TrimEnd('\\'), g, StringComparison.OrdinalIgnoreCase)) return TFail("папка " + wk);
                if (!string.Equals(ic, ico + ",0", StringComparison.OrdinalIgnoreCase)) return TFail("значок " + ic);
                string ds = LnkDesc(nl);
                if (ds != "G.A.M.M.A. Coop — игра с друзьями") return TFail("описание " + ds);
                // 2) no icon in the modpack; somebody else's «GAMMA Coop.lnk» (not our launcher) stays
                string g2 = Path.Combine(tmp, "g2"), desk2 = Path.Combine(tmp, "desk2");
                string exe2 = Path.Combine(g2, "GAMMA Coop.exe");
                Directory.CreateDirectory(g2); Directory.CreateDirectory(desk2);
                File.WriteAllBytes(exe2, new byte[] { 77, 90 });
                Coop.MakeShortcut(Path.Combine(desk2, "GAMMA Coop.lnk"), @"C:\Windows\notepad.exe", @"C:\Windows");
                Engine.PlaceGameShortcut(desk2, g2, exe2, lg);
                if (!File.Exists(Path.Combine(desk2, "GAMMA Coop.lnk"))) return TFail("чужой ярлык «GAMMA Coop» удалён");
                Mover.ReadLink(Path.Combine(desk2, Engine.GameLnkName), out tg, out wk, out ar, out ic);
                if (!string.Equals(ic, exe2 + ",0", StringComparison.OrdinalIgnoreCase)) return TFail("значок без иконки сборки " + ic);
                // 3) a second run over an existing new shortcut: still one, same target
                Engine.PlaceGameShortcut(desk, g, exe, lg);
                if (Directory.GetFiles(desk, "*.lnk").Length != 1) return TFail("ярлыков после повтора: " + Directory.GetFiles(desk, "*.lnk").Length);
                return "True";
            }
            finally { try { Directory.Delete(tmp, true); } catch (Exception) { } }
        }

        // the real probe against real local sockets: the address order, the dedupe, no address / nobody there / garbage
        string RunA6Probe()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "gc_a6p_" + Guid.NewGuid().ToString("N"));
            A6Srv s1 = null, s2 = null, sg = null;
            Func<string, HostInfo> oldHook = HostCheck.Hook;
            HostCheck.Hook = null;
            try
            {
                Directory.CreateDirectory(tmp);
                List<string> log = new List<string>();
                Action<string> lg = delegate (string x) { log.Add(x); };
                s1 = new A6Srv("{\"buildId\":\"4311f2b23923\",\"created\":\"2026-12-09T18:40:00Z\",\"sourceComputer\":\"HOST-PC\",\"app\":\"Alpha 6\",\"files\":3,\"bytes\":10}", false);
                s2 = new A6Srv("{\"buildId\":\"aaaaaaaaaaaa\",\"created\":\"\",\"sourceComputer\":\"OTHER\",\"app\":\"Alpha 5\"}", false);
                sg = new A6Srv("", true);
                int closed = A6ClosedPort();

                // launcher.json "host" with a port
                string g1 = Path.Combine(tmp, "g1");
                WF(g1, @"GAMMA Coop\launcher.json", "{\"host\":\"127.0.0.1:" + s1.Port + "\"}");
                HostInfo a = HostCheck.Probe(g1, null, lg);
                bool p1 = a.Fail == "" && a.BuildId == "4311f2b23923" && a.App == "Alpha 6" && a.Source == "HOST-PC" && a.Created == "2026-12-09T18:40:00Z" && a.Port == s1.Port && a.Host == "127.0.0.1" && s1.LastReq.StartsWith("GET /gc/info HTTP/1.1");

                // an unreachable launcher.json host, then the hostAddresses of a build zip
                string g2 = Path.Combine(tmp, "g2");
                WF(g2, @"GAMMA Coop\launcher.json", "{\"host\":\"127.0.0.1:" + closed + "\"}");
                A6Zip(Path.Combine(g2, @"GAMMA Coop\builds\GAMMA_Coop_build_x.zip"), "{\"buildId\":\"4311f2b23923\",\"hostAddresses\":[\"127.0.0.1\"],\"syncPort\":" + s1.Port + "}");
                log.Clear();
                HostInfo b = HostCheck.Probe(g2, null, lg);
                bool p2 = b.Fail == "" && b.BuildId == "4311f2b23923" && b.Port == s1.Port && log.Exists(delegate (string x) { return x.Contains(":" + closed + " "); });

                // the daemon's address answers first; the same address from two sources is tried once
                int hits1 = s1.Hits;
                HostInfo c = HostCheck.Probe(g1, delegate () { return "127.0.0.1:" + s2.Port; }, lg);
                bool p3 = c.BuildId == "aaaaaaaaaaaa" && c.Source == "OTHER" && s1.Hits == hits1;
                log.Clear();
                HostInfo c2 = HostCheck.Probe(g2, delegate () { return "127.0.0.1:" + closed; }, lg);
                int tried = 0;
                foreach (string x in log) if (x.Contains(":" + closed + " ")) tried++;
                bool p3b = c2.Fail == "" && tried == 1;

                // nothing known / the daemon throws
                string g4 = Path.Combine(tmp, "g4");
                Directory.CreateDirectory(g4);
                HostInfo d = HostCheck.Probe(g4, delegate () { return ""; }, lg);
                HostInfo d2 = HostCheck.Probe(g4, delegate () { throw new Exception("лаунчер молчит"); }, lg);
                HostInfo d3 = HostCheck.Probe(null, null, lg);
                bool p4 = d.Fail == "noaddr" && d.BuildId.Length == 0 && d2.Fail == "noaddr" && d3.Fail == "noaddr";

                // only a closed port; a server that sends garbage
                string g5 = Path.Combine(tmp, "g5");
                WF(g5, @"GAMMA Coop\launcher.json", "{\"host\":\"127.0.0.1:" + closed + "\"}");
                Stopwatch sw = Stopwatch.StartNew();
                HostInfo e1 = HostCheck.Probe(g5, null, lg);
                bool p5 = e1.Fail == "offline" && sw.ElapsedMilliseconds < 4000;
                string g6 = Path.Combine(tmp, "g6");
                WF(g6, @"GAMMA Coop\launcher.json", "{\"host\":\"127.0.0.1:" + sg.Port + "\"}");
                sw.Reset(); sw.Start();
                HostInfo e2 = HostCheck.Probe(g6, null, lg);
                bool p6 = e2.Fail == "offline" && sg.Hits >= 1 && sw.ElapsedMilliseconds < 6000;
                string res = p1 && p2 && p3 && p3b && p4 && p5 && p6 ? "True" : "False " + Bits(new bool[] { p1, p2, p3, p3b, p4, p5, p6 });
                return res;
            }
            finally
            {
                HostCheck.Hook = oldHook;
                if (s1 != null) s1.Stop();
                if (s2 != null) s2.Stop();
                if (sg != null) sg.Stop();
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
        }

        // the walk of a friend's [U] (fake daemon + the probe hook)
        string RunA6Friend()
        {
            bool oSync = syncJobs, oFriend = simFriend, oLoadAuto = loadAuto, oStay = hAutoStay;
            string oMy = simMyId, oZip = teamLoadedZip, oState = hostState;
            HostInfo oInfo = hostInfo;
            DateTime oAt = hostProbeAt;
            FakeDaemon oFake = fakeD;
            Action<string, string> oLoad = startLoadHook;
            Func<string, HostInfo> oHook = HostCheck.Hook;
            Func<string, string, string> oDc = daemonCallHook;
            SelfUpdate.CheckResult oUp = upCheck;
            int oScreen = screen;
            ConsoleKeyInfo enter = Key(ConsoleKey.Enter, '\r'), esc = Key(ConsoleKey.Escape, (char)27);
            try
            {
                syncJobs = true; simFriend = true; simMyId = "3f04cc32654a"; teamLoadedZip = ""; daemonCallHook = null;
                upCheck = new SelfUpdate.CheckResult { Current = "Alpha 3", Latest = "Alpha 4", Newer = true };
                fakeD = new FakeDaemon("friend"); fakeD.AppDir = appDir;
                HostInfo cur = A6Host("4311f2b23923", "Alpha 6");
                HostCheck.Hook = delegate (string r) { return cur; };
                List<string> loads = new List<string>();
                startLoadHook = delegate (string f, string rr) { loads.Add(f + "|" + loadAuto + "|" + hAutoStay + "|" + (teamLoadedZip == f)); };
                screen = 3; pg = null; msg = null;

                // the host has a newer build: the offer, then the download follows the daemon and the load starts automatic + staying
                HubKey(Key(ConsoleKey.U, 'u')); ViewCheck("hub: [a6] host update");
                string t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool f1 = pg != null && pg.Kind == "hostUpdate" && pg.Title == "ОБНОВИТЬСЯ ОТ ХОСТА" && t.Contains("У хоста новая сборка: id 4311f2b2 от ") && t.Contains(", с HOST-PC, установщик хоста Alpha 6. У тебя: 3f04cc32, установщик " + Coop.CurrentVersion + ".")
                    && t.Contains("Скачаю только отличающиеся файлы и сразу применю; моды, которых нет у хоста, уйдут в резерв как обычно.") && pg.Keys == "[Enter] Обновиться   [Esc] Назад" && hostState == "online";
                HubKey(enter);
                string zip = fakeD.UZip;
                bool f2 = zip.Length > 0 && fakeD.Posts.Contains("update") && loads.Count == 1 && loads[0] == zip + "|True|True|True" && teamLoadedZip == zip && job == null;
                loadAuto = false; hAutoStay = false; pg = null;

                // the same build: nothing to download; the host's app differs -> one more line
                cur = A6Host("3F04CC32654A", "Alpha 7");
                HubKey(Key(ConsoleKey.U, 'u')); ViewCheck("hub: [a6] host same");
                t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool f3 = pg != null && pg.Kind == "info" && t.Contains("У тебя сборка хоста (id 3f04cc32), установщик " + Coop.CurrentVersion) && t.Contains("у хоста установщик Alpha 7 — подтянется со следующей сборкой хоста") && pg.Keys == "[Enter] В меню";
                HubKey(enter);
                cur = A6Host("3f04cc32654a", Coop.CurrentVersion);
                HubKey(Key(ConsoleKey.U, 'u'));
                t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool f3b = pg != null && pg.Kind == "info" && !t.Contains("подтянется") && loads.Count == 1;
                HubKey(enter);

                // the host is not there: R is the main button, [G] goes to GitHub and not to the base helper
                cur = A6Fail("offline");
                HubKey(Key(ConsoleKey.U, 'u')); ViewCheck("hub: [a6] host offline");
                t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool rPrimary = false;
                if (pg != null)
                {
                    Dictionary<string, object> ps = BuildSnapshot()["page"] as Dictionary<string, object>;
                    foreach (object o in (List<object>)ps["keys"]) { Dictionary<string, object> kd = (Dictionary<string, object>)o; if ((string)kd["k"] == "R" && kd.ContainsKey("primary")) rPrimary = true; else if (kd.ContainsKey("primary")) rPrimary = false; }
                }
                bool f4 = pg != null && pg.Kind == "hostOffline" && t.Contains("Хост не в сети — попроси его открыть GAMMA Coop или запустить игру. Нужен Radmin VPN у обоих.")
                    && pg.Keys == "[R] Проверить снова   [G] Обновить установщик с GitHub   [Esc] Назад" && rPrimary && hostState == "offline";
                HubKey(Key(ConsoleKey.G, 'g')); ViewCheck("hub: [a6] github confirm");
                t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool f5 = pg != null && pg.Kind == "selfUpdate" && job == null && t.Contains("Это обновит только установщик; сборка (моды) останется прежней до обновления от хоста") && pg.Data != null && (bool)pg.Data["friend"];
                HubKey(esc);
                bool f5b = pg == null;
                upCheck = new SelfUpdate.CheckResult { Current = "Alpha 6", Latest = "Alpha 6", Newer = false };
                HubKey(Key(ConsoleKey.U, 'u'));
                HubKey(Key(ConsoleKey.G, 'g'));
                bool f6 = pg != null && pg.Kind == "hostOffline" && msg == "У тебя последняя версия с GitHub" && job == null;
                cur = A6Host("4311f2b23923", "Alpha 6");
                HubKey(Key(ConsoleKey.R, 'r'));
                bool f7 = pg != null && pg.Kind == "hostUpdate" && hostState == "online";
                HubKey(esc);

                // no address at all
                cur = A6Fail("noaddr");
                HubKey(Key(ConsoleKey.U, 'u')); ViewCheck("hub: [a6] host noaddr");
                t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool f8 = pg != null && pg.Kind == "hostOffline" && t.Contains("Не знаю адрес хоста: вступи в его команду ([T] Команда → код приглашения) или загрузи его сборку ([2]).") && hostState == "noaddr" && pg.Keys.StartsWith("[R] ");
                HubKey(esc);

                // the daemon says «error»
                cur = A6Host("4311f2b23923", "Alpha 6");
                daemonCallHook = delegate (string m, string b) { return "{\"update\":{\"state\":\"error\",\"text\":\"Хост не нашёл нужные файлы\",\"frac\":0,\"zip\":\"\"}}"; };
                HubKey(Key(ConsoleKey.U, 'u'));
                HubKey(enter); ViewCheck("hub: [a6] host error");
                t = pg != null ? string.Join("\n", pg.WText.ToArray()) : "";
                bool f9 = pg != null && pg.Kind == "error" && t.Contains("Хост не нашёл нужные файлы") && loads.Count == 1 && !hAutoStay;
                HubKey(enter);
                bool f10 = pg == null && job == null;
                string res = f1 && f2 && f3 && f3b && f4 && f5 && f5b && f6 && f7 && f8 && f9 && f10 ? "True" : "False " + Bits(new bool[] { f1, f2, f3, f3b, f4, f5, f5b, f6, f7, f8, f9, f10 });
                return res;
            }
            finally
            {
                syncJobs = oSync; simFriend = oFriend; loadAuto = oLoadAuto; hAutoStay = oStay; simMyId = oMy; teamLoadedZip = oZip; hostState = oState; hostInfo = oInfo; hostProbeAt = oAt;
                fakeD = oFake; startLoadHook = oLoad; HostCheck.Hook = oHook; daemonCallHook = oDc; upCheck = oUp;
                screen = oScreen; pg = null; msg = null; job = null;
            }
        }

        // the row «Установщик» of a friend on the settings page, its [U] / [G], the quiet look at the host, the banner
        string RunA6Settings()
        {
            bool oSync = syncJobs, oFriend = simFriend;
            string oMy = simMyId, oState = hostState, oMedia = simMediaRoot;
            HostInfo oInfo = hostInfo;
            DateTime oAt = hostProbeAt;
            Func<string, HostInfo> oHook = HostCheck.Hook;
            SelfUpdate.CheckResult oUp = upCheck;
            int oScreen = screen;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_a6s_" + Guid.NewGuid().ToString("N"));
            ConsoleKeyInfo enter = Key(ConsoleKey.Enter, '\r'), esc = Key(ConsoleKey.Escape, (char)27);
            try
            {
                string game = Path.Combine(tmp, "game");
                MakeTree(game);
                simMediaRoot = game; syncJobs = true; simFriend = true; simMyId = "3f04cc32654a";
                upCheck = new SelfUpdate.CheckResult { Current = "Alpha 3", Latest = "Alpha 4", Newer = true };
                int calls = 0;
                HostInfo cur = A6Host("4311f2b23923", "Alpha 6");
                HostCheck.Hook = delegate (string r) { calls++; return cur; };
                hostInfo = null; hostState = ""; hostProbeAt = DateTime.MinValue;
                screen = 3; pg = null; msg = null;

                HubKey(Key(ConsoleKey.N, 'n')); ViewCheck("hub: [a6] settings friend");
                Dictionary<string, object> up = pg != null && pg.Data != null ? pg.Data["installer"] as Dictionary<string, object> : null;
                bool s1 = pg != null && pg.Kind == "settings" && calls == 1 && pg.Items.Count == 8 && pg.Items[5] == "Установщик: Alpha 3 · сборка у тебя 3f04cc32, у хоста 4311f2b2 — [U] обновиться от хоста"
                    && up != null && (string)up["mode"] == "friend" && (string)up["mine"] == "3f04cc32" && (string)up["host"] == "4311f2b2" && (string)up["hostState"] == "online" && (string)up["hostApp"] == "Alpha 6"
                    && pg.Keys.Contains("[U] Обновиться от хоста") && pg.Keys.Contains("[G] Обновить установщик с GitHub");

                // every state of the row (the page refreshes itself when the look at the host ends)
                string ver = "Alpha 3", head = "Установщик: " + ver + " · сборка у тебя 3f04cc32";
                cur = A6Host("3f04cc32654a", "Alpha 6"); hostInfo = cur; hostState = "online"; hostVer++; pg.Tick();
                bool s2 = pg.Items[5] == head + ", у хоста такая же ✓";
                hostInfo = A6Fail("offline"); hostState = "offline"; hostVer++; pg.Tick();
                bool s3 = pg.Items[5] == head + ", хост не в сети — [U] проверить снова";
                hostInfo = A6Fail("noaddr"); hostState = "noaddr"; hostVer++; pg.Tick();
                bool s4 = pg.Items[5] == head + ", адрес хоста неизвестен — [U] подробнее";
                hostInfo = null; hostState = "checking"; hostVer++; pg.Tick();
                bool s5 = pg.Items[5] == head + ", проверяю хост…" && (string)((Dictionary<string, object>)pg.Data["installer"])["hostState"] == "checking";

                // [G] opens the GitHub path, not the base helper
                HubKey(Key(ConsoleKey.G, 'g'));
                bool s6 = pg != null && pg.Kind == "selfUpdate" && job == null && (bool)pg.Data["friend"];
                HubKey(esc);

                // a fresh look is not repeated within a minute, a stale one is
                hostProbeAt = DateTime.UtcNow; calls = 0;
                HubKey(Key(ConsoleKey.N, 'n'));
                bool s7 = calls == 0;
                HubKey(esc);
                hostProbeAt = DateTime.UtcNow.AddSeconds(-61);
                cur = A6Host("4311f2b23923", "Alpha 6");
                HubKey(Key(ConsoleKey.N, 'n'));
                bool s8 = calls == 1 && hostState == "online" && pg.Items[5].Contains("у хоста 4311f2b2");

                // Enter on the row = the friend flow
                pg.Sel = 5; HubKey(enter);
                bool s9 = pg != null && pg.Kind == "hostUpdate";
                HubKey(esc);

                // the banner: the host's build is not the installed one (the «installed» line of the hub would hide it, so it is off here)
                ProgressFile oFp = fprog;
                fprog = null;
                Dictionary<string, object> bn = BuildSnapshot()["banner"] as Dictionary<string, object>;
                bool b1 = bn != null && (string)bn["key"] == "U" && ((string)bn["text"]).Contains("Хост обновил сборку");
                hostInfo = A6Host(hubBuildId, "Alpha 6");
                bool b2 = BuildSnapshot()["banner"] == null;
                hostInfo = cur; hostState = "offline";
                bool b3 = BuildSnapshot()["banner"] == null;
                fprog = oFp;

                // a solo player keeps the old row and has no [G] on this page
                simFriend = false;
                HubKey(Key(ConsoleKey.N, 'n'));
                bool s10 = pg != null && pg.Kind == "settings" && pg.Keys.Contains("[U] Проверить обновления") && !pg.Keys.Contains("[G]") && pg.Items[5].StartsWith("Установщик: Alpha 3 → вышла Alpha 4");
                HubKey(Key(ConsoleKey.G, 'g'));
                bool s11 = pg != null && pg.Kind == "settings" && job == null;
                HubKey(esc);
                string res = s1 && s2 && s3 && s4 && s5 && s6 && s7 && s8 && s9 && b1 && b2 && b3 && s10 && s11 ? "True" : "False " + Bits(new bool[] { s1, s2, s3, s4, s5, s6, s7, s8, s9, b1, b2, b3, s10, s11 });
                return res;
            }
            finally
            {
                syncJobs = oSync; simFriend = oFriend; simMyId = oMy; hostState = oState; hostInfo = oInfo; hostProbeAt = oAt; HostCheck.Hook = oHook; upCheck = oUp;
                simMediaRoot = oMedia; screen = oScreen; pg = null; msg = null; job = null;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
        }

        // «Обновиться от хоста» applies the build and stays; the launcher's own automatic load still starts the launcher
        string RunA6AutoStay()
        {
            bool oAuto = hAuto, oStay = hAutoStay;
            string oRoot = hRoot;
            Func<string, bool> oHook = autoLaunchHook;
            int oScreen = screen;
            try
            {
                List<string> launched = new List<string>();
                autoLaunchHook = delegate (string r) { launched.Add(r); return true; };
                hRoot = @"R:\game";
                hAuto = true; hAutoStay = true;
                AutoLoadDone(null);
                bool a1 = launched.Count == 0 && !hAutoStay;
                hAuto = true; hAutoStay = false;
                AutoLoadDone(null);
                bool a2 = launched.Count == 1 && launched[0] == @"R:\game";
                hAutoStay = true; hAuto = true;
                HubHome();
                bool a3 = !hAutoStay && !hAuto;
                ShowHostSame("3f04cc32654a", "");
                bool a4 = pg != null && pg.Kind == "info" && string.Join("\n", pg.WText.ToArray()).Contains("У тебя сборка хоста (id 3f04cc32)");
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool a5 = pg == null && launched.Count == 1;
                return a1 && a2 && a3 && a4 && a5 ? "True" : "False " + Bits(new bool[] { a1, a2, a3, a4, a5 });
            }
            finally { autoLaunchHook = oHook; hAuto = oAuto; hAutoStay = oStay; hRoot = oRoot; screen = oScreen; pg = null; msg = null; }
        }
    }
}
