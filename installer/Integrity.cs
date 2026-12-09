using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    // one line of the host's file list (files.manifest inside a build file)
    public class ManFile
    {
        public string Path;      // inside the mod folder, with /
        public long Size;
        public string Sha1 = ""; // "" or "-" = not hashed
    }

    public class FileManifest
    {
        public List<string> Mods = new List<string>();
        public Dictionary<string, List<ManFile>> Files = new Dictionary<string, List<ManFile>>(StringComparer.OrdinalIgnoreCase);
        public int Count;
        public bool Complete;    // the closing line was there
    }

    public class ModProblem
    {
        public string Name = "";
        public bool FolderMissing, Empty;
        public int Total, Missing, Size, Hash, Includes, Extra;
        public List<string> Examples = new List<string>();
        public List<string> Files = new List<string>();          // rel paths (with /) to bring from the host: missing, other size, other hash; no cap
        public List<string> ExtraConfigs = new List<string>();   // rel paths (with /) of extra config files (xrRazom refuses the join because of them)

        // the host has to send files (as against only extra files to remove here)
        public bool NeedsHost { get { return FolderMissing || Empty || Missing + Size + Hash + Includes > 0; } }

        public string What()
        {
            if (FolderMissing) return "папки мода нет";
            if (Empty) return "папка пустая";
            List<string> l = new List<string>();
            if (Missing > 0) l.Add("нет файлов: " + Missing);
            if (Size > 0) l.Add("другой размер: " + Size);
            if (Hash > 0) l.Add("другое содержимое: " + Hash);
            if (Includes > 0) l.Add("не найден #include: " + Includes);
            if (ExtraConfigs.Count > 0) l.Add("лишние файлы настроек: " + ExtraConfigs.Count);
            return string.Join(", ", l.ToArray());
        }
    }

    public class IntegrityResult
    {
        public string Mode = "manifest";   // manifest = compared with the host's file list; local = only a sanity check of this PC
        public string Source = "", BuildId = "", BuildWhen = "";
        public int ModsChecked, FilesChecked, Extra, NotEnabled, NotChecked, ExtraConfigs;
        public List<ModProblem> Bad = new List<ModProblem>();
        public double Seconds;
        public bool Aborted;
        public string ReportPath = "", CopyPath = "";
        public bool Ok { get { return Bad.Count == 0 && !Aborted; } }

        // any mod where the host has to send files (not only extra config files to remove)
        public bool HasFileProblems { get { foreach (ModProblem p in Bad) if (p.NeedsHost) return true; return false; } }

        public List<string> HostNames()
        {
            List<string> l = new List<string>();
            foreach (ModProblem p in Bad) if (p.NeedsHost) l.Add(p.Name);
            return l;
        }

        public List<string> BadNames()
        {
            List<string> l = new List<string>();
            foreach (ModProblem p in Bad) l.Add(p.Name);
            return l;
        }

        // one line for the done screen / the top of the report
        public string Line()
        {
            string how = Mode == "manifest" ? "по списку файлов хоста" : "только проверка этого компьютера";
            if (Aborted) return "Проверка целостности прервана";
            if (Bad.Count == 0)
                return "Всё целое ✓ (" + how + "): модов " + ModsChecked + ", файлов " + FilesChecked;
            return "Проверка целостности: проблемы в " + Bad.Count + " из " + ModsChecked + " модов (" + how + ")";
        }
    }

    public class RepairInfo
    {
        public string Path = "", Created = "", Source = "", Where = "";
        public DateTime CreatedUtc, FileTimeUtc;
        public long Size;
        public List<string> Mods = new List<string>();
        public bool Light;                  // kind repairFiles: single files, not whole mods
        public int FileCount, RemoveCount;
        public string When { get { return CreatedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture); } }
    }

    // one line of the machine section of a report: "+ mod\rel" = bring this file, "- mod\rel" = remove this extra config file
    public class RepairItem
    {
        public bool Remove;
        public string Mod = "", Rel = "";   // Rel with /
    }

    // what the host puts into a light repair file
    public class RepairFile { public string Mod, Rel; public long Size; }

    public class RepairFilePlan
    {
        public List<RepairFile> Files = new List<RepairFile>();
        public List<string[]> Removals = new List<string[]>();   // {mod, rel}
        public List<string> Mods = new List<string>();           // every touched mod
        public long Bytes, WholeBytes;                           // the files / the whole folders of the touched mods
        public int MissingOnHost;
    }

    // \\?\ form of a full path: no 260 limit, but no ".." and no "/" inside. Checks are done on the plain path, the prefix is added at the IO call.
    internal static class LongPath
    {
        public static string P(string full)
        {
            if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) return full;
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + full.Substring(2);
            return @"\\?\" + full;
        }

        public static string Strip(string p)
        {
            if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + p.Substring(8);
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) return p.Substring(4);
            return p;
        }

        public static string Parent(string full)
        {
            int i = full.LastIndexOf('\\');
            return i <= 0 ? "" : full.Substring(0, i);
        }
    }

    // "Проверка целостности": the host's file list in a build file (names + sizes of every file of every enabled mod, SHA-1 of the
    // small text files) and a read-only comparison of a game folder with it. No UI; used by Coop.Build and by the engine / hub.
    public static class Integrity
    {
        public const string ManifestEntry = "files.manifest";
        public const string ReportBegin = "=== МОДЫ ДЛЯ ПОЧИНКИ ===";
        public const string ReportEnd = "=== КОНЕЦ СПИСКА ===";
        public const string ReportPrefix = "GAMMA_Coop_report_";
        public const string ExtrasBegin = "=== ЛИШНИЕ ФАЙЛЫ НАСТРОЕК ===";
        public const string FilesBegin = "=== ФАЙЛЫ ДЛЯ ПОЧИНКИ ===";
        static readonly string[] HashExt = { ".ltx", ".script", ".xml", ".ini" };
        const long MaxHash = 16L * 1024 * 1024;
        static readonly Encoding Latin = Encoding.GetEncoding(28591);
        static readonly Regex IncludeRx = new Regex("^[ \\t]*#include[ \\t]+\"([^\"\\r\\n]+)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase);

        public static string ReportFile(string root) { return System.IO.Path.Combine(root, @"GAMMA Coop\integrity_report.txt"); }

        static string Hex(byte[] b)
        {
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        // SHA-1 of a text file with CRLF read as LF: the same mod unpacked by git with or without autocrlf is the same mod
        static string Sha1Text(string file) { string raw; return Sha1Text(file, out raw); }

        // also the SHA-1 of the bytes as they are: builds made before 0.96 wrote raw hashes into files.manifest
        static string Sha1Text(string file, out string raw)
        {
            byte[] b;
            using (FileStream f = new FileStream(LongPath.P(System.IO.Path.GetFullPath(file)), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536))
            {
                b = new byte[f.Length];
                int got = 0, n;
                while (got < b.Length && (n = f.Read(b, got, b.Length - got)) > 0) got += n;
                if (got < b.Length) Array.Resize(ref b, got);
            }
            using (SHA1 h0 = SHA1.Create()) raw = Hex(h0.ComputeHash(b));
            int k = 0;
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i] == 13 && i + 1 < b.Length && b[i + 1] == 10) continue;
                b[k++] = b[i];
            }
            using (SHA1 h = SHA1.Create()) return Hex(h.ComputeHash(b, 0, k));
        }

        // enabled (+) mods of an MO2 modlist.txt, separators left out
        public static List<string> EnabledMods(string modlistFile)
        {
            List<string> r = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(modlistFile, Encoding.UTF8))
            {
                if (line.Length < 2 || line[0] != '+') continue;
                string n = line.Substring(1).TrimEnd();
                if (n.EndsWith("_separator", StringComparison.OrdinalIgnoreCase) || !seen.Add(n)) continue;
                r.Add(n);
            }
            return r;
        }

        static string ModlistOf(string gamma) { return System.IO.Path.Combine(gamma, @"profiles\" + Coop.ActiveProfile(gamma) + @"\modlist.txt"); }

        // files MO2 or the mod itself rewrites: they legitimately differ between two PCs
        internal static bool Noise(string mod, string rel)
        {
            string low = rel.ToLowerInvariant();
            if (low == "meta.ini" || low.EndsWith(".bak") || low.EndsWith(".mohidden") || low.EndsWith(".log")) return true;
            return mod == "Discord RPC" && System.IO.Path.GetFileName(low) == "rpc.py";
        }

        // relative path (with /) -> size, of every file in a mod folder except the noise
        static Dictionary<string, long> LocalFiles(string dir, string mod)
        {
            Dictionary<string, long> r = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            string pre = new DirectoryInfo(dir).FullName.TrimEnd('\\') + "\\";
            foreach (FileInfo fi in new DirectoryInfo(LongPath.P(pre.TrimEnd('\\'))).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                string rel = LongPath.Strip(fi.FullName).Substring(pre.Length);
                if (Noise(mod, rel)) continue;
                r[rel.Replace('\\', '/')] = fi.Length;
            }
            return r;
        }

        // ------------------------------------------------------------ the host's list
        // mods = the enabled mods of the profile; the per-user MCM mod is left out. Text, one line per file:
        // "F<TAB>size<TAB>sha1 of the text with CRLF as LF, or -<TAB>path". Never writes anything; the caller puts the text into the build zip.
        public static string BuildManifestText(string gamma, List<string> mods, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            StringBuilder sb = new StringBuilder(8 * 1024 * 1024);
            sb.Append("GCFM 1\n");
            string modsDir = System.IO.Path.Combine(gamma, "mods");
            int total = 0, done = 0, hashed = 0;
            foreach (string mod in mods)
            {
                done++;
                if (aborted != null && aborted()) throw new OperationCanceledException();
                if (prog != null) prog(mods.Count > 0 ? (double)done / mods.Count : 1.0, "список файлов модов: " + done + " / " + mods.Count);
                if (mod == Coop.McmModName || mod == Coop.CoopMcmMod) continue;
                string dir = System.IO.Path.Combine(modsDir, mod);
                if (!Directory.Exists(dir)) continue;
                try
                {
                    string pre = new DirectoryInfo(dir).FullName.TrimEnd('\\') + "\\";
                    StringBuilder part = new StringBuilder();
                    int n = 0;
                    foreach (FileInfo fi in new DirectoryInfo(LongPath.P(pre.TrimEnd('\\'))).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        string rel = LongPath.Strip(fi.FullName).Substring(pre.Length);
                        if (Noise(mod, rel)) continue;
                        string sha = "-";
                        long len = fi.Length;
                        if (len <= MaxHash && Array.IndexOf(HashExt, fi.Extension.ToLowerInvariant()) >= 0)
                        {
                            try { sha = Sha1Text(LongPath.Strip(fi.FullName)); hashed++; }
                            catch (IOException) { sha = "-"; }
                        }
                        part.Append("F\t").Append(len.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(sha).Append('\t').Append(rel.Replace('\\', '/')).Append('\n');
                        n++;
                    }
                    if (n == 0) continue;
                    sb.Append("M\t").Append(mod).Append('\n').Append(part);
                    total += n;
                }
                catch (Exception e) { if (log != null) log("Список файлов: мод «" + mod + "» не прочитан: " + e.Message); }
            }
            sb.Append("E\t").Append(total.ToString(CultureInfo.InvariantCulture)).Append('\n');
            if (log != null) log("Список файлов модов: " + total + " файлов, с хэшем " + hashed);
            return sb.ToString();
        }

        public static FileManifest ParseManifest(string text)
        {
            FileManifest m = new FileManifest();
            List<ManFile> cur = null;
            foreach (string raw in text.Split('\n'))
            {
                if (raw.Length < 2) continue;
                string[] p = raw.TrimEnd('\r').Split('\t');
                if (p[0] == "M" && p.Length >= 2) { cur = new List<ManFile>(); m.Mods.Add(p[1]); m.Files[p[1]] = cur; }
                else if (p[0] == "F" && p.Length >= 4 && cur != null)
                {
                    ManFile f = new ManFile();
                    long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out f.Size);
                    f.Sha1 = p[2]; f.Path = p[3];
                    cur.Add(f); m.Count++;
                }
                else if (p[0] == "E" && p.Length >= 2) m.Complete = true;
            }
            return m;
        }

        // null when the build has no file list (format 1 / 2)
        public static FileManifest ReadManifestFile(string zipPath)
        {
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry e = z.GetEntry(ManifestEntry);
                if (e == null) return null;
                string txt;
                using (StreamReader r = new StreamReader(e.Open(), new UTF8Encoding(false), true)) txt = r.ReadToEnd();
                FileManifest m = ParseManifest(txt);
                return m.Complete ? m : null;
            }
        }

        // ------------------------------------------------------------ the check
        static HashSet<string> LocalEnabled(string gamma)
        {
            string ml = ModlistOf(gamma);
            if (!File.Exists(ml)) return null;
            return new HashSet<string>(EnabledMods(ml), StringComparer.OrdinalIgnoreCase);
        }

        static void Example(ModProblem p, string path, string why)
        {
            if (p.Examples.Count < 3) p.Examples.Add(path + " (" + why + ")");
        }

        // read-only: compares the enabled mods of the game folder with the host's list
        public static IntegrityResult CheckManifest(string root, FileManifest m, Action<double, string> prog, Func<bool> aborted)
        {
            Stopwatch sw = Stopwatch.StartNew();
            IntegrityResult r = new IntegrityResult();
            r.Mode = "manifest";
            string gamma = System.IO.Path.Combine(root, "GAMMA"), modsDir = System.IO.Path.Combine(gamma, "mods");
            HashSet<string> enabled = LocalEnabled(gamma);
            int i = 0;
            foreach (string mod in m.Mods)
            {
                i++;
                if (aborted != null && aborted()) { r.Aborted = true; break; }
                if (prog != null) prog((double)i / m.Mods.Count, "проверка модов: " + i + " / " + m.Mods.Count);
                if (enabled != null && !enabled.Contains(mod)) { r.NotEnabled++; continue; }
                r.ModsChecked++;
                List<ManFile> want = m.Files[mod];
                ModProblem p = new ModProblem();
                p.Name = mod; p.Total = want.Count;
                r.FilesChecked += want.Count;
                string dir = System.IO.Path.Combine(modsDir, mod);
                if (!Directory.Exists(dir))
                {
                    p.FolderMissing = true; p.Missing = want.Count;
                    foreach (ManFile f in want) p.Files.Add(f.Path);
                    r.Bad.Add(p);
                    continue;
                }
                Dictionary<string, long> have;
                try { have = LocalFiles(dir, mod); }
                catch (Exception e)
                {
                    p.Missing = want.Count; p.Examples.Add("папка не читается: " + e.Message);
                    foreach (ManFile f in want) p.Files.Add(f.Path);
                    r.Bad.Add(p); continue;
                }
                HashSet<string> hostSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool cfgRoot = false, gdRoot = false;   // the mod keeps its data in configs\ (no gamedata\) = its root is the data root
                foreach (ManFile f in want)
                {
                    hostSet.Add(f.Path);
                    if (f.Path.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)) cfgRoot = true;
                    else if (f.Path.StartsWith("gamedata/", StringComparison.OrdinalIgnoreCase)) gdRoot = true;
                }
                bool rootIsData = cfgRoot && !gdRoot;
                foreach (ManFile f in want)
                {
                    long sz;
                    if (!have.TryGetValue(f.Path, out sz)) { p.Missing++; p.Files.Add(f.Path); Example(p, f.Path, "нет файла"); continue; }
                    if (f.Sha1.Length > 0 && f.Sha1 != "-")
                    {
                        // a text file: by content (a different size can be just CRLF against LF)
                        string h, raw;
                        try { h = Sha1Text(System.IO.Path.Combine(dir, f.Path.Replace('/', '\\')), out raw); }
                        catch (IOException) { continue; }   // busy right now: not a proof of a broken file
                        if (h != f.Sha1 && raw != f.Sha1) { p.Hash++; p.Files.Add(f.Path); Example(p, f.Path, "содержимое другое"); }
                    }
                    else if (sz != f.Size) { p.Size++; p.Files.Add(f.Path); Example(p, f.Path, "размер " + sz + " вместо " + f.Size); }
                }
                foreach (string k in have.Keys)
                {
                    if (hostSet.Contains(k)) continue;
                    p.Extra++;
                    if (k.StartsWith("gamedata/configs/", StringComparison.OrdinalIgnoreCase) || (rootIsData && k.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)))
                        p.ExtraConfigs.Add(k);
                }
                if (p.Extra > 0) r.Extra += p.Extra;
                r.ExtraConfigs += p.ExtraConfigs.Count;
                if (p.Missing + p.Size + p.Hash > 0 || p.ExtraConfigs.Count > 0) r.Bad.Add(p);
            }
            r.Seconds = sw.Elapsed.TotalSeconds;
            return r;
        }

        // gamedata-relative path of "inc" written in a file that lives in gamedata-relative folder dirRel; null = cannot say
        static string ResolveInclude(string dirRel, string inc)
        {
            if (inc.IndexOf(':') >= 0 || inc.IndexOf('$') >= 0) return null;
            string p = (dirRel.Length > 0 ? dirRel + "/" : "") + inc.Replace('\\', '/');
            List<string> parts = new List<string>();
            foreach (string s in p.Split('/'))
            {
                if (s.Length == 0 || s == ".") continue;
                if (s == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); }
                else parts.Add(s);
            }
            return string.Join("/", parts.ToArray()).ToLowerInvariant();
        }

        // no host list available: only what this PC can say about itself. Every enabled mod folder must exist and hold a file;
        // every .ltx "#include" must resolve inside gamedata of an enabled mod or of ANOMALY. The base game keeps part of its files in
        // archives that cannot be read here (and a disabled mod may only override one of them), so an include nobody provides is an error
        // only when a file of that name lies elsewhere inside the same mod; the rest is counted as "не проверено". Prefers under-reporting.
        public static IntegrityResult CheckLocal(string root, Action<double, string> prog, Func<bool> aborted)
        {
            Stopwatch sw = Stopwatch.StartNew();
            IntegrityResult r = new IntegrityResult();
            r.Mode = "local";
            string gamma = System.IO.Path.Combine(root, "GAMMA"), modsDir = System.IO.Path.Combine(gamma, "mods");
            string ml = ModlistOf(gamma);
            if (!File.Exists(ml)) throw new Exception("Не найден список модов профиля: " + ml);
            List<string> enabledList = EnabledMods(ml);
            HashSet<string> enabled = new HashSet<string>(enabledList, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, ModProblem> problems = new Dictionary<string, ModProblem>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> gd = new HashSet<string>(StringComparer.OrdinalIgnoreCase);          // gamedata-relative files of enabled mods + ANOMALY
            List<string[]> ltx = new List<string[]>();                                            // {full path, mod, gamedata-relative folder, name}
            HashSet<string> modLtx = new HashSet<string>();                                       // "mod|name" of those
            List<string> dirs = new List<string>();
            foreach (string d in Directory.GetDirectories(modsDir)) dirs.Add(System.IO.Path.GetFileName(d));
            int i = 0;
            foreach (string mod in dirs)
            {
                i++;
                if (aborted != null && aborted()) { r.Aborted = true; return r; }
                if (prog != null) prog(0.5 * i / Math.Max(1, dirs.Count), "читаю моды: " + i + " / " + dirs.Count);
                bool on = enabled.Contains(mod);
                string dir = System.IO.Path.Combine(modsDir, mod);
                string pre = new DirectoryInfo(dir).FullName.TrimEnd('\\') + "\\";
                int files = 0;
                try
                {
                    foreach (FileInfo fi in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        string rel = fi.FullName.Substring(pre.Length).Replace('\\', '/');
                        if (Noise(mod, rel)) continue;
                        files++;
                        bool isLtx = fi.Extension.Equals(".ltx", StringComparison.OrdinalIgnoreCase);
                        if (!rel.StartsWith("gamedata/", StringComparison.OrdinalIgnoreCase)) continue;
                        string g = rel.Substring(9);
                        if (on)
                        {
                            gd.Add(g);
                            if (isLtx && fi.Length <= 2 * 1024 * 1024)
                            {
                                int sl = g.LastIndexOf('/');
                                ltx.Add(new string[] { fi.FullName, mod, sl < 0 ? "" : g.Substring(0, sl), sl < 0 ? g : g.Substring(sl + 1) });
                                modLtx.Add(mod + "|" + (sl < 0 ? g : g.Substring(sl + 1)).ToLowerInvariant());
                            }
                        }
                    }
                }
                catch (Exception) { if (on) { r.NotChecked++; continue; } }
                if (!on) continue;
                r.ModsChecked++; r.FilesChecked += files;
                // an empty "gamedata" is a legit (empty) mod; a folder with nothing at all is a broken one
                if (files == 0 && Directory.GetFileSystemEntries(dir).Length == 0)
                {
                    ModProblem p = new ModProblem();
                    p.Name = mod; p.Empty = true;
                    problems[mod] = p;
                }
            }
            foreach (string mod in enabledList)
                if (!Directory.Exists(System.IO.Path.Combine(modsDir, mod)))
                {
                    ModProblem p = new ModProblem();
                    p.Name = mod; p.FolderMissing = true;
                    problems[mod] = p;
                    r.ModsChecked++;
                }
            string agd = System.IO.Path.Combine(root, @"ANOMALY\gamedata");
            if (Directory.Exists(agd))
            {
                try
                {
                    string pre = new DirectoryInfo(agd).FullName.TrimEnd('\\') + "\\";
                    foreach (FileInfo fi in new DirectoryInfo(agd).EnumerateFiles("*", SearchOption.AllDirectories)) gd.Add(fi.FullName.Substring(pre.Length).Replace('\\', '/'));
                }
                catch (Exception) { }
            }
            i = 0;
            foreach (string[] f in ltx)
            {
                i++;
                if (aborted != null && aborted()) { r.Aborted = true; return r; }
                if (prog != null && i % 200 == 0) prog(0.5 + 0.5 * i / ltx.Count, "ищу #include: " + i + " / " + ltx.Count);
                string text;
                try { text = Latin.GetString(File.ReadAllBytes(f[0])); }
                catch (Exception) { continue; }
                if (text.IndexOf("#include", StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (Match mt in IncludeRx.Matches(text))
                {
                    string inc = mt.Groups[1].Value.Trim();
                    string want = ResolveInclude(f[2], inc);
                    if (want == null) { r.NotChecked++; continue; }
                    if (gd.Contains(want)) continue;
                    // a file of that name inside the same mod, just not where the include looks: a half-replaced or misplaced mod
                    if (!modLtx.Contains(f[1] + "|" + want.Substring(want.LastIndexOf('/') + 1))) { r.NotChecked++; continue; }
                    string why = "лежит в другой папке этого же мода";
                    ModProblem p;
                    if (!problems.TryGetValue(f[1], out p)) { p = new ModProblem(); p.Name = f[1]; problems[f[1]] = p; }
                    p.Includes++;
                    Example(p, f[3] + ": #include \"" + inc + "\"", why);
                }
            }
            foreach (string mod in enabledList) { ModProblem p; if (problems.TryGetValue(mod, out p)) r.Bad.Add(p); }
            r.Seconds = sw.Elapsed.TotalSeconds;
            return r;
        }

        // the host's list from the given build (when it has one) or from the newest saved build that has one; otherwise the local check.
        // zipPath may be null.
        public static IntegrityResult Run(string root, string zipPath, Action<double, string> prog, Func<bool> aborted, Action<string> log)
        {
            List<string> cands = new List<string>();
            if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath)) cands.Add(zipPath);
            string bd = Coop.BuildsDir(root);
            if (Directory.Exists(bd))
            {
                List<string> l = new List<string>(Directory.GetFiles(bd, "*.zip"));
                l.Sort(delegate (string a, string b) { return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)); });
                foreach (string s in l) if (!cands.Exists(delegate (string c) { return string.Equals(c, s, StringComparison.OrdinalIgnoreCase); })) cands.Add(s);
            }
            FileManifest m = null;
            string src = null;
            foreach (string c in cands)
            {
                try { m = ReadManifestFile(c); }
                catch (Exception e) { if (log != null) log("Список файлов из " + c + " не прочитан: " + e.Message); m = null; }
                if (m != null) { src = c; break; }
            }
            IntegrityResult r;
            if (m != null)
            {
                r = CheckManifest(root, m, prog, aborted);
                r.Source = src;
                PackInfo pk = Coop.Probe(src);
                if (pk != null) { r.BuildId = pk.BuildId; r.BuildWhen = pk.When; }
            }
            else r = CheckLocal(root, prog, aborted);
            if (log != null) log("Проверка целостности: " + r.Line() + ", " + r.Seconds.ToString("F1", CultureInfo.InvariantCulture) + " с" + (r.Source.Length > 0 ? ", сборка " + r.Source : ""));
            return r;
        }

        // ------------------------------------------------------------ the report
        public static string ReportText(string root, IntegrityResult r)
        {
            StringBuilder b = new StringBuilder();
            b.Append("G.A.M.M.A. Coop — проверка целостности\r\n");
            b.Append("Дата: ").Append(DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)).Append("\r\n");
            b.Append("Компьютер: ").Append(Environment.MachineName).Append("\r\n");
            b.Append("Папка игры: ").Append(root).Append("\r\n");
            b.Append("Сверка: ").Append(r.Mode == "manifest" ? "со списком файлов хоста (сборка " + (r.BuildId.Length > 0 ? r.BuildId : "?") + (r.BuildWhen.Length > 0 ? " от " + r.BuildWhen : "") + ")" : "только проверка этого компьютера (в сборке нет списка файлов)").Append("\r\n");
            b.Append("Итог: ").Append(r.Line()).Append("\r\n");
            b.Append("Проверено модов: ").Append(r.ModsChecked).Append(", файлов: ").Append(r.FilesChecked).Append(", лишних файлов: ").Append(r.Extra)
                .Append(", не проверено: ").Append(r.NotChecked).Append(", время: ").Append(r.Seconds.ToString("F1", CultureInfo.InvariantCulture)).Append(" с\r\n\r\n");
            b.Append(ReportBegin).Append("\r\n");
            foreach (ModProblem p in r.Bad) b.Append(p.Name).Append("\r\n");
            b.Append(ReportEnd).Append("\r\n\r\n");
            if (r.Bad.Count > 0)
            {
                b.Append("Подробности:\r\n");
                foreach (ModProblem p in r.Bad)
                {
                    b.Append("  ").Append(p.Name).Append(" — ").Append(p.What()).Append("\r\n");
                    foreach (string e in p.Examples) b.Append("      ").Append(e).Append("\r\n");
                }
                b.Append("\r\nПришли этот файл хосту: у него [H] «Моды для починки» соберёт файл починки — только из нужных файлов, не целыми модами.\r\n");
            }
            if (r.ExtraConfigs > 0)
            {
                b.Append("\r\nЛишние файлы настроек — из-за них xrRazom не пускает в игру (убрать: [5] Проверить целостность → [X]):\r\n");
                b.Append(ExtrasBegin).Append("\r\n");
                foreach (ModProblem p in r.Bad) foreach (string e in p.ExtraConfigs) b.Append(p.Name).Append('\\').Append(e.Replace('/', '\\')).Append("\r\n");
                b.Append(ReportEnd).Append("\r\n");
            }
            StringBuilder items = new StringBuilder();
            foreach (ModProblem p in r.Bad)
            {
                foreach (string f in p.Files) items.Append("+ ").Append(p.Name).Append('\\').Append(f.Replace('/', '\\')).Append("\r\n");
                foreach (string e in p.ExtraConfigs) items.Append("- ").Append(p.Name).Append('\\').Append(e.Replace('/', '\\')).Append("\r\n");
            }
            if (items.Length > 0)
            {
                // for the host's [H]: every file to bring (+) and every extra config file to remove (-); an Alpha 4 host stops at the first ReportEnd above
                b.Append("\r\n").Append(FilesBegin).Append("\r\n").Append(items).Append(ReportEnd).Append("\r\n");
            }
            return b.ToString();
        }

        // writes root\GAMMA Coop\integrity_report.txt (reportFile) and, when something is broken, a copy GAMMA_Coop_report_<date>.txt in copyDir
        // (Downloads: the friend sends it to the host). Either path may be null. Failures are logged, never thrown.
        public static void SaveReport(string root, IntegrityResult r, string reportFile, string copyDir, Action<string> log)
        {
            string text = ReportText(root, r);
            try
            {
                if (reportFile != null)
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(reportFile));
                    File.WriteAllText(reportFile, text, new UTF8Encoding(true));
                    r.ReportPath = reportFile;
                }
                if (copyDir != null && r.Bad.Count > 0)
                {
                    Directory.CreateDirectory(copyDir);
                    string cp = System.IO.Path.Combine(copyDir, ReportPrefix + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".txt");
                    File.WriteAllText(cp, text, new UTF8Encoding(true));
                    r.CopyPath = cp;
                }
            }
            catch (Exception e) { if (log != null) log("Отчёт о целостности не записан: " + e.Message); }
        }

        // mod names from a report file (what the friend sent); empty when the file is not a report
        public static List<string> ReadReportMods(string file)
        {
            List<string> r = new List<string>();
            bool inside = false;
            foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
            {
                string l = raw.Trim();
                if (l == ReportBegin) { inside = true; continue; }
                if (l == ReportEnd) break;
                if (inside && l.Length > 0 && !r.Contains(l)) r.Add(l);
            }
            return r;
        }

        // the machine section of a report: null = an old report (no such section), otherwise the files to bring / to remove
        public static List<RepairItem> ReadReportFiles(string file)
        {
            List<RepairItem> r = null;
            bool inside = false;
            foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
            {
                string l = raw.Trim();
                if (l == FilesBegin) { inside = true; if (r == null) r = new List<RepairItem>(); continue; }
                if (!inside) continue;
                if (l == ReportEnd) break;
                if (l.Length < 4 || l[1] != ' ' || (l[0] != '+' && l[0] != '-')) continue;
                string rest = l.Substring(2);
                int sl = rest.IndexOf('\\');
                if (sl <= 0) continue;
                RepairItem it = new RepairItem();
                it.Remove = l[0] == '-'; it.Mod = rest.Substring(0, sl); it.Rel = rest.Substring(sl + 1).Replace('\\', '/');
                if (!ModOk(it.Mod) || !RelOk(it.Rel)) continue;
                r.Add(it);
            }
            return r;
        }

        // an extra file / a name from a report or a zip is only used when it is a plain relative path: no drive, no "..", no empty parts
        public static bool RelOk(string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel[0] == '/' || rel[0] == '\\' || rel.IndexOf(':') >= 0) return false;
            char[] bad = System.IO.Path.GetInvalidFileNameChars();
            foreach (string seg in rel.Replace('/', '\\').Split('\\'))
                if (seg.Length == 0 || seg == "." || seg == ".." || seg.IndexOfAny(bad) >= 0 || seg != seg.TrimEnd(' ', '.')) return false;   // Windows drops a trailing space / dot: the name would point elsewhere
            return true;
        }

        // a mod folder name (the same rule as Coop.ValidName) that is not one of the per-user MCM mods
        public static bool ModOk(string n)
        {
            return n != null && n.Trim().Length > 0 && n == n.TrimEnd(' ', '.') && n.IndexOfAny(new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) < 0
                && n != Coop.McmModName && n != Coop.CoopMcmMod;
        }

        static string FullRoot(string root) { return System.IO.Path.GetFullPath(root).TrimEnd('\\'); }

        // throws when the file or any folder above it (up to the mod folder) is a junction / symlink; modDir itself is checked by the caller once
        internal static void GuardFile(string modDir, string file)
        {
            for (string cur = file; cur.Length > modDir.Length; cur = LongPath.Parent(cur))
            {
                FileAttributes a;
                try { a = File.GetAttributes(LongPath.P(cur)); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if ((a & FileAttributes.ReparsePoint) != 0) throw new Exception("Отказ: в пути перенаправление (junction/symlink): " + cur);
            }
        }

        // creates dir (and its missing parents above stop); the new folders are appended to made, shallow first
        internal static void MakeDirs(string dir, string stop, List<string> made)
        {
            List<string> need = new List<string>();
            for (string cur = dir; cur.Length > stop.Length && !Directory.Exists(LongPath.P(cur)); cur = LongPath.Parent(cur)) need.Insert(0, cur);
            Directory.CreateDirectory(LongPath.P(dir));
            made.AddRange(need);
        }

        // removes dir when nothing but empty folders is inside it (a backup folder whose moves were all undone); anything with a file stays
        internal static void PruneEmpty(string dir)
        {
            string p = LongPath.P(dir);
            if (!Directory.Exists(p)) return;
            foreach (string sub in Directory.GetDirectories(p)) PruneEmpty(LongPath.Strip(sub));
            if (Directory.GetFileSystemEntries(p).Length == 0) Directory.Delete(p, false);
        }

        // a folder that does not exist yet: root\GAMMA Coop\<sub>\<stamp>, then <stamp>-2, -3 ...
        internal static string FreshDir(string rootFull, string sub, string stampFormat)
        {
            string a = rootFull + @"\GAMMA Coop\" + sub + @"\" + DateTime.Now.ToString(stampFormat, CultureInfo.InvariantCulture);
            string d = a;
            for (int n = 2; Directory.Exists(LongPath.P(d)); n++) d = a + "-" + n;
            return d;
        }

        // moves (never deletes) extra files of mods to root\GAMMA Coop\removed_extras\<stamp>\<mod>\<rel>. items = {mod, rel}. Returns that folder;
        // throws when nothing could be moved. Items that are not plain names, or are the per-user MCM mods, are refused; a file that is gone is skipped.
        public static string MoveExtras(string root, List<string[]> items, Action<string> log)
        {
            int moved;
            return MoveExtras(root, items, log, out moved);
        }

        // moved = how many files really went. A failed item is logged and skipped; throws only when nothing at all was moved.
        public static string MoveExtras(string root, List<string[]> items, Action<string> log, out int moved)
        {
            string rootFull = FullRoot(root), modsDir = rootFull + @"\GAMMA\mods";
            string dest = FreshDir(rootFull, "removed_extras", "yyyyMMdd-HHmm");
            HashSet<string> guarded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> made = new List<string>();
            moved = 0;
            foreach (string[] it in items)
            {
                string mod = it[0], rel = it[1];
                if (!ModOk(mod) || !RelOk(rel)) { if (log != null) log("Лишний файл пропущен (недопустимое имя): " + mod + "\\" + rel); continue; }
                try
                {
                    string modDir = modsDir + "\\" + mod, src = modDir + "\\" + rel.Replace('/', '\\');
                    if (guarded.Add(mod)) Safety.GuardWrite(rootFull, modDir, false);
                    GuardFile(modDir, src);
                    if (!File.Exists(LongPath.P(src))) { if (log != null) log("Лишнего файла уже нет: " + mod + "\\" + rel); continue; }
                    string to = dest + "\\" + mod + "\\" + rel.Replace('/', '\\');
                    MakeDirs(LongPath.Parent(to), rootFull + @"\GAMMA Coop", made);
                    File.Move(LongPath.P(src), LongPath.P(to));
                    moved++;
                }
                catch (Exception e) { if (log != null) log("Лишний файл не перенесён: " + mod + "\\" + rel + " (" + e.Message + ")"); }
            }
            if (moved == 0)
            {
                try { PruneEmpty(dest); } catch (Exception) { }
                throw new Exception("Нечего переносить: этих файлов уже нет, имена не подходят или файлы заняты");
            }
            if (log != null) log("Лишние файлы настроек перенесены: " + moved + " → " + dest);
            return dest;
        }
    }

    // "Собрать моды для починки" (host) and "применить файл починки" (friend): whole mod folders or only the needed files in a small zip
    public static partial class Coop
    {
        public const string RepairPrefix = "GAMMA_Coop_repair_";
        public const string RepairEntry = "repair.json";

        public static string NewRepairName() { return RepairPrefix + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".zip"; }

        // null when the file is not a repair file. kind "repair" = whole mod folders; "repairFiles" = single files + extra files to remove (Alpha 5)
        public static RepairInfo ProbeRepair(string zipPath)
        {
            try
            {
                if (!File.Exists(zipPath)) return null;
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                {
                    ZipArchiveEntry e = z.GetEntry(RepairEntry);
                    if (e == null) return null;
                    string txt;
                    using (StreamReader r = new StreamReader(e.Open(), new UTF8Encoding(false), true)) txt = r.ReadToEnd();
                    Dictionary<string, object> d = Ser().DeserializeObject(txt) as Dictionary<string, object>;
                    if (d == null) return null;
                    string kind = Str(d, "kind");
                    if (kind != "repair" && kind != "repairFiles") return null;
                    RepairInfo ri = new RepairInfo();
                    ri.Light = kind == "repairFiles";
                    ri.Path = zipPath; ri.Created = Str(d, "created"); ri.Source = Str(d, "sourceComputer");
                    try { ri.Size = new FileInfo(zipPath).Length; } catch (Exception) { }
                    if (!DateTime.TryParse(ri.Created, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out ri.CreatedUtc))
                        ri.CreatedUtc = File.GetLastWriteTimeUtc(zipPath);
                    IEnumerable ml = d.ContainsKey("mods") ? d["mods"] as IEnumerable : null;
                    if (ml != null) foreach (object o in ml) if (o != null) ri.Mods.Add(o.ToString());
                    IEnumerable fl = d.ContainsKey("files") ? d["files"] as IEnumerable : null;
                    if (fl != null) foreach (object o in fl) if (o != null) ri.FileCount++;
                    IEnumerable rl = d.ContainsKey("remove") ? d["remove"] as IEnumerable : null;
                    if (rl != null) foreach (object o in rl) if (o != null) ri.RemoveCount++;
                    return ri;
                }
            }
            catch (Exception) { return null; }
        }

        // host: zips the given mod folders of hostRoot (read-only). Returns the number of mods that went in.
        public static int BuildRepair(string hostRoot, List<string> mods, string outZip, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string modsDir = System.IO.Path.Combine(hostRoot, @"GAMMA\mods");
            List<string> names = new List<string>(), srcs = new List<string>(), put = new List<string>();
            foreach (string m in mods)
            {
                if (!ValidName(m)) { log("Имя мода не подходит, пропускаю: " + m); continue; }
                if (m == McmModName || m == CoopMcmMod) { log("Личные настройки не отправляю: " + m); continue; }
                string dir = System.IO.Path.Combine(modsDir, m);
                if (!Directory.Exists(dir)) { log("У хоста нет мода «" + m + "» — пропускаю"); continue; }
                int before = names.Count;
                string pre = System.IO.Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                foreach (FileInfo fi in new DirectoryInfo(LongPath.P(pre.TrimEnd('\\'))).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    string f = LongPath.Strip(fi.FullName);
                    names.Add("mods/" + m + "/" + f.Substring(pre.Length).Replace('\\', '/')); srcs.Add(f);
                }
                if (names.Count == before) { log("Мод «" + m + "» пустой — пропускаю"); continue; }
                put.Add(m);
            }
            if (put.Count == 0) throw new Exception("Нечего собирать: ни одного из этих модов нет у тебя в GAMMA\\mods.");
            WriteRepairZip(outZip, names, srcs, put, null, prog, aborted);
            return put.Count;
        }

        static long DirBytes(string dir)
        {
            long n = 0;
            try
            {
                if (!Directory.Exists(LongPath.P(dir))) return 0;
                foreach (FileInfo fi in new DirectoryInfo(LongPath.P(dir)).EnumerateFiles("*", SearchOption.AllDirectories)) n += fi.Length;
            }
            catch (Exception) { }
            return n;
        }

        // host, read-only: what a light repair file would hold for the items of a friend's report. A "+" file the host lacks is counted in
        // MissingOnHost and left out; a "-" item the host has itself becomes a file (the host's copy goes to the friend); MCM mods are never sent.
        public static RepairFilePlan PlanRepairFiles(string hostRoot, List<RepairItem> items)
        {
            RepairFilePlan pl = new RepairFilePlan();
            string modsDir = System.IO.Path.GetFullPath(hostRoot).TrimEnd('\\') + @"\GAMMA\mods";
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase), mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RepairItem it in items)
            {
                if (!Integrity.ModOk(it.Mod) || !Integrity.RelOk(it.Rel)) continue;
                if (!seen.Add(it.Mod + "|" + it.Rel)) continue;
                string src = modsDir + "\\" + it.Mod + "\\" + it.Rel.Replace('/', '\\');
                if (File.Exists(LongPath.P(src)))
                {
                    RepairFile f = new RepairFile();
                    f.Mod = it.Mod; f.Rel = it.Rel;
                    try { f.Size = new FileInfo(LongPath.P(src)).Length; } catch (Exception) { }
                    pl.Files.Add(f); pl.Bytes += f.Size;
                }
                else if (it.Remove) pl.Removals.Add(new string[] { it.Mod, it.Rel });
                else { pl.MissingOnHost++; continue; }
                if (mods.Add(it.Mod)) pl.Mods.Add(it.Mod);
            }
            foreach (string m in pl.Mods) pl.WholeBytes += DirBytes(modsDir + "\\" + m);
            return pl;
        }

        // host: zips the files of the plan (same mods/<mod>/<rel> layout) + repair.json with "remove". Returns the number of files in it.
        public static int BuildRepairFiles(string hostRoot, RepairFilePlan plan, string outZip, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            if (plan.Files.Count == 0 && plan.Removals.Count == 0) throw new Exception("Нечего собирать: у тебя нет ни одного из нужных файлов.");
            string modsDir = System.IO.Path.GetFullPath(hostRoot).TrimEnd('\\') + @"\GAMMA\mods";
            List<string> names = new List<string>(), srcs = new List<string>(), remove = new List<string>();
            foreach (RepairFile f in plan.Files)
            {
                names.Add("mods/" + f.Mod + "/" + f.Rel); srcs.Add(modsDir + "\\" + f.Mod + "\\" + f.Rel.Replace('/', '\\'));
            }
            foreach (string[] r in plan.Removals) remove.Add("mods/" + r[0] + "/" + r[1]);
            WriteRepairZip(outZip, names, srcs, plan.Mods, remove, prog, aborted);
            if (log != null) log("Файл починки (только нужные файлы): " + names.Count + " файлов, убрать у друга " + remove.Count);
            return names.Count;
        }

        // names[i] = entry name, srcs[i] = file of the host. remove != null = a light file (kind repairFiles, format 2)
        static void WriteRepairZip(string outZip, List<string> names, List<string> srcs, List<string> mods, List<string> remove, Action<double, string> prog, Func<bool> aborted)
        {
            long grand = 0;
            foreach (string s in srcs) { try { grand += new FileInfo(LongPath.P(System.IO.Path.GetFullPath(s))).Length; } catch (Exception) { } }
            string outDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outZip));
            Directory.CreateDirectory(outDir);
            string tmp = outZip + ".tmp";
            if (File.Exists(tmp)) Safety.DeleteFile(outDir, tmp, false);
            List<object> files = new List<object>();
            long bytes = 0;
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite))
                using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    byte[] buf = new byte[81920];
                    for (int i = 0; i < names.Count; i++)
                    {
                        string sp = LongPath.P(System.IO.Path.GetFullPath(srcs[i]));
                        ZipArchiveEntry e = z.CreateEntry(names[i], CompressionLevel.Optimal);
                        DateTime lw = File.GetLastWriteTime(sp);
                        if (lw.Year < 1980 || lw.Year > 2099) lw = DateTime.Now;
                        e.LastWriteTime = lw;
                        long size = 0;
                        using (SHA256 h = SHA256.Create())
                        using (Stream o = e.Open())
                        using (FileStream src = new FileStream(sp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0)
                            {
                                if (aborted != null && aborted()) throw new OperationCanceledException();
                                h.TransformBlock(buf, 0, n, null, 0); o.Write(buf, 0, n); size += n;
                            }
                            h.TransformFinalBlock(buf, 0, 0);
                            Dictionary<string, object> fd = new Dictionary<string, object>();
                            fd["path"] = names[i]; fd["size"] = size; fd["sha256"] = Hex(h.Hash);
                            files.Add(fd);
                        }
                        bytes += size;
                        if (prog != null) prog(grand > 0 ? Math.Min(1.0, (double)bytes / grand) : 1.0, "сжимаю файлы: " + (i + 1) + " / " + names.Count);
                    }
                    Dictionary<string, object> man = new Dictionary<string, object>();
                    man["format"] = remove != null ? 2 : 1; man["kind"] = remove != null ? "repairFiles" : "repair"; man["build"] = BuildName;
                    man["created"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                    man["sourceComputer"] = Environment.MachineName;
                    man["mods"] = new List<object>(mods.ToArray());
                    man["files"] = files;
                    if (remove != null) man["remove"] = new List<object>(remove.ToArray());
                    ZipArchiveEntry me = z.CreateEntry(RepairEntry, CompressionLevel.Optimal);
                    using (Stream o = me.Open())
                    {
                        byte[] mb = new UTF8Encoding(false).GetBytes(Ser().Serialize(man));
                        o.Write(mb, 0, mb.Length);
                    }
                }
                if (File.Exists(outZip)) Safety.DeleteFile(outDir, outZip, false);
                File.Move(tmp, outZip);
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) Safety.DeleteFile(outDir, tmp, false); } catch (Exception) { }
                throw;
            }
        }

        // like WriteEntry (the hash is checked while writing) but through \\?\ paths: a >260 char destination works
        static void WriteEntryLong(ZipArchiveEntry e, string dest, string expectSha)
        {
            using (Stream s = e.Open())
            using (FileStream f = new FileStream(LongPath.P(dest), FileMode.Create, FileAccess.Write))
            using (SHA256 h = SHA256.Create())
            {
                byte[] buf = new byte[81920];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { f.Write(buf, 0, n); h.TransformBlock(buf, 0, n, null, 0); }
                h.TransformFinalBlock(buf, 0, 0);
                if (expectSha != null && Hex(h.Hash) != expectSha) throw new Exception("Файл починки изменился во время распаковки (не совпала контрольная сумма): " + e.FullName);
            }
            try { File.SetLastWriteTime(LongPath.P(dest), e.LastWriteTime.DateTime); } catch (Exception) { }
        }

        // checked content of a repair file
        class RepairJob
        {
            public bool Light;
            public List<string> Mods = new List<string>();
            public List<string> Paths = new List<string>(), Shas = new List<string>(), ModOf = new List<string>(), RelOf = new List<string>();
            public List<long> Sizes = new List<long>();
            public List<string[]> Removes = new List<string[]>();   // {mod, rel}
            public long Total;
        }

        // "mods/<mod>/<rel>" of a repair file -> {mod, rel}; throws when it is not a plain path of one of the listed mods
        static string[] SplitRepairPath(string p, List<string> mods)
        {
            if (!p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)) throw new Exception("в файле починки лишний путь: " + p);
            string rest = p.Substring(5);
            int sl = rest.IndexOf('/');
            string first = sl <= 0 ? "" : rest.Substring(0, sl);
            if (sl <= 0 || !mods.Exists(delegate (string m) { return string.Equals(m, first, StringComparison.OrdinalIgnoreCase); })) throw new Exception("в файле починки лишний файл: " + p);
            string rel = rest.Substring(sl + 1);
            if (!Integrity.RelOk(rel)) throw new Exception("в файле починки недопустимый путь: " + p);
            return new string[] { first, rel };
        }

        // friend: applies a repair file. Everything is checked first (paths, checksums); nothing is deleted: replaced files / mod folders go to
        // GAMMA Coop\backup, extra files to GAMMA Coop\removed_extras. A failure or a stop midway undoes everything this run did.
        // kind repair = whole mod folders replaced; kind repairFiles = only the listed files replaced, the listed extras moved away.
        // Returns false when stopped.
        public static bool ApplyRepair(string zipPath, string root, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string rootFull = System.IO.Path.GetFullPath(root).TrimEnd('\\');
            string modsDir = rootFull + @"\GAMMA\mods";
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry me = z.GetEntry(RepairEntry);
                if (me == null) throw new Exception("в файле нет " + RepairEntry);
                string txt;
                using (StreamReader r = new StreamReader(me.Open(), new UTF8Encoding(false), true)) txt = r.ReadToEnd();
                Dictionary<string, object> d = Ser().DeserializeObject(txt) as Dictionary<string, object>;
                string kind = d == null ? "" : Str(d, "kind");
                if (kind != "repair" && kind != "repairFiles") throw new Exception("это не файл починки");
                RepairJob j = new RepairJob();
                j.Light = kind == "repairFiles";
                IEnumerable ml = d.ContainsKey("mods") ? d["mods"] as IEnumerable : null;
                if (ml != null) foreach (object o in ml) if (o != null) j.Mods.Add(o.ToString());
                IEnumerable fl = d.ContainsKey("files") ? d["files"] as IEnumerable : null;
                IEnumerable rl = d.ContainsKey("remove") ? d["remove"] as IEnumerable : null;
                if (j.Mods.Count == 0 || fl == null) throw new Exception("файл починки пуст");
                foreach (string m in j.Mods)
                    if (!Integrity.ModOk(m)) throw new Exception("в файле починки недопустимое имя мода: " + m);
                foreach (object o in fl)
                {
                    Dictionary<string, object> fd = o as Dictionary<string, object>;
                    if (fd == null) continue;
                    string p = Str(fd, "path");
                    string[] mr = SplitRepairPath(p, j.Mods);
                    long sz = 0; long.TryParse(Str(fd, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out sz);
                    j.Paths.Add(p); j.Shas.Add(Str(fd, "sha256").ToLowerInvariant()); j.Sizes.Add(sz); j.Total += sz; j.ModOf.Add(mr[0]); j.RelOf.Add(mr[1]);
                }
                if (rl != null) foreach (object o in rl) if (o != null) j.Removes.Add(SplitRepairPath(o.ToString(), j.Mods));
                if (j.Paths.Count == 0 && !(j.Light && j.Removes.Count > 0)) throw new Exception("файл починки пуст");
                long done = 0;
                for (int i = 0; i < j.Paths.Count; i++)
                {
                    if (aborted()) return false;
                    ZipArchiveEntry e = z.GetEntry(j.Paths[i]);
                    if (e == null) throw new Exception("в файле починки нет " + j.Paths[i]);
                    string sha;
                    using (Stream s = e.Open()) sha = Sha(s);
                    if (sha != j.Shas[i]) throw new Exception("Файл починки повреждён: не совпала контрольная сумма " + j.Paths[i] + ". Скопируй файл заново.");
                    done += j.Sizes[i];
                    if (j.Total > 0) prog(0.4 * done / j.Total, "проверка файла починки");
                }
                log("Починка: контрольные суммы " + j.Paths.Count + " файлов совпали, модов " + j.Mods.Count + (j.Light ? ", убрать лишних " + j.Removes.Count : ""));

                Directory.CreateDirectory(LongPath.P(modsDir));
                Safety.GuardWrite(root, modsDir);
                if (!(j.Light ? ApplyLightFiles(z, j, root, rootFull, modsDir, log, prog, aborted) : ApplyWholeMods(z, j, root, rootFull, modsDir, log, prog, aborted))) return false;
            }
            try
            {
                string ap = System.IO.Path.Combine(root, @"GAMMA Coop\applied_repairs.txt");
                File.AppendAllText(ap, System.IO.Path.GetFileName(zipPath) + "\r\n", new UTF8Encoding(false));
            }
            catch (Exception) { }
            return true;
        }

        // kind repairFiles: only the listed files. The old file of the same path goes to backup, the new one is written (hash checked while writing),
        // the extras go to removed_extras. Never touches a whole mod folder.
        static bool ApplyLightFiles(ZipArchive z, RepairJob j, string root, string rootFull, string modsDir, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string coopDir = rootFull + @"\GAMMA Coop";
            string backupDir = Integrity.FreshDir(rootFull, "backup", "yyyyMMdd-HHmmss");
            string removedDir = j.Removes.Count > 0 ? Integrity.FreshDir(rootFull, "removed_extras", "yyyyMMdd-HHmm") : null;
            List<string> written = new List<string>(), made = new List<string>();
            List<string[]> moves = new List<string[]>();       // {from, to}
            HashSet<string> guarded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int replaced = 0, removed = 0;
            bool ok = false;
            try
            {
                long done = 0;
                for (int i = 0; i < j.Paths.Count; i++)
                {
                    if (aborted()) return false;
                    string mod = j.ModOf[i], rel = j.RelOf[i].Replace('/', '\\');
                    string modDir = modsDir + "\\" + mod, dest = modDir + "\\" + rel;
                    if (guarded.Add(mod)) Safety.GuardWrite(rootFull, modDir, false);
                    Integrity.GuardFile(modDir, dest);
                    if (File.Exists(LongPath.P(dest)))
                    {
                        string bd = backupDir + @"\GAMMA\mods\" + mod + "\\" + rel;
                        Integrity.MakeDirs(LongPath.Parent(bd), coopDir, made);
                        File.Move(LongPath.P(dest), LongPath.P(bd));
                        moves.Add(new string[] { dest, bd });
                        replaced++;
                    }
                    Integrity.MakeDirs(LongPath.Parent(dest), modsDir, made);
                    written.Add(dest);
                    WriteEntryLong(z.GetEntry(j.Paths[i]), dest, j.Shas[i]);
                    done += j.Sizes[i];
                    if (j.Total > 0) prog(0.4 + 0.58 * done / j.Total, "распаковка");
                }
                foreach (string[] rm in j.Removes)
                {
                    if (aborted()) return false;
                    string mod = rm[0], rel = rm[1].Replace('/', '\\');
                    string modDir = modsDir + "\\" + mod, src = modDir + "\\" + rel;
                    if (guarded.Add(mod)) Safety.GuardWrite(rootFull, modDir, false);
                    Integrity.GuardFile(modDir, src);
                    if (!File.Exists(LongPath.P(src))) { log("Лишнего файла уже нет: " + mod + "\\" + rel); continue; }
                    string to = removedDir + "\\" + mod + "\\" + rel;
                    Integrity.MakeDirs(LongPath.Parent(to), coopDir, made);
                    File.Move(LongPath.P(src), LongPath.P(to));
                    moves.Add(new string[] { src, to });
                    removed++;
                }
                ok = true;
            }
            finally
            {
                if (!ok)
                {
                    // new files out, old / extra files back, folders made by this run (empty by now) out
                    for (int i = written.Count - 1; i >= 0; i--)
                    {
                        try { File.Delete(LongPath.P(written[i])); } catch (Exception e) { log("Не удалось убрать недописанный файл " + written[i] + ": " + e.Message); }
                    }
                    for (int i = moves.Count - 1; i >= 0; i--)
                    {
                        try { File.Move(LongPath.P(moves[i][1]), LongPath.P(moves[i][0])); } catch (Exception e) { log("Не удалось вернуть " + moves[i][0] + ": " + e.Message); }
                    }
                    for (int i = made.Count - 1; i >= 0; i--)
                    {
                        try { Directory.Delete(LongPath.P(made[i]), false); } catch (Exception) { }
                    }
                    log("Починка остановлена: старые файлы возвращены");
                }
            }
            log("Починка: заменено файлов " + j.Paths.Count + ", убрано лишних файлов настроек " + removed + (replaced > 0 ? ", старые в " + backupDir : "") + (removed > 0 ? ", лишние в " + removedDir : ""));
            if (replaced > 0) TrimBackups(root, log);
            return true;
        }

        // kind repair: whole mod folders. The old folders go to backup (same machinery as Apply), the new ones are written file by file.
        static bool ApplyWholeMods(ZipArchive z, RepairJob j, string root, string rootFull, string modsDir, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string backupDir = Integrity.FreshDir(rootFull, "backup", "yyyyMMdd-HHmmss");
            int bDirs = 0, bFiles = 0;
            MoveLog = new List<string[]>();
            List<string> mine = new List<string>();     // mod folders this run moved away or created: only those are removed again on a failure
            List<string> made = new List<string>();
            HashSet<string> guarded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool ok = false;
            try
            {
                foreach (string m in j.Mods)
                {
                    string md = modsDir + "\\" + m;
                    if (Directory.Exists(LongPath.P(md))) BackupMove(root, backupDir, md, true, ref bDirs, ref bFiles);
                    mine.Add(m);
                }
                long done = 0;
                for (int i = 0; i < j.Paths.Count; i++)
                {
                    if (aborted()) return false;
                    string mod = j.ModOf[i];
                    string modDir = modsDir + "\\" + mod, dest = modDir + "\\" + j.RelOf[i].Replace('/', '\\');
                    if (guarded.Add(mod)) Safety.GuardWrite(rootFull, modDir, false);
                    Integrity.GuardFile(modDir, dest);
                    Integrity.MakeDirs(LongPath.Parent(dest), modsDir, made);
                    WriteEntryLong(z.GetEntry(j.Paths[i]), dest, j.Shas[i]);
                    done += j.Sizes[i];
                    if (j.Total > 0) prog(0.4 + 0.58 * done / j.Total, "распаковка");
                }
                ok = true;
            }
            finally
            {
                if (!ok)
                {
                    // half-written folders out, the old ones back
                    foreach (string m in mine)
                    {
                        string md = modsDir + "\\" + m;
                        try
                        {
                            Safety.GuardWrite(rootFull, md, false);
                            if (Directory.Exists(LongPath.P(md))) Directory.Delete(LongPath.P(md), true);
                        }
                        catch (Exception e) { log("Не удалось убрать недописанный мод " + m + ": " + e.Message); }
                    }
                    UndoMoves(log);
                    try { Integrity.PruneEmpty(backupDir); } catch (Exception) { }
                    log("Починка остановлена: старые моды возвращены");
                }
                MoveLog = null;
            }
            log("Починка: заменено модов " + j.Mods.Count + (bDirs > 0 ? ", старые в " + backupDir : ""));
            if (bDirs > 0) TrimBackups(root, log);
            return true;
        }

        // repair files found by Finder that were not applied yet
        public static bool RepairApplied(string root, string zipPath)
        {
            try
            {
                string ap = System.IO.Path.Combine(root, @"GAMMA Coop\applied_repairs.txt");
                if (!File.Exists(ap)) return false;
                string n = System.IO.Path.GetFileName(zipPath);
                foreach (string l in File.ReadAllLines(ap)) if (string.Equals(l.Trim(), n, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (Exception) { }
            return false;
        }
    }
}
