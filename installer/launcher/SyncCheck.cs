// Before playing: does this game match the build both players should be on? Read-only comparison of the enabled mods
// with the file list (files.manifest) inside a build zip. Used by the launcher (GAMMA Coop.exe) and by the hub; no namespace so it compiles into both.
//   friend = the build he last applied (root\GAMMA Coop\builds, the one named in installed.json)
//   host   = the build he last saved with [3] (root\GAMMA Coop\last_saved_build.txt)
// The newer of the two is the reference.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

public class SyncProblem
{
    public string Mod = "", Kind = "", Example = "";
}

public class SyncResult
{
    public string Role = "", ReferenceZip = "", ReferenceWhen = "", Profile = "", Error = "";
    public List<SyncProblem> Problems = new List<SyncProblem>();
    public int ModsChecked;
    public double Seconds;
    public bool NoReference;

    static string Plural(int n)
    {
        int a = n % 100, b = n % 10;
        if (a >= 11 && a <= 14) return "модов";
        if (b == 1) return "мод";
        if (b >= 2 && b <= 4) return "мода";
        return "модов";
    }

    // "3 мода: X (содержимое другое), Y (нет файла), Z (лишний мод)"
    public string Summary(int max)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append(Problems.Count).Append(' ').Append(Plural(Problems.Count)).Append(": ");
        for (int i = 0; i < Problems.Count && i < max; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(Problems[i].Mod).Append(" (").Append(Problems[i].Kind).Append(')');
        }
        if (Problems.Count > max) sb.Append(" и ещё ").Append(Problems.Count - max);
        return sb.ToString();
    }
}

