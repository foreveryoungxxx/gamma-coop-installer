using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GammaCoop
{
    // one place inside an unpacked mod that can become a mod folder
    class AddModRoot
    {
        public string Path, Rel = "", Leaf = "";
        public bool Wrap;          // the folder IS gamedata (it has configs / scripts ... directly): copied as <mod>\gamedata
        public int Files;
        public long Size;
    }

    class AddModScan
    {
        public List<AddModRoot> Roots = new List<AddModRoot>();
        public string Fomod = "";  // ModuleConfig.xml of the mod's own installer; then nothing is installed by us
    }

    class AmState
    {
        public string Root, Profile, Input = "", InputName = "", Temp, Name = "", ModlistBackup = "";
        public bool IsDir, Replace;
        public AddModScan Scan;
        public AddModRoot Chosen;
    }

    class AmResult
    {
        public string Err, Dir;
        public AddModScan Scan;
    }

    // [M] Добавить мод: unpack an archive (or take a folder), find the gamedata inside, copy it to GAMMA\mods\<name> and put the mod first in the play profile's modlist.txt
    static class AddMod
    {
        static readonly string[] GdParts = { "configs", "scripts", "textures", "meshes", "sounds", "spawns", "anims", "shaders" };

        public static string TempBase() { return Path.Combine(Path.GetTempPath(), "GammaCoopAddMod"); }

        static bool Eq(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public static void DeleteTree(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
            catch (Exception) { }
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) { try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception) { } }
                Directory.Delete(dir, true);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ names
        public static string CleanName(string s)
        {
            StringBuilder sb = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in s ?? "") { if (char.IsControl(c) || Array.IndexOf(bad, c) >= 0) continue; sb.Append(c); }
            string r = sb.ToString().Trim().TrimEnd('.', ' ');
            if (r.Length > 80) r = r.Substring(0, 80).Trim().TrimEnd('.', ' ');
            return r;
        }

        // ------------------------------------------------------------ 7-Zip
        static string FindFile(string dir, string name, int depth)
        {
            string f = Path.Combine(dir, name);
            if (File.Exists(f)) return f;
            if (depth <= 0) return null;
            try
            {
                foreach (string d in Directory.GetDirectories(dir))
                {
                    string leaf = Path.GetFileName(d);
                    if (Eq(leaf, "mods") || Eq(leaf, "downloads") || Eq(leaf, "overwrite")) continue;   // the big folders: 7z.exe is never in them
                    string r = FindFile(d, name, depth - 1);
                    if (r != null) return r;
                }
            }
            catch (Exception) { }
            return null;
        }

        public static string SevenZip(string root)
        {
            List<string> c = new List<string>();
            if (!string.IsNullOrEmpty(root)) c.Add(Path.Combine(root, @"GAMMA\.Grok's Modpack Installer\resources\7zip\7z.exe"));
            foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                string p = Environment.GetFolderPath(f);
                if (!string.IsNullOrEmpty(p)) c.Add(Path.Combine(p, @"7-Zip\7z.exe"));
            }
            foreach (string s in c) if (File.Exists(s)) return s;
            if (!string.IsNullOrEmpty(root))
            {
                string g = Path.Combine(root, "GAMMA");
                if (Directory.Exists(g)) return FindFile(g, "7z.exe", 5);
            }
            return null;
        }

        // ------------------------------------------------------------ unpacking; null = fine, otherwise what is wrong
        public static string ExtractZip(string zip, string dest, Action<string> log)
        {
            try
            {
                Directory.CreateDirectory(dest);
                string full = Path.GetFullPath(dest).TrimEnd('\\') + "\\";
                using (ZipArchive za = ZipFile.OpenRead(zip))
                {
                    // the whole archive is refused before a single file is written
                    foreach (ZipArchiveEntry e in za.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        bool bad = n.StartsWith("/") || n.IndexOf(':') >= 0;
                        foreach (string seg in n.Split('/')) if (seg == "..") bad = true;
                        if (!bad)
                        {
                            string t;
                            try { t = Path.GetFullPath(Path.Combine(dest, n.Replace('/', '\\'))); }
                            catch (Exception) { t = null; }
                            if (t == null || !(t + "\\").StartsWith(full, StringComparison.OrdinalIgnoreCase)) bad = true;
                        }
                        if (bad)
                        {
                            log("Архив отклонён: опасный путь внутри: " + e.FullName);
                            return "В архиве есть файлы с опасными путями («" + e.FullName + "» выходит за пределы папки) — не распаковываю. Это не обычный мод.";
                        }
                    }
                    foreach (ZipArchiveEntry e in za.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        string t = Path.GetFullPath(Path.Combine(dest, n.Replace('/', '\\')));
                        if (n.EndsWith("/") || e.Name.Length == 0) { Directory.CreateDirectory(t); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(t));
                        e.ExtractToFile(t, true);
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                log("Распаковка zip: " + ex);
                return "Не получилось распаковать архив: " + ex.Message;
            }
        }

        public static string Extract7z(string sevenZip, string archive, string dest, Action<string> log)
        {
            try
            {
                Directory.CreateDirectory(dest);
                string output;
                int ec = Mover.Shell(sevenZip, "x -y -o\"" + dest + "\" \"" + archive + "\"", Path.GetTempPath(), 30 * 60 * 1000, out output);
                if (ec != 0 && ec != 1)
                {
                    log("7-Zip код " + ec + ": " + output);
                    return "7-Zip не смог распаковать архив (код " + ec + "). Возможно, архив повреждён или защищён паролем.";
                }
                if (ec == 1) log("7-Zip: предупреждения при распаковке: " + output);
                return null;
            }
            catch (Exception ex)
            {
                log("Распаковка 7z: " + ex);
                return "Не получилось распаковать архив: " + ex.Message;
            }
        }

        // ------------------------------------------------------------ looking inside
        static string FindFomod(string dir, int depth)
        {
            try
            {
                foreach (string d in Directory.GetDirectories(dir))
                {
                    string leaf = Path.GetFileName(d);
                    if (Eq(leaf, "__MACOSX")) continue;
                    if (Eq(leaf, "fomod"))
                        foreach (string f in Directory.GetFiles(d)) if (Eq(Path.GetFileName(f), "ModuleConfig.xml")) return f;
                    if (depth < 12) { string r = FindFomod(d, depth + 1); if (r != null) return r; }
                }
            }
            catch (Exception) { }
            return null;
        }

        static void FindRoots(string top, string dir, int depth, List<AddModRoot> list, bool byGamedata)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch (Exception) { return; }
            bool match = false;
            foreach (string s in subs)
            {
                string n = Path.GetFileName(s);
                if (Eq(n, "__MACOSX")) continue;
                if (byGamedata ? Eq(n, "gamedata") : Array.IndexOf(GdParts, n.ToLowerInvariant()) >= 0) match = true;
            }
            if (match)
            {
                AddModRoot r = new AddModRoot();
                r.Path = dir; r.Wrap = !byGamedata;
                r.Rel = dir.Length > top.Length ? dir.Substring(top.Length).TrimStart('\\') : "";
                r.Leaf = r.Rel.Length > 0 ? Path.GetFileName(dir) : "";
                list.Add(r);
            }
            if (!byGamedata && match) return;   // the gamedata itself: nothing to look for inside
            if (depth >= 12) return;
            foreach (string s in subs)
            {
                string n = Path.GetFileName(s);
                if (Eq(n, "__MACOSX") || (byGamedata && Eq(n, "gamedata"))) continue;
                FindRoots(top, s, depth + 1, list, byGamedata);
            }
        }

        static void CountDir(string dir, ref int files, ref long size)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir)) { files++; try { size += new FileInfo(f).Length; } catch (Exception) { } }
                foreach (string d in Directory.GetDirectories(dir)) if (!Eq(Path.GetFileName(d), "__MACOSX")) CountDir(d, ref files, ref size);
            }
            catch (Exception) { }
        }

        public static AddModScan Scan(string dir)
        {
            AddModScan s = new AddModScan();
            string top = dir.TrimEnd('\\');
            string fo = FindFomod(top, 0);
            if (fo != null) { s.Fomod = fo; return s; }
            FindRoots(top, top, 0, s.Roots, true);
            if (s.Roots.Count == 0) FindRoots(top, top, 0, s.Roots, false);
            foreach (AddModRoot r in s.Roots) { int f = 0; long z = 0; CountDir(r.Path, ref f, ref z); r.Files = f; r.Size = z; }
            return s;
        }

        // ------------------------------------------------------------ installing; null = done, otherwise what went wrong (everything is put back then)
        static string CopyTree(string src, string dst, Action<string> log)
        {
            string output;
            int ec = Mover.Shell("robocopy.exe", "\"" + src.TrimEnd('\\') + "\" \"" + dst.TrimEnd('\\') + "\" /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP /XD __MACOSX", Path.GetTempPath(), 30 * 60 * 1000, out output);
            if (ec >= 8 || ec < 0) { log("robocopy код " + ec + ": " + output); return "Не получилось скопировать файлы мода (код " + ec + ")"; }
            return null;
        }

        static string UniqueDir(string d)
        {
            string r = d;
            for (int i = 2; Directory.Exists(r); i++) r = d + "_" + i;
            return r;
        }

        // inserts +name right after the leading # comment lines; same encoding, same line breaks
        static void UpdateModlist(string ml, string name)
        {
            byte[] raw = File.ReadAllBytes(ml);
            bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            string text;
            try { text = new UTF8Encoding(false, true).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0)); }
            catch (Exception) { throw new Exception("modlist.txt не в UTF-8 — не трогаю его"); }
            string nl = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            List<string> lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.RemoveAll(delegate (string l) { return Eq(l, "+" + name) || Eq(l, "-" + name); });
            int at = 0;
            while (at < lines.Count && lines[at].StartsWith("#")) at++;
            lines.Insert(at, "+" + name);
            byte[] body = new UTF8Encoding(false).GetBytes(string.Join(nl, lines.ToArray()) + nl);
            string tmp = ml + ".tmp";
            using (FileStream fs = new FileStream(tmp, FileMode.Create))
            {
                if (bom) fs.Write(new byte[] { 0xEF, 0xBB, 0xBF }, 0, 3);
                fs.Write(body, 0, body.Length);
            }
            File.Replace(tmp, ml, null);
        }

        public static string Install(string root, string profile, string name, string archiveName, AddModRoot src, bool replace, string stamp, Action<string> log, out string mlBackup)
        {
            mlBackup = "";
            if (name.Length == 0 || name != CleanName(name)) return "Недопустимое имя мода";
            string gamma = Path.Combine(root, "GAMMA");
            string ml = Path.Combine(gamma, @"profiles\" + profile + @"\modlist.txt");
            if (!File.Exists(ml)) return "Не нашёл список модов профиля «" + profile + "» (modlist.txt)";
            string target = Path.Combine(gamma, @"mods\" + name);
            string old = null;
            try
            {
                if (Directory.Exists(target))
                {
                    if (!replace) return "Мод с таким именем уже стоит: " + target;
                    old = UniqueDir(Path.Combine(root, @"GAMMA Coop\backup\mods\" + name + "-" + stamp));
                    Directory.CreateDirectory(Path.GetDirectoryName(old));
                    Directory.Move(target, old);
                    log("Старый мод «" + name + "» убран в резерв: " + old);
                }
            }
            catch (Exception e) { log("Резерв старого мода: " + e); return "Не получилось убрать старую папку мода в резерв: " + e.Message; }
            try
            {
                Directory.CreateDirectory(target);
                string err = CopyTree(src.Path, src.Wrap ? Path.Combine(target, "gamedata") : target, log);
                if (err != null) throw new Exception(err);
                string meta = Path.Combine(target, "meta.ini");
                if (!File.Exists(meta))
                    File.WriteAllText(meta, "[General]\r\ngameName=stalkeranomaly\r\nmodid=0\r\nversion=\r\ninstallationFile=" + archiveName + "\r\n", new UTF8Encoding(false));
                string bk = Path.Combine(root, @"GAMMA Coop\backup\addmod-" + stamp + @"\" + profile + @"\modlist.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(bk));
                File.Copy(ml, bk, true);
                mlBackup = bk;
                UpdateModlist(ml, name);
                log("Мод «" + name + "» добавлен в профиль «" + profile + "»; копия modlist.txt: " + bk);
                return null;
            }
            catch (Exception e)
            {
                log("Установка мода не удалась: " + e);
                DeleteTree(target);
                if (old != null) { try { Directory.Move(old, target); } catch (Exception) { } }
                mlBackup = "";
                return "Не получилось поставить мод: " + e.Message + ". Всё возвращено как было.";
            }
        }
    }

    // the hub flow
    public partial class App
    {
        AmState am;
        string simAmDownloads;         // -Simulate: a fake Downloads folder with sample archives
        static bool amExitHook;

        // ------------------------------------------------------------ helpers
        static string AmStamp() { return DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture); }

        string AmDownloads()
        {
            if (!simulate) return Safety.Downloads();
            if (simAmDownloads == null)
            {
                string d = Path.Combine(Path.GetTempPath(), "gc_addmod_dl_" + Guid.NewGuid().ToString("N"));
                try { AmMakeSamples(d); }
                catch (Exception) { }
                simAmDownloads = d;
                AppDomain.CurrentDomain.ProcessExit += delegate (object s, EventArgs ev) { AddMod.DeleteTree(d); };
            }
            return simAmDownloads;
        }

        static void AmMakeZip(string zip, params string[] entries)   // "path=text"
        {
            Directory.CreateDirectory(Path.GetDirectoryName(zip));
            using (FileStream fs = new FileStream(zip, FileMode.Create))
            using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string e in entries)
                {
                    int i = e.IndexOf('=');
                    ZipArchiveEntry en = za.CreateEntry(e.Substring(0, i));
                    using (StreamWriter w = new StreamWriter(en.Open(), new UTF8Encoding(false))) w.Write(e.Substring(i + 1));
                }
            }
        }

        static void AmMakeSamples(string d)
        {
            DateTime now = DateTime.Now;
            AmMakeZip(Path.Combine(d, "Weapon Pack v2.1.zip"), "Weapon Pack/gamedata/scripts/wp_main.script=print('wp')", "Weapon Pack/gamedata/configs/wp.ltx=[wp]\r\nv=1\r\n", "Weapon Pack/readme.txt=hello");
            AmMakeZip(Path.Combine(d, "Better Trade.zip"), "gamedata/scripts/trade.script=print('t')");
            AmMakeZip(Path.Combine(d, "GAMMA_Coop_build_20261209-1000.zip"), "x.txt=x");
            File.WriteAllBytes(Path.Combine(d, "Outfits Retexture 1.4.7z"), new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4 });
            File.WriteAllBytes(Path.Combine(d, "HUD tweaks.rar"), new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0, 0 });
            File.SetLastWriteTime(Path.Combine(d, "Weapon Pack v2.1.zip"), now.AddMinutes(-6));
            File.SetLastWriteTime(Path.Combine(d, "Better Trade.zip"), now.AddHours(-3));
            File.SetLastWriteTime(Path.Combine(d, "Outfits Retexture 1.4.7z"), now.AddDays(-1));
            File.SetLastWriteTime(Path.Combine(d, "HUD tweaks.rar"), now.AddDays(-4));
        }

        static List<FileInfo> AmArchives(string dir)
        {
            List<FileInfo> l = new List<FileInfo>();
            try
            {
                if (Directory.Exists(dir))
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".zip" && ext != ".7z" && ext != ".rar") continue;
                        if (Path.GetFileName(f).StartsWith("GAMMA_Coop_", StringComparison.OrdinalIgnoreCase)) continue;
                        l.Add(new FileInfo(f));
                    }
            }
            catch (Exception) { }
            l.Sort(delegate (FileInfo a, FileInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
            if (l.Count > 6) l.RemoveRange(6, l.Count - 6);
            return l;
        }

        string AmTarget() { return Path.Combine(am.Root, @"GAMMA\mods\" + am.Name); }

        string AmBackupHint() { return Path.Combine(am.Root, @"GAMMA Coop\backup\mods\" + am.Name + "-" + AmStamp()); }

        void AmCleanup()
        {
            if (am == null || am.Temp == null) return;
            string t = am.Temp;
            am.Temp = null;
            AddMod.DeleteTree(t);
        }

        static void AmCleanStale()
        {
            try
            {
                string b = AddMod.TempBase();
                if (!Directory.Exists(b)) return;
                foreach (string d in Directory.GetDirectories(b))
                    if (Directory.GetCreationTime(d) < DateTime.Now.AddDays(-1)) AddMod.DeleteTree(d);
            }
            catch (Exception) { }
        }

        void AmCancel() { AmCleanup(); HubHome(); }

        void AmBack() { AmCleanup(); ShowAmPick(); }

        void AmProfileLine(Page p)
        {
            L(p, "Мод встанет в профиль «" + am.Profile + "»   ([P] сменить профиль)", CMuted);
            L(p, "", CText);
        }

        void AmHotP(Page p)
        {
            p.Hot[ConsoleKey.P] = delegate () { AmCleanup(); StartPlayProfile(); };
        }

        // ------------------------------------------------------------ start
        void StartAddMod()
        {
            string r = MediaRoot();
            if (r != null) { AmBegin(r); return; }
            PickRoot(null, delegate (string pr) { hRoot = pr; AmBegin(pr); });
        }

        void AmBegin(string r)
        {
            AmCleanup();
            AmCleanStale();
            if (!amExitHook) { amExitHook = true; AppDomain.CurrentDomain.ProcessExit += delegate (object s, EventArgs ev) { AmCleanup(); }; }
            // the simulation only ever works in a fake folder under %TEMP%
            if (simulate && r.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(Path.Combine(r, @"GAMMA\profiles"))) MakeTree(r);
                    if (!File.Exists(SyncCheck.LastSavedFile(r))) WF(r, @"GAMMA Coop\last_saved_build.txt", @"C:\Users\Player\Desktop\GAMMA_Coop_build_sim.zip");
                }
                catch (Exception) { }
            }
            string gamma = Path.Combine(r, "GAMMA");
            List<string> profs = Coop.Profiles(gamma);
            if (profs.Count == 0) { InfoPage("ДОБАВИТЬ МОД", CWarn, "Не нашёл профилей Mod Organizer (GAMMA\\profiles) — сначала установи игру ([1])."); return; }
            am = new AmState();
            am.Root = r;
            am.Profile = PlayProfileOf(r, profs, Coop.ActiveProfile(gamma));
            ShowAmPick();
        }

        // ------------------------------------------------------------ 1. which archive
        void ShowAmPick()
        {
            string dl = AmDownloads();
            List<FileInfo> arc = AmArchives(dl);
            Page p = NewPage("ДОБАВИТЬ МОД");
            p.Kind = "addModPick";
            AmProfileLine(p);
            List<object> wa = new List<object>();
            if (arc.Count == 0) LW(p, "В «Загрузках» нет архивов модов (.zip .7z .rar) — выбери файл или папку с модом сам.", CText);
            else
            {
                LW(p, "Новые архивы из «Загрузок» — выбери нужный:", CText);
                p.Items = new List<string>();
                foreach (FileInfo f in arc)
                {
                    string when = f.LastWriteTime.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                    p.Items.Add(f.Name + " · " + FmtSize(f.Length) + " · " + when);
                    wa.Add(Dict("name", f.Name, "size", FmtSize(f.Length), "when", when, "ext", f.Extension.TrimStart('.').ToLowerInvariant()));
                }
                p.OnEnter = delegate (int i) { if (i >= 0 && i < arc.Count) AmUse(arc[i].FullName); };
            }
            p.Data = Dict("profile", am.Profile, "dir", dl, "archives", wa);
            p.Keys = arc.Count > 0 ? "[↑↓] Выбор   [Enter] Этот архив   [O] Выбрать файл…   [D] Найти на ModDB   [Esc] Назад" : "[O] Выбрать файл…   [D] Найти на ModDB   [Esc] Назад";
            p.Hot[ConsoleKey.O] = AmAskPath;
            p.Hot[ConsoleKey.D] = OpenModdb;
            AmHotP(p);
            pg = p;
        }

        void AmAskPath()
        {
            OpenEdit("АРХИВ ИЛИ ПАПКА С МОДОМ", "Файл .zip / .7z / .rar или папка с модом. Путь можно вставить через Ctrl+V.", "", delegate (string t)
            {
                t = (t ?? "").Trim().Trim('"');
                if (t.Length == 0) { SetMsg("Впиши путь к файлу или папке", CWarn, 4); return false; }
                if (Directory.Exists(t)) { AmUse(t); return true; }
                if (File.Exists(t))
                {
                    string ext = Path.GetExtension(t).ToLowerInvariant();
                    if (ext != ".zip" && ext != ".7z" && ext != ".rar") { SetMsg("Это не архив мода (нужен .zip, .7z или .rar)", CWarn, 5); return false; }
                    AmUse(t);
                    return true;
                }
                SetMsg("Не нашёл такой файл или папку", CWarn, 5);
                return false;
            }, "Путь: ", "archive");
        }

        // ------------------------------------------------------------ 2. unpack + look inside
        void AmUse(string path)
        {
            AmState st = am;
            AmCleanup();
            st.Input = path;
            st.IsDir = Directory.Exists(path);
            st.InputName = Path.GetFileName(path.TrimEnd('\\'));
            if (st.InputName.Length == 0) st.InputName = path;
            string ext = st.IsDir ? "" : Path.GetExtension(path).ToLowerInvariant();
            string tmpDir = Path.Combine(AddMod.TempBase(), AmStamp() + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            RunJob("Распаковываю архив", delegate (Job j)
            {
                AmResult res = new AmResult();
                if (st.IsDir) { j.Label = "смотрю папку"; res.Dir = path; }
                else
                {
                    string x = Path.Combine(tmpDir, "x");
                    st.Temp = tmpDir;
                    j.Label = st.InputName;
                    if (ext == ".zip") res.Err = AddMod.ExtractZip(path, x, Log);
                    else
                    {
                        string z = AddMod.SevenZip(st.Root);
                        if (z == null) res.Err = "Для .7z/.rar нужен 7-Zip — его не нашёл. Распакуй архив сам и выбери папку, или поставь мод через Mod Organizer.";
                        else res.Err = AddMod.Extract7z(z, path, x, Log);
                    }
                    res.Dir = x;
                }
                if (res.Err == null) res.Scan = AddMod.Scan(res.Dir);
                return res;
            }, delegate (Job j)
            {
                AmResult res = j.Res as AmResult;
                if (j.Err != null || res == null) { AmCleanup(); ErrorPage("ДОБАВИТЬ МОД", "Не получилось распаковать: " + (j.Err ?? "неизвестная ошибка")); return; }
                if (res.Err != null) { AmCleanup(); ErrorPage("ДОБАВИТЬ МОД", res.Err); return; }
                st.Scan = res.Scan;
                if (res.Scan.Fomod.Length > 0) { ShowAmFomod(); return; }
                if (res.Scan.Roots.Count == 0) { AmCleanup(); ErrorPage("ДОБАВИТЬ МОД", (st.IsDir ? "В папке" : "В архиве") + " нет папки gamedata — такой мод лучше ставить через Mod Organizer"); return; }
                if (res.Scan.Roots.Count == 1) AmName(res.Scan.Roots[0]);
                else ShowAmChoose();
            });
        }

        void ShowAmFomod()
        {
            Page p = NewPage("У МОДА СВОЙ УСТАНОВЩИК");
            p.Kind = "addModFomod";
            AmProfileLine(p);
            LW(p, "У мода свой установщик с выбором опций (FOMOD). Его ставит Mod Organizer: открой его → «Установить мод» (значок диска) → выбери этот архив.", CWarn);
            L(p, "", CText);
            L(p, (am.IsDir ? "Папка: " : "Архив: ") + am.Input, CMuted);
            p.Data = Dict("profile", am.Profile, "input", am.Input, "name", am.InputName, "isDir", am.IsDir);
            p.Keys = "[Enter] Открыть Mod Organizer   [F] Показать архив   [Esc] Назад";
            p.OnEnter = delegate (int i)
            {
                List<string> runNow = Mover.Running(am.Root);
                if (runNow.Count > 0) { SetMsg("Уже запущено: " + string.Join(", ", runNow.ToArray()), CWarn, 6); return; }
                string exe = Path.Combine(am.Root, @"GAMMA\ModOrganizer.exe");
                if (!simulate && !File.Exists(exe)) { SetMsg("Нет GAMMA\\ModOrganizer.exe — сначала установи игру ([1])", CWarn, 6); return; }
                OpenForUser(exe);
                SetMsg("Открываю Mod Organizer", COk, 4);
            };
            p.Hot[ConsoleKey.F] = delegate () { ShowInFolder(am.Input); };
            p.OnEsc = AmBack;
            AmHotP(p);
            pg = p;
        }

        void ShowAmChoose()
        {
            List<AddModRoot> roots = am.Scan.Roots;
            Page p = NewPage("ДОБАВИТЬ МОД — КАКОЙ ВАРИАНТ");
            p.Kind = "addModChoose";
            AmProfileLine(p);
            LW(p, "В архиве несколько вариантов — выбери нужный (часто «Main» / «Base» сначала, патчи потом отдельно)", CText);
            p.Items = new List<string>();
            List<object> wr = new List<object>();
            foreach (AddModRoot r in roots)
            {
                string rel = r.Rel.Length > 0 ? r.Rel : "(корень архива)";
                p.Items.Add(rel + " · файлов " + r.Files + " · " + FmtSize(r.Size));
                wr.Add(Dict("rel", rel, "files", r.Files, "size", FmtSize(r.Size), "wrap", r.Wrap));
            }
            p.Data = Dict("profile", am.Profile, "roots", wr);
            p.Keys = "[↑↓] Выбор   [Enter] Этот вариант   [Esc] Назад";
            p.OnEnter = delegate (int i) { if (i >= 0 && i < roots.Count) AmName(roots[i]); };
            p.OnEsc = AmBack;
            AmHotP(p);
            pg = p;
        }

        // ------------------------------------------------------------ 3. the name
        void AmName(AddModRoot rt)
        {
            am.Chosen = rt;
            string def = am.IsDir ? am.InputName : Path.GetFileNameWithoutExtension(am.InputName);
            if (am.Scan.Roots.Count > 1 && rt.Leaf.Length > 0) def += " - " + rt.Leaf;
            def = AddMod.CleanName(def);
            am.Name = def.Length > 0 ? def : "Новый мод";
            am.Replace = false;
            ShowAmConfirm();   // under the dialog: Esc there leaves the suggested name
            AmAskName();
        }

        void AmAskName()
        {
            OpenEdit("ИМЯ МОДА", "Так мод будет называться в Mod Organizer. Без \\ / : * ? \" < > |, до 80 символов.", am.Name, delegate (string t)
            {
                string n = AddMod.CleanName(t);
                if (n.Length == 0) { SetMsg("Имя пустое или из запрещённых символов", CWarn, 5); return false; }
                am.Name = n;
                am.Replace = false;
                if (Directory.Exists(AmTarget())) ShowAmExists(); else ShowAmConfirm();
                return true;
            }, "Имя: ");
        }

        void ShowAmExists()
        {
            Page p = NewPage("МОД С ТАКИМ ИМЕНЕМ УЖЕ ЕСТЬ");
            p.Kind = "addModExists";
            string target = AmTarget(), bk = AmBackupHint();
            AmProfileLine(p);
            LW(p, "Мод «" + am.Name + "» уже стоит: " + target, CWarn);
            LW(p, "Если заменить, старая папка уйдёт в резерв: " + Path.GetDirectoryName(bk) + "\\", CText);
            p.Data = Dict("profile", am.Profile, "name", am.Name, "target", target, "backup", Path.GetDirectoryName(bk));
            p.Keys = "[R] Заменить   [N] Другое имя   [Esc] Отмена";
            p.Hot[ConsoleKey.R] = delegate () { am.Replace = true; ShowAmConfirm(); };
            p.Hot[ConsoleKey.N] = AmAskName;
            p.OnEsc = AmCancel;
            AmHotP(p);
            pg = p;
        }

        // ------------------------------------------------------------ 5. confirm
        void ShowAmConfirm()
        {
            Page p = NewPage("ДОБАВИТЬ МОД — ПРОВЕРЬ");
            p.Kind = "addModConfirm";
            AddModRoot rt = am.Chosen;
            string target = AmTarget();
            AmProfileLine(p);
            L(p, "Мод: " + am.Name, CText);
            L(p, "Папка: " + target, CMuted);
            L(p, "Файлов: " + rt.Files + " · " + FmtSize(rt.Size) + (rt.Wrap ? " · положу в gamedata" : ""), CMuted);
            if (am.Replace) LW(p, "Старая папка мода уйдёт в резерв: " + Path.GetDirectoryName(AmBackupHint()) + "\\", CWarn);
            L(p, "", CText);
            LW(p, "Мод встанет первым в списке — с самым высоким приоритетом", Tone[7]);
            p.Data = Dict("profile", am.Profile, "name", am.Name, "target", target, "files", rt.Files, "size", FmtSize(rt.Size), "wrap", rt.Wrap, "replace", am.Replace,
                "backup", am.Replace ? Path.GetDirectoryName(AmBackupHint()) : "", "archive", am.InputName, "isDir", am.IsDir);
            p.Keys = "[Enter] Установить   [N] Другое имя   [Esc] Отмена";
            p.OnEnter = delegate (int i) { AmGo(); };
            p.Hot[ConsoleKey.N] = AmAskName;
            p.OnEsc = AmCancel;
            AmHotP(p);
            pg = p;
        }

        // ------------------------------------------------------------ 6. install
        void AmGo()
        {
            if (Directory.Exists(AmTarget()) && !am.Replace) { ShowAmExists(); return; }
            List<string> run = Mover.Running(am.Root);
            if (run.Count == 0) { AmInstall(); return; }
            Log("Добавление мода ждёт закрытия: " + string.Join(", ", run.ToArray()));
            Page p = NewPage("ЗАКРОЙ ИГРУ");
            p.Kind = "closeGame";
            L(p, "Сейчас запущены Mod Organizer или игра из этой папки: " + string.Join(", ", run.ToArray()), CWarn);
            L(p, "", CText);
            LW(p, "Закрой их: Mod Organizer при выходе перезаписывает список модов и сотрёт новый мод. Я проверяю каждые 2 секунды и продолжу сам.", CText);
            p.Keys = "[Esc] Отмена";
            p.Poll = delegate () { if (Mover.Running(am.Root).Count == 0) { Log("Игра закрыта, добавляю мод"); AmInstall(); } };
            p.OnEsc = ShowAmConfirm;
            pg = p;
        }

        void AmInstall()
        {
            AmState st = am;
            string stamp = AmStamp();
            RunJob("Ставлю мод", delegate (Job j)
            {
                j.Label = "копирую файлы: " + st.Chosen.Files;
                string bk;
                string err = AddMod.Install(st.Root, st.Profile, st.Name, st.InputName, st.Chosen, st.Replace, stamp, Log, out bk);
                if (err != null) throw new Exception(err);
                st.ModlistBackup = bk;
                return null;
            }, delegate (Job j)
            {
                AmCleanup();
                if (j.Err != null) { ErrorPage("ДОБАВИТЬ МОД", j.Err); return; }
                ShowAmDone();
            });
        }

        // ------------------------------------------------------------ 7. done
        void ShowAmDone()
        {
            bool host = File.Exists(SyncCheck.LastSavedFile(am.Root));
            Page p = NewPage("МОД ДОБАВЛЕН");
            p.Kind = "addModDone";
            AddModRoot rt = am.Chosen;
            L(p, "✓ Мод «" + am.Name + "» добавлен в профиль «" + am.Profile + "»", COk);
            L(p, AmTarget(), CMuted);
            L(p, "", CText);
            if (host) LW(p, "Пересохрани сборку — друзья получат мод по сети при запуске", Tone[7]);
            else LW(p, "Если у хоста этого мода нет — у вас будет конфликт при игре вместе. Лучше пусть хост добавит мод у себя и пересохранит сборку.", CWarn);
            p.Data = Dict("profile", am.Profile, "name", am.Name, "target", AmTarget(), "files", rt.Files, "size", FmtSize(rt.Size), "host", host, "modlistBackup", am.ModlistBackup);
            p.Keys = host ? "[Enter] Готово   [3] Сохранить сборку   [A] Добавить ещё" : "[Enter] Готово   [A] Добавить ещё";
            p.OnEnter = delegate (int i) { HubHome(); };
            p.Hot[ConsoleKey.A] = StartAddMod;
            if (host)
            {
                p.Hot[ConsoleKey.D3] = StartSave;
                p.Hot[ConsoleKey.NumPad3] = StartSave;
            }
            AmHotP(p);
            pg = p;
        }

        // ------------------------------------------------------------ selftest
        string RunAddModTests()
        {
            string zip = "FAIL", parts = "FAIL", fomod = "FAIL", multi = "FAIL", repl = "FAIL", slip = "FAIL", z7 = "FAIL";
            string tmp = Path.Combine(Path.GetTempPath(), "gc_addmod_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmp);
                try { zip = TestAddModZip(tmp); } catch (Exception e) { zip = TFail("исключение " + e); }
                try { parts = TestAddModParts(tmp); } catch (Exception e) { parts = TFail("исключение " + e); }
                try { fomod = TestAddModFomod(tmp); } catch (Exception e) { fomod = TFail("исключение " + e); }
                try { multi = TestAddModMulti(tmp); } catch (Exception e) { multi = TFail("исключение " + e); }
                try { repl = TestAddModReplace(tmp); } catch (Exception e) { repl = TFail("исключение " + e); }
                try { slip = TestAddModZipSlip(tmp); } catch (Exception e) { slip = TFail("исключение " + e); }
                try { z7 = TestAddMod7z(tmp); } catch (Exception e) { z7 = TFail("исключение " + e); }
            }
            finally { AddMod.DeleteTree(tmp); }
            return "\"addModZip\":\"" + Esc(zip) + "\",\"addModParts\":\"" + Esc(parts) + "\",\"addModFomod\":\"" + Esc(fomod) + "\",\"addModMulti\":\"" + Esc(multi) + "\",\"addModReplace\":\"" + Esc(repl)
                + "\",\"addModZipSlip\":\"" + Esc(slip) + "\",\"addMod7z\":\"" + Esc(z7) + "\"";
        }

        // unpack + scan + install of one root, like the hub does; null = ok
        static string AmRunOne(string game, string work, string archive, int rootIdx, string name, bool replace, out AddModScan scan, out string mlBackup)
        {
            mlBackup = "";
            scan = null;
            string x = Path.Combine(work, Guid.NewGuid().ToString("N").Substring(0, 8), "x");
            string err = Path.GetExtension(archive).ToLowerInvariant() == ".zip" ? AddMod.ExtractZip(archive, x, delegate (string s) { }) : AddMod.Extract7z(AddMod.SevenZip(game), archive, x, delegate (string s) { });
            if (err != null) return err;
            scan = AddMod.Scan(x);
            if (scan.Fomod.Length > 0 || rootIdx >= scan.Roots.Count) return "нечего ставить";
            return AddMod.Install(game, "G.A.M.M.A", name, Path.GetFileName(archive), scan.Roots[rootIdx], replace, "20261209-120000", delegate (string s) { }, out mlBackup);
        }

        static string AmGame(string tmp, string tag)
        {
            string g = Path.Combine(tmp, "game_" + tag);
            MakeTree(g);
            return g;
        }

        string TestAddModZip(string tmp)
        {
            string g = AmGame(tmp, "zip"), z = Path.Combine(tmp, "ModName.zip");
            AmMakeZip(z, "ModName/gamedata/scripts/a.script=print('a')", "ModName/readme.txt=hi");
            AddModScan sc; string bk;
            string err = AmRunOne(g, tmp, z, 0, "ModName", false, out sc, out bk);
            if (err != null) return TFail(err);
            if (sc.Roots.Count != 1 || sc.Roots[0].Wrap || sc.Roots[0].Files != 2) return TFail("корней " + sc.Roots.Count);
            string mod = Path.Combine(g, @"GAMMA\mods\ModName");
            if (!File.Exists(Path.Combine(mod, @"gamedata\scripts\a.script"))) return TFail("файл мода не скопирован");
            string meta = File.ReadAllText(Path.Combine(mod, "meta.ini"));
            if (!meta.Contains("gameName=stalkeranomaly") || !meta.Contains("installationFile=ModName.zip") || !meta.StartsWith("[General]")) return TFail("meta.ini: " + meta);
            byte[] raw = File.ReadAllBytes(Path.Combine(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt"));
            if (raw.Length > 2 && raw[0] == 0xEF) return TFail("modlist с BOM");
            string ml = Encoding.UTF8.GetString(raw);
            if (ml != "# list\r\n+ModName\r\n+ModA\r\n+ModB\r\n+ModC\r\n+ModD\r\n-Off\r\n+Sec_separator\r\n") return TFail("modlist: " + ml.Replace("\r\n", "|"));
            if (bk.Length == 0 || !bk.Contains(@"GAMMA Coop\backup\addmod-20261209-120000\G.A.M.M.A\modlist.txt") || !File.Exists(bk)) return TFail("нет копии modlist: " + bk);
            if (File.ReadAllText(bk) != "# list\r\n+ModA\r\n+ModB\r\n+ModC\r\n+ModD\r\n-Off\r\n+Sec_separator\r\n") return TFail("копия modlist изменена");
            if (File.Exists(Path.Combine(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt.tmp"))) return TFail("остался .tmp");
            // a mod that brings its own meta.ini keeps it
            string z2 = Path.Combine(tmp, "WithMeta.zip");
            AmMakeZip(z2, "gamedata/a.ltx=x", "meta.ini=[General]\r\nmodid=77\r\n");
            err = AmRunOne(g, tmp, z2, 0, "WithMeta", false, out sc, out bk);
            if (err != null) return TFail(err);
            if (!File.ReadAllText(Path.Combine(g, @"GAMMA\mods\WithMeta\meta.ini")).Contains("modid=77")) return TFail("свой meta.ini затёрт");
            // the name rules
            if (AddMod.CleanName("a/b:c*d?\"e<f>g|h  ") != "abcdefgh" || AddMod.CleanName(new string('x', 120)).Length != 80 || AddMod.CleanName("  ..  ").Length != 0) return TFail("правила имени");
            return "OK";
        }

        string TestAddModParts(string tmp)
        {
            string g = AmGame(tmp, "parts"), z = Path.Combine(tmp, "parts.zip");
            AmMakeZip(z, "configs/a.ltx=[a]", "scripts/s.script=print(1)", "docs/readme.txt=x");
            AddModScan sc; string bk;
            string err = AmRunOne(g, tmp, z, 0, "PartsMod", false, out sc, out bk);
            if (err != null) return TFail(err);
            if (sc.Roots.Count != 1 || !sc.Roots[0].Wrap) return TFail("не распознал куски gamedata: " + sc.Roots.Count);
            string mod = Path.Combine(g, @"GAMMA\mods\PartsMod");
            if (!File.Exists(Path.Combine(mod, @"gamedata\configs\a.ltx")) || !File.Exists(Path.Combine(mod, @"gamedata\scripts\s.script"))) return TFail("куски не легли в gamedata");
            if (Directory.Exists(Path.Combine(mod, "configs"))) return TFail("configs лежит мимо gamedata");
            // nothing usable inside
            string z2 = Path.Combine(tmp, "none.zip");
            AmMakeZip(z2, "docs/readme.txt=x", "pic.png=x");
            string x = Path.Combine(tmp, "nonex");
            if (AddMod.ExtractZip(z2, x, delegate (string s) { }) != null) return TFail("не распаковал");
            if (AddMod.Scan(x).Roots.Count != 0) return TFail("нашёл корень там, где его нет");
            return "OK";
        }

        string TestAddModFomod(string tmp)
        {
            string g = AmGame(tmp, "fomod"), z = Path.Combine(tmp, "fomod.zip");
            AmMakeZip(z, "Cool/FOMOD/moduleconfig.xml=<config/>", "Cool/Main/gamedata/a.ltx=x");
            string before = File.ReadAllText(Path.Combine(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt"));
            AddModScan sc; string bk;
            string err = AmRunOne(g, tmp, z, 0, "Cool", false, out sc, out bk);
            if (sc == null || sc.Fomod.Length == 0) return TFail("FOMOD не найден");
            if (err == null) return TFail("FOMOD-мод был установлен");
            if (Directory.Exists(Path.Combine(g, @"GAMMA\mods\Cool")) || File.ReadAllText(Path.Combine(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt")) != before) return TFail("что-то записано");
            if (Directory.Exists(Path.Combine(g, @"GAMMA Coop\backup"))) return TFail("создан резерв");
            return "OK";
        }

        string TestAddModMulti(string tmp)
        {
            string g = AmGame(tmp, "multi"), z = Path.Combine(tmp, "Multi.zip");
            AmMakeZip(z, "Main/gamedata/a.ltx=a", "Patch/gamedata/b.ltx=b", "__MACOSX/Main/gamedata/._a.ltx=junk");
            AddModScan sc; string bk;
            string err = AmRunOne(g, tmp, z, 1, "Multi - Patch", false, out sc, out bk);
            if (err != null) return TFail(err);
            if (sc.Roots.Count != 2) return TFail("корней " + sc.Roots.Count);
            List<string> rel = new List<string>();
            foreach (AddModRoot r in sc.Roots) rel.Add(r.Rel);
            rel.Sort();
            if (rel[0] != "Main" || rel[1] != "Patch") return TFail("пути вариантов: " + string.Join("|", rel.ToArray()));
            string mod = Path.Combine(g, @"GAMMA\mods\Multi - Patch");
            AddModRoot picked = sc.Roots[1];
            string want = picked.Rel == "Patch" ? "b.ltx" : "a.ltx", not = picked.Rel == "Patch" ? "a.ltx" : "b.ltx";
            if (!File.Exists(Path.Combine(mod, @"gamedata\" + want)) || File.Exists(Path.Combine(mod, @"gamedata\" + not))) return TFail("скопировался не тот вариант");
            if (Directory.Exists(Path.Combine(mod, "__MACOSX"))) return TFail("__MACOSX попал в мод");
            return "OK";
        }

        string TestAddModReplace(string tmp)
        {
            string g = AmGame(tmp, "repl"), z = Path.Combine(tmp, "ModA.zip");
            AmMakeZip(z, "gamedata/scripts/new.script=print('new')");
            AddModScan sc; string bk;
            string err = AmRunOne(g, tmp, z, 0, "ModA", false, out sc, out bk);
            if (err == null) return TFail("существующий мод перезаписан без замены");
            if (!File.Exists(Path.Combine(g, @"GAMMA\mods\ModA\gamedata\scripts\s.script")) || File.Exists(Path.Combine(g, @"GAMMA\mods\ModA\gamedata\scripts\new.script"))) return TFail("отказ задел старый мод");
            err = AmRunOne(g, tmp, z, 0, "ModA", true, out sc, out bk);
            if (err != null) return TFail(err);
            string old = Path.Combine(g, @"GAMMA Coop\backup\mods\ModA-20261209-120000");
            if (!File.Exists(Path.Combine(old, @"gamedata\scripts\s.script"))) return TFail("старый мод не в резерве");
            if (!File.Exists(Path.Combine(g, @"GAMMA\mods\ModA\gamedata\scripts\new.script")) || File.Exists(Path.Combine(g, @"GAMMA\mods\ModA\gamedata\scripts\s.script"))) return TFail("новый мод не на месте");
            string ml = File.ReadAllText(Path.Combine(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt"));
            if (ml != "# list\r\n+ModA\r\n+ModB\r\n+ModC\r\n+ModD\r\n-Off\r\n+Sec_separator\r\n") return TFail("modlist: " + ml.Replace("\r\n", "|"));
            // a disabled copy of the same name comes back enabled, once, at the top
            WF(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt", "# list\n+ModB\n-Newbie\n+ModC\n");
            AmMakeZip(Path.Combine(tmp, "Newbie.zip"), "gamedata/n.ltx=n");
            err = AmRunOne(g, tmp, Path.Combine(tmp, "Newbie.zip"), 0, "Newbie", false, out sc, out bk);
            if (err != null) return TFail(err);
            if (File.ReadAllText(Path.Combine(g, @"GAMMA\profiles\G.A.M.M.A\modlist.txt")) != "# list\n+Newbie\n+ModB\n+ModC\n") return TFail("LF-файл или отключённая копия");
            return "OK";
        }

        string TestAddModZipSlip(string tmp)
        {
            string work = Path.Combine(tmp, "slip");
            Directory.CreateDirectory(work);
            foreach (string evil in new string[] { "../evil.txt", "..\\evil.txt", "ok/../../evil.txt", "/abs/evil.txt", "C:/evil.txt" })
            {
                string z = Path.Combine(work, "slip.zip");
                AmMakeZip(z, "ok/gamedata/a.ltx=a", evil + "=evil");
                string x = Path.Combine(work, "x");
                string err = AddMod.ExtractZip(z, x, delegate (string s) { });
                if (err == null) return TFail("«" + evil + "» принят");
                if (File.Exists(Path.Combine(work, "evil.txt")) || File.Exists(Path.Combine(x, "evil.txt")) || File.Exists(@"C:\evil.txt")) return TFail("«" + evil + "» записан");
                if (Directory.Exists(x) && Directory.GetFiles(x, "*", SearchOption.AllDirectories).Length > 0) return TFail("после отказа что-то распаковано");
            }
            return "OK";
        }

        string TestAddMod7z(string tmp)
        {
            string g = AmGame(tmp, "7z");
            string sz = AddMod.SevenZip(g);
            if (sz == null) return "SKIP";
            string src = Path.Combine(tmp, "src7");
            WF(src, @"Seven/gamedata/scripts/seven.script", "print(7)");
            string arc = Path.Combine(tmp, "Seven.7z"), outp;
            int ec = Mover.Shell(sz, "a -y \"" + arc + "\" \"" + Path.Combine(src, "Seven") + "\"", tmp, 120000, out outp);
            if (ec != 0 || !File.Exists(arc)) return "SKIP";   // this 7z cannot pack (7za / 7zr): not a failure of ours
            AddModScan sc; string bk;
            string err = AmRunOne(g, tmp, arc, 0, "Seven", false, out sc, out bk);
            if (err != null) return TFail(err);
            if (!File.Exists(Path.Combine(g, @"GAMMA\mods\Seven\gamedata\scripts\seven.script"))) return TFail("файл из 7z не скопирован");
            return "OK";
        }

        // the hub keys: [M] -> pick -> confirm -> done (host role), then the friend variant of the done page
        string RunAddModSim()
        {
            string ok = "no";
            string old = simMediaRoot, oldDl = simAmDownloads;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_addmodhub_" + Guid.NewGuid().ToString("N"));
            string game = Path.Combine(tmp, "game"), dl = Path.Combine(tmp, "dl");
            try
            {
                MakeTree(game);
                AmMakeZip(Path.Combine(dl, "Cool Weapon Pack.zip"), "Cool Weapon Pack/gamedata/scripts/cool.script=print('x')");
                AmMakeZip(Path.Combine(dl, "GAMMA_Coop_build_x.zip"), "x.txt=x");
                File.WriteAllText(Path.Combine(dl, "notes.txt"), "not an archive");
                simMediaRoot = game; simAmDownloads = dl;
                simOpened.Clear();
                screen = 3; pg = null; msg = null;
                HubKey(Key(ConsoleKey.M, 'm')); ViewCheck("hub: [addmod] pick");
                bool a = pg != null && pg.Kind == "addModPick" && pg.Items != null && pg.Items.Count == 1 && pg.Items[0].StartsWith("Cool Weapon Pack.zip") && pg.Keys.Contains("[D] Найти на ModDB");
                HubKey(Key(ConsoleKey.D, 'd'));
                bool b = simOpened.Count == 1 && simOpened[0] == ModdbUrl;
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool c = hEdit && hEditTitle == "ИМЯ МОДА" && ed.Text == "Cool Weapon Pack" && pg != null && pg.Kind == "addModConfirm";
                HubKey(Key(ConsoleKey.Enter, '\r'));
                ViewCheck("hub: [addmod] confirm");
                bool d = !hEdit && pg != null && pg.Kind == "addModConfirm" && pg.Data != null && (string)pg.Data["name"] == "Cool Weapon Pack" && ((string)pg.Data["target"]).EndsWith(@"GAMMA\mods\Cool Weapon Pack");
                HubKey(Key(ConsoleKey.Enter, '\r'));
                ViewCheck("hub: [addmod] done");
                string ml = File.ReadAllText(Path.Combine(game, @"GAMMA\profiles\G.A.M.M.A\modlist.txt"));
                bool e = pg != null && pg.Kind == "addModDone" && (bool)pg.Data["host"] && pg.Keys.Contains("[3] Сохранить сборку")
                    && ml.StartsWith("# list\r\n+Cool Weapon Pack\r\n+ModA\r\n") && File.Exists(Path.Combine(game, @"GAMMA\mods\Cool Weapon Pack\gamedata\scripts\cool.script"))
                    && File.Exists(Path.Combine(game, @"GAMMA\mods\Cool Weapon Pack\meta.ini")) && am.Temp == null;
                File.Delete(SyncCheck.LastSavedFile(game));
                ShowAmDone();
                bool f = pg != null && !(bool)pg.Data["host"] && !pg.Keys.Contains("[3]") && pg.WText.Exists(delegate (string s) { return s.StartsWith("Если у хоста"); });
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool g = pg == null;
                // [M] again: the same archive, the name is taken now -> the replace page
                HubKey(Key(ConsoleKey.M, 'm')); HubKey(Key(ConsoleKey.Enter, '\r')); HubKey(Key(ConsoleKey.Enter, '\r'));
                bool h = pg != null && pg.Kind == "addModExists" && pg.Keys.Contains("[R] Заменить");
                HubKey(Key(ConsoleKey.Escape, (char)27));
                bool i = pg == null && am.Temp == null;
                ok = (a && b && c && d && e && f && g && h && i).ToString();
            }
            catch (Exception ex) { ok = "ошибка " + ex.Message; }
            finally
            {
                AmCleanup();
                simMediaRoot = old; simAmDownloads = oldDl;
                hEdit = false; hRoot = null;
                screen = 3; pg = null; msg = null;
                AddMod.DeleteTree(tmp);
            }
            return "\"hubAddMod\":\"" + ok + "\"";
        }
    }
}
