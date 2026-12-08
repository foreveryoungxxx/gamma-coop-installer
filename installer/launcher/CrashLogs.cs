// Saves the game's crash dumps and logs before the next start overwrites them.
// Used by the launcher (GAMMA Coop.exe) and by the hub; no namespace so it compiles into both.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

public static class CrashLogs
{
    const string TimeFmt = "yyyy-MM-dd_HH-mm-ss";

    static string LogsDir(string root) { return Path.Combine(root, @"ANOMALY\appdata\logs"); }
    static string StoreDir(string root) { return Path.Combine(root, @"GAMMA Coop\crash_logs"); }

    // Saves every crash that is not saved yet. Never throws; returns how many crashes were saved.
    public static int Collect(string root, out string lastFolder)
    {
        lastFolder = "";
        try { return CollectInner(root, ref lastFolder); }
        catch (Exception) { return 0; }
    }

    static int CollectInner(string root, ref string lastFolder)
    {
        string logs = LogsDir(root);
        if (!Directory.Exists(logs)) return 0;
        string store = StoreDir(root);
        string seenFile = Path.Combine(store, "seen.txt");
        HashSet<string> seen = new HashSet<string>();
        if (File.Exists(seenFile)) foreach (string s in File.ReadAllLines(seenFile)) if (s.Trim().Length > 0) seen.Add(s.Trim());
        List<string> add = new List<string>();
        int count = 0;

        FileInfo log = null;
        foreach (string f in Directory.GetFiles(logs, "xray_*.log"))
        {
            FileInfo fi = new FileInfo(f);
            if (log == null || fi.LastWriteTime > log.LastWriteTime) log = fi;
        }
        string logKey = log == null ? null : log.Name + "|" + log.Length + "|" + log.LastWriteTime.Ticks;
        bool logCopied = false;

        List<FileInfo> dumps = new List<FileInfo>();
        foreach (string f in Directory.GetFiles(logs, "*.mdmp")) dumps.Add(new FileInfo(f));
        dumps.Sort(delegate (FileInfo a, FileInfo b) { return a.LastWriteTime.CompareTo(b.LastWriteTime); });

        foreach (FileInfo d in dumps)
        {
            string key = d.Name + "|" + d.Length;
            if (seen.Contains(key)) continue;
            bool withLog = log != null && Math.Abs((log.LastWriteTime - d.LastWriteTime).TotalMinutes) <= 3;
            string dir = NewFolder(store, d.LastWriteTime);
            CopyShared(d.FullName, Path.Combine(dir, d.Name));
            string logText = null;
            if (withLog)
            {
                CopyShared(log.FullName, Path.Combine(dir, log.Name));
                logText = ReadText(log.FullName);
                logCopied = true;
            }
            WriteInfo(root, dir, d.LastWriteTime, d.FullName, logText, withLog);
            add.Add(key); seen.Add(key); count++; lastFolder = dir;
        }
        if (logCopied && logKey != null) { add.Add(logKey); seen.Add(logKey); }

        if (log != null && !seen.Contains(logKey))
        {
            string text = ReadText(log.FullName);
            if (text.IndexOf("FATAL ERROR", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string dir = NewFolder(store, log.LastWriteTime);
                CopyShared(log.FullName, Path.Combine(dir, log.Name));
                WriteInfo(root, dir, log.LastWriteTime, null, text, true);
                add.Add(logKey); seen.Add(logKey); count++; lastFolder = dir;
            }
        }

        if (add.Count > 0)
        {
            Directory.CreateDirectory(store);
            File.AppendAllText(seenFile, string.Join("\r\n", add.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        return count;
    }

    // saved crashes, newest first: { folder, "29.11 01:40", short cause }
    public static List<string[]> List(string root)
    {
        List<string[]> res = new List<string[]>();
        try
        {
            string store = StoreDir(root);
            if (!Directory.Exists(store)) return res;
            List<KeyValuePair<DateTime, string[]>> tmp = new List<KeyValuePair<DateTime, string[]>>();
            foreach (string dir in Directory.GetDirectories(store))
            {
                string info = Path.Combine(dir, "info.txt");
                string cause = "";
                DateTime t = Directory.GetCreationTime(dir);
                string name = Path.GetFileName(dir);
                DateTime pt;
                if (name.Length >= 19 && DateTime.TryParseExact(name.Substring(0, 19), TimeFmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out pt)) t = pt;
                string when = t.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture);
                if (File.Exists(info))
                    foreach (string line in File.ReadAllLines(info, Encoding.UTF8))
                        if (line.StartsWith("cause=")) cause = line.Substring(6);
                tmp.Add(new KeyValuePair<DateTime, string[]>(t, new string[] { dir, when, cause }));
            }
            tmp.Sort(delegate (KeyValuePair<DateTime, string[]> a, KeyValuePair<DateTime, string[]> b)
            {
                int c = b.Key.CompareTo(a.Key);
                return c != 0 ? c : string.Compare(b.Value[0], a.Value[0], StringComparison.Ordinal);
            });
            foreach (KeyValuePair<DateTime, string[]> kv in tmp) res.Add(kv.Value);
        }
        catch (Exception) { }
        return res;
    }

    static string NewFolder(string store, DateTime t)
    {
        string baseDir = Path.Combine(store, t.ToString(TimeFmt, CultureInfo.InvariantCulture));
        string dir = baseDir;
        for (int i = 2; Directory.Exists(dir); i++) dir = baseDir + "_" + i;
        Directory.CreateDirectory(dir);
        return dir;
    }

    // the game may still hold the file open: read-share it, copy by hand
    static void CopyShared(string from, string to)
    {
        using (FileStream a = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (FileStream b = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.Read))
            a.CopyTo(b);
        try { File.SetLastWriteTime(to, File.GetLastWriteTime(from)); } catch (Exception) { }
    }

    static string ReadText(string f)
    {
        using (FileStream a = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (StreamReader r = new StreamReader(a, new UTF8Encoding(false)))
            return r.ReadToEnd();
    }

    // ------------------------------------------------------------ info.txt
    static void WriteInfo(string root, string dir, DateTime when, string dumpFile, string logText, bool logSaved)
    {
        List<string> o = new List<string>();
        string cause = "";
        o.Add("Вылет игры G.A.M.M.A. Coop");
        o.Add("Время вылета: " + when.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture));
        string exeName = null;
        string dumpLine = null;

        if (dumpFile != null)
        {
            string code, mod;
            if (ParseDump(dumpFile, out code, out mod))
            {
                string plain = code == "0xC0000005" ? "обращение к неверной памяти (типичный вылет движка)"
                    : code == "0xC0000374" ? "повреждение памяти (heap)" : "код " + code;
                dumpLine = "Ошибка в дампе: " + code + " — " + plain + (mod.Length > 0 ? ", место: " + mod : "");
                cause = "движок: " + (mod.Length > 0 ? mod : plain);
                int plus = mod.IndexOf('+');
                if (plus > 0 && mod.StartsWith("Anomaly", StringComparison.OrdinalIgnoreCase)) exeName = mod.Substring(0, plus);
            }
            else
            {
                dumpLine = "Ошибка в дампе: не удалось прочитать дамп";
                cause = "движок: не удалось прочитать дамп";
            }
        }

        // game exe and its date
        string bin = Path.Combine(root, @"ANOMALY\bin");
        string exe = null;
        try
        {
            if (exeName != null && File.Exists(Path.Combine(bin, exeName))) exe = Path.Combine(bin, exeName);
            else if (File.Exists(Path.Combine(bin, "AnomalyDX11AVX.exe"))) exe = Path.Combine(bin, "AnomalyDX11AVX.exe");
            else if (Directory.Exists(bin)) { string[] fs = Directory.GetFiles(bin, "AnomalyDX*.exe"); Array.Sort(fs); if (fs.Length > 0) exe = fs[0]; }
        }
        catch (Exception) { }
        o.Add("Игра: " + (exe != null ? Path.GetFileName(exe) + ", файл от " + File.GetLastWriteTime(exe).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : "exe не найден"));

        string prof = ActiveProfile(root);
        if (prof.Length > 0) o.Add("Профиль MO2: " + prof);
        string build = BuildId(root);
        if (build.Length > 0) o.Add("Последняя применённая сборка (id): " + build);
        o.Add("Пользователь Windows: " + Environment.UserName);
        if (dumpLine != null) o.Add(dumpLine);

        if (logText != null)
        {
            string[] lines = logText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int at = -1;
            for (int i = 0; i < lines.Length; i++) if (lines[i].IndexOf("FATAL ERROR", StringComparison.OrdinalIgnoreCase) >= 0) { at = i; break; }
            List<string> block = new List<string>();
            if (at >= 0)
            {
                string fatal = null;
                for (int i = at; i < lines.Length && block.Count < 40; i++) block.Add(lines[i].TrimEnd());
                for (int i = at + 1; i < lines.Length; i++) if (lines[i].Trim().Length > 0) { fatal = lines[i].Trim(); break; }
                if (fatal == null) fatal = "FATAL ERROR";
                if (dumpFile == null) cause = "скрипт: " + (fatal.Length > 70 ? fatal.Substring(0, 70) : fatal);
                o.Add("");
                o.Add("Из лога, начиная с FATAL ERROR:");
            }
            else
            {
                Regex skip = new Regex(@"RM_Dump|^\*\s+[\d.]*\s*:");
                for (int i = lines.Length - 1; i >= 0 && block.Count < 30; i--)
                    if (lines[i].Trim().Length > 0 && !skip.IsMatch(lines[i])) block.Insert(0, lines[i].TrimEnd());
                o.Add("");
                o.Add("Последние строки лога (FATAL ERROR в логе нет):");
            }
            o.AddRange(block);
        }
        else if (!logSaved)
        {
            o.Add("");
            o.Add("Лог этой игры уже перезаписан (игра запускалась после вылета)");
        }
        if (cause.Length == 0) cause = "причина не определена";
        o.Add("");
        o.Add("when=" + when.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture));
        o.Add("cause=" + cause);
        File.WriteAllText(Path.Combine(dir, "info.txt"), string.Join("\r\n", o.ToArray()) + "\r\n", new UTF8Encoding(true));
    }

    static string ActiveProfile(string root)
    {
        try
        {
            string ini = Path.Combine(root, @"GAMMA\ModOrganizer.ini");
            if (!File.Exists(ini)) return "";
            foreach (string line in File.ReadAllLines(ini, Encoding.UTF8))
            {
                if (!line.StartsWith("selected_profile=", StringComparison.OrdinalIgnoreCase)) continue;
                string v = line.Substring(17).Trim();
                if (v.StartsWith("@ByteArray(") && v.EndsWith(")")) v = v.Substring(11, v.Length - 12);
                return v;
            }
        }
        catch (Exception) { }
        return "";
    }

    // GAMMA Coop\installed.json is plain JSON with a "buildId" field; read it without the hub classes
    static string BuildId(string root)
    {
        try
        {
            string f = Path.Combine(root, @"GAMMA Coop\installed.json");
            if (!File.Exists(f)) return "";
            Match m = Regex.Match(File.ReadAllText(f, Encoding.UTF8), "\"buildId\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : "";
        }
        catch (Exception) { return ""; }
    }

    // ------------------------------------------------------------ minidump
    // stream 4 = ModuleList, stream 6 = Exception. false when the file is not a readable minidump with an exception.
    static bool ParseDump(string file, out string code, out string where)
    {
        code = ""; where = "";
        try
        {
            byte[] b;
            using (FileStream a = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                b = new byte[a.Length];
                int n = 0;
                while (n < b.Length) { int r = a.Read(b, n, b.Length - n); if (r <= 0) break; n += r; }
            }
            if (b.Length < 32 || b[0] != 'M' || b[1] != 'D' || b[2] != 'M' || b[3] != 'P') return false;
            uint streams = BitConverter.ToUInt32(b, 8), dir = BitConverter.ToUInt32(b, 12);
            long modRva = -1, excRva = -1;
            for (uint i = 0; i < streams && i < 64; i++)
            {
                int o = (int)(dir + i * 12);
                uint type = BitConverter.ToUInt32(b, o), rva = BitConverter.ToUInt32(b, o + 8);
                if (type == 4) modRva = rva; else if (type == 6) excRva = rva;
            }
            if (excRva < 0) return false;
            int e = (int)excRva + 8;
            uint c = BitConverter.ToUInt32(b, e);
            ulong addr = BitConverter.ToUInt64(b, e + 16);
            code = "0x" + c.ToString("X8");
            if (modRva >= 0)
            {
                uint cnt = BitConverter.ToUInt32(b, (int)modRva);
                for (uint i = 0; i < cnt; i++)
                {
                    int m = (int)modRva + 4 + (int)i * 108;
                    ulong mb = BitConverter.ToUInt64(b, m);
                    uint size = BitConverter.ToUInt32(b, m + 8), nr = BitConverter.ToUInt32(b, m + 20);
                    if (addr < mb || addr >= mb + size) continue;
                    uint len = BitConverter.ToUInt32(b, (int)nr);
                    string name = Path.GetFileName(Encoding.Unicode.GetString(b, (int)nr + 4, (int)len));
                    where = name + "+0x" + (addr - mb).ToString("X");
                    break;
                }
            }
            return true;
        }
        catch (Exception) { return false; }
    }
}