public static class SyncCheck
{
    internal const string McmModName = "G.A.M.M.A. MCM values - Rename to keep your personal changes";   // same as Coop.McmModName
    internal const string CoopMcmMod = "GAMMA Coop - host MCM";                                          // same as Coop.CoopMcmMod
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };   // a real build's manifest.json is over 2 MB (the 2 MB default throws)

    // set by the launcher after it turned the long path support on (AppContext switches); the hub leaves it false
    public static bool LongPaths;
    // \\?\ + full path: folders over ~260 chars are invisible to a csc-built exe otherwise
    public static string Lp(string full) { return LongPaths && !full.StartsWith(@"\\") ? @"\\?\" + full : full; }

    public static string LastSavedFile(string root) { return Path.Combine(root, @"GAMMA Coop\last_saved_build.txt"); }

    // the hub calls this after [3] saved a build (and after [R] renamed the file). Never throws.
    public static void SetLastSaved(string root, string zipPath)
    {
        try
        {
            string f = LastSavedFile(root);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, zipPath, new UTF8Encoding(false));
        }
        catch (Exception) { }
    }

    class Ref
    {
        public string Zip = "", Role = "", BuildId = "", Profile = "";
        public DateTime When;   // UTC
        public bool Has;        // the zip has files.manifest
    }

    // never throws
    public static SyncResult Run(string root)
    {
        SyncResult r = new SyncResult();
        Stopwatch sw = Stopwatch.StartNew();
        try { RunInner(root, r); }
        catch (Exception e) { r.Error = e.Message; }
        r.Seconds = sw.Elapsed.TotalSeconds;
        return r;
    }

    static string Str(Dictionary<string, object> d, string key)
    {
        object o;
        return d != null && d.TryGetValue(key, out o) && o != null ? o.ToString() : "";
    }

    static Dictionary<string, object> ReadJsonText(string text)
    {
        return Json.DeserializeObject(text) as Dictionary<string, object>;
    }

    static string ReadEntry(ZipArchive z, string name)
    {
        ZipArchiveEntry e = z.GetEntry(name);
        if (e == null) return null;
        using (StreamReader r = new StreamReader(e.Open(), new UTF8Encoding(false), true)) return r.ReadToEnd();
    }

    static ZipArchive OpenZip(string path)
    {
        return new ZipArchive(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), ZipArchiveMode.Read);
    }

    static Ref Peek(string zip, string role)
    {
        try
        {
            using (ZipArchive z = OpenZip(zip))
            {
                Ref f = new Ref();
                f.Zip = zip; f.Role = role;
                f.Has = z.GetEntry("files.manifest") != null;
                string mj = ReadEntry(z, "manifest.json");
                Dictionary<string, object> d = mj == null ? null : ReadJsonText(mj);
                f.BuildId = Str(d, "buildId"); f.Profile = Str(d, "profile");
                DateTime t;
                if (!DateTime.TryParse(Str(d, "created"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t))
                    t = File.GetLastWriteTimeUtc(zip);
                f.When = t;
                return f;
            }
        }
        catch (Exception) { return null; }
    }

    static void RunInner(string root, SyncResult r)
    {
        string coop = Path.Combine(root, "GAMMA Coop");
        string gamma = Path.Combine(root, "GAMMA");

        // reference candidates
        Ref host = null, friend = null;
        string last = LastSavedFile(root);
        if (File.Exists(last))
        {
            string zp = File.ReadAllText(last, Encoding.UTF8).Trim();
            if (zp.Length > 0 && File.Exists(zp)) { host = Peek(zp, "host"); if (host != null && !host.Has) host = null; }
        }
        string builds = Path.Combine(coop, "builds");
        if (Directory.Exists(builds))
        {
            string inst = "";
            string ij = Path.Combine(coop, "installed.json");
            if (File.Exists(ij)) inst = Str(ReadJsonText(File.ReadAllText(ij, Encoding.UTF8)), "buildId");
            List<string> zips = new List<string>(Directory.GetFiles(builds, "*.zip"));
            zips.Sort(delegate (string a, string b) { return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)); });
            Ref fallback = null;
            foreach (string zp in zips)
            {
                Ref c = Peek(zp, "friend");
                if (c == null || !c.Has) continue;
                if (inst.Length > 0 && string.Equals(c.BuildId, inst, StringComparison.OrdinalIgnoreCase)) { friend = c; break; }
                if (fallback == null) fallback = c;
            }
            if (friend == null) friend = fallback;
        }
        Ref use = host == null ? friend : (friend == null ? host : (friend.When > host.When ? friend : host));
        if (use == null) { r.NoReference = true; return; }
        r.Role = use.Role; r.ReferenceZip = use.Zip;
        r.ReferenceWhen = use.When.ToLocalTime().ToString("dd.MM HH:mm", CultureInfo.InvariantCulture);

        // the host's file list
        List<string> mods = new List<string>();
        Dictionary<string, List<string[]>> files = new Dictionary<string, List<string[]>>();
        string text;
        using (ZipArchive z = OpenZip(use.Zip)) text = ReadEntry(z, "files.manifest");
        if (text == null) { r.NoReference = true; return; }
        List<string[]> cur = null;
        foreach (string raw in text.Split('\n'))
        {
            if (raw.Length < 2) continue;
            string[] p = raw.TrimEnd('\r').Split('\t');
            if (p[0] == "M" && p.Length >= 2) { cur = new List<string[]>(); mods.Add(p[1]); files[p[1]] = cur; }
            else if (p[0] == "F" && p.Length >= 4 && cur != null) cur.Add(new string[] { p[1], p[2], p[3] });
        }

        // the local profile
        string profile = null;
        if (use.Role == "friend")
        {
            try
            {
                string pf = Path.Combine(coop, "play_profile.txt");
                if (File.Exists(pf)) { string n = File.ReadAllText(pf, Encoding.UTF8).Trim(); if (ProfileExists(gamma, n)) profile = n; }
            }
            catch (Exception) { }
        }
        else if (ProfileExists(gamma, use.Profile)) profile = use.Profile;
        if (profile == null) profile = SelectedProfile(gamma);
        r.Profile = profile;
        string ml = Path.Combine(gamma, @"profiles\" + profile + @"\modlist.txt");
        if (!File.Exists(ml)) { r.Error = "нет modlist.txt профиля " + profile; return; }
        List<string> enabledList = new List<string>();
        HashSet<string> enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadAllLines(ml, Encoding.UTF8))
        {
            if (line.Length < 2 || line[0] != '+') continue;
            string n = line.Substring(1).TrimEnd();
            if (n.EndsWith("_separator", StringComparison.OrdinalIgnoreCase) || !enabled.Add(n)) continue;
            enabledList.Add(n);
        }

        // the comparison (same rules as Integrity.CheckManifest)
        string modsDir = Path.Combine(gamma, "mods");
        HashSet<string> inManifest = new HashSet<string>(mods, StringComparer.OrdinalIgnoreCase);
        foreach (string mod in mods)
        {
            if (!enabled.Contains(mod)) { Add(r, mod, "выключен", ""); continue; }
            r.ModsChecked++;
            string dir = Path.Combine(modsDir, mod);
            if (!Directory.Exists(dir)) { Add(r, mod, "нет папки", ""); continue; }
            DirectoryInfo di = new DirectoryInfo(Lp(Path.GetFullPath(dir)));
            string pre = di.FullName.TrimEnd('\\') + "\\";
            Dictionary<string, long> have = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (FileInfo fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    string rel = fi.FullName.Substring(pre.Length);
                    if (Noise(mod, rel)) continue;
                    have[rel.Replace('\\', '/')] = fi.Length;
                }
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (string[] f in files[mod])
            {
                long sz;
                if (!have.TryGetValue(f[2], out sz)) { Add(r, mod, "нет файла", f[2]); break; }
                if (f[1].Length > 0 && f[1] != "-")
                {
                    string h, raw;
                    try { h = Sha1Text(Lp(Path.GetFullPath(Path.Combine(dir, f[2].Replace('/', '\\')))), out raw); }
                    catch (IOException) { continue; }   // busy right now: not a proof of a broken file
                    if (h != f[1] && raw != f[1]) { Add(r, mod, "содержимое другое", f[2]); break; }
                }
                else
                {
                    long want;
                    long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out want);
                    if (sz != want) { Add(r, mod, "размер другой", f[2]); break; }
                }
            }
        }

        // enabled here, not in the host's list (the personal / coop MCM mods and mods without files do not count)
        foreach (string mod in enabledList)
        {
            if (inManifest.Contains(mod) || mod == McmModName || mod == CoopMcmMod) continue;
            string dir = Path.Combine(modsDir, mod);
            if (!Directory.Exists(dir) || !HasRealFile(dir, mod)) continue;
            Add(r, mod, "лишний мод", "");
        }
    }

    // the mods enabled in the player's own profile (play_profile.txt, else the selected one), separators left out; null + error text when there is no modlist
    internal static List<string> FriendEnabled(string root, out string profile, out string error)
    {
        string coop = Path.Combine(root, "GAMMA Coop"), gamma = Path.Combine(root, "GAMMA");
        profile = null; error = "";
        try
        {
            string pf = Path.Combine(coop, "play_profile.txt");
            if (File.Exists(pf)) { string n = File.ReadAllText(pf, Encoding.UTF8).Trim(); if (ProfileExists(gamma, n)) profile = n; }
        }
        catch (Exception) { }
        if (profile == null) profile = SelectedProfile(gamma);
        string ml = Path.Combine(gamma, @"profiles\" + profile + @"\modlist.txt");
        if (!File.Exists(ml)) { error = "нет modlist.txt профиля " + profile; return null; }
        List<string> list = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadAllLines(ml, Encoding.UTF8))
        {
            if (line.Length < 2 || line[0] != '+') continue;
            string n = line.Substring(1).TrimEnd();
            if (n.EndsWith("_separator", StringComparison.OrdinalIgnoreCase) || !seen.Add(n)) continue;
            list.Add(n);
        }
        return list;
    }

    static void Add(SyncResult r, string mod, string kind, string example)
    {
        SyncProblem p = new SyncProblem();
        p.Mod = mod; p.Kind = kind; p.Example = example;
        r.Problems.Add(p);
    }

    internal static bool HasRealFile(string dir, string mod)
    {
        try
        {
            DirectoryInfo di = new DirectoryInfo(Lp(Path.GetFullPath(dir)));
            string pre = di.FullName.TrimEnd('\\') + "\\";
            foreach (FileInfo fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
                if (!Noise(mod, fi.FullName.Substring(pre.Length))) return true;
        }
        catch (Exception) { }
        return false;
    }

    static bool ProfileExists(string gamma, string name)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
        return File.Exists(Path.Combine(gamma, @"profiles\" + name + @"\modlist.txt"));
    }

    // ModOrganizer.ini selected_profile=@ByteArray(name); G.A.M.M.A by default
    static string SelectedProfile(string gamma)
    {
        try
        {
            string ini = Path.Combine(gamma, "ModOrganizer.ini");
            if (File.Exists(ini))
                foreach (string line in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    if (!line.StartsWith("selected_profile=", StringComparison.OrdinalIgnoreCase)) continue;
                    string v = line.Substring(17).Trim();
                    if (v.StartsWith("@ByteArray(") && v.EndsWith(")")) v = v.Substring(11, v.Length - 12);
                    if (v.Length > 0) return v;
                }
        }
        catch (Exception) { }
        return "G.A.M.M.A";
    }

    // files MO2 or the mod itself rewrites: they legitimately differ between two PCs (same as Integrity.Noise)
    internal static bool Noise(string mod, string rel)
    {
        string low = rel.ToLowerInvariant();
        if (low == "meta.ini" || low.EndsWith(".bak") || low.EndsWith(".mohidden") || low.EndsWith(".log")) return true;
        return mod == "Discord RPC" && Path.GetFileName(low) == "rpc.py";
    }

    static string Hex(byte[] b)
    {
        StringBuilder sb = new StringBuilder();
        foreach (byte x in b) sb.Append(x.ToString("x2"));
        return sb.ToString();
    }

    // SHA-1 of the text with CRLF read as LF, and of the raw bytes (builds made before 0.96 hold raw hashes)
    static string Sha1Text(string file, out string raw)
    {
        byte[] b;
        using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536))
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
}
