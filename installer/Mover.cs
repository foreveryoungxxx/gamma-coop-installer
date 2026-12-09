using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace GammaCoop
{
    class MoveLine
    {
        public string Tone, Text;     // ok | warn | bad
        public MoveLine(string tone, string text) { Tone = tone; Text = text; }
    }

    class TreeStats
    {
        public long Bytes;
        public int Files, Dirs, Reparse, Unreadable, MaxRel;
        public string Longest = "";
    }

    class MovePlan
    {
        public string From = "", To = "", Mode = "rename";   // rename = same drive, copy = other drive
        public bool SameDrive, CanGo;
        public long Bytes;
        public int Files;
        public List<MoveLine> Lines = new List<MoveLine>();
        public List<string> Shortcuts = new List<string>();
    }

    class MoveJournal
    {
        public string From = "", To = "", Mode = "rename", State = "planned", TempApp = "", Created = "", Updated = "", Note = "", DoneAt = "";
        public int Pid;
        public bool TargetWasEmpty = true;
    }

    class MoveReport
    {
        public string Error = "", Mode = "";
        public bool OldDeleted;
        public List<string> FixedFiles = new List<string>(), FixedLinks = new List<string>(), Warnings = new List<string>();
    }

    // an expected stop (the text is for the user); the journal already says where it stopped
    class MoveStop : Exception
    {
        public MoveStop(string text) : base(text) { }
    }

    // moving the whole game folder: check, plan, run (rename on the same drive, robocopy + verify + delete on another), fix the paths left behind.
    // No UI here; the journal (move.json) lets a crash / power cut at any moment be continued. Never deletes the source before a successful verify.
    static class Mover
    {
        public static string JournalPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GAMMA Coop\move.json");
        public static Action<string> Log = delegate (string s) { };
        public static int RetryDelayMs = 2000;
        public static bool ForceCopy;                                     // tests: copy mode on the same drive
        public static Func<string, List<string>> Running = RunningFrom;   // tests replace the probes
        public static Func<string, List<string[]>> Probe = ProbeProcs;    // { pid, exe path, command line }; tests give a fake list
        public static Action<int> Kill = KillPid;                         // tests: no real kill
        public static Func<bool> LongPaths = LongPathsOn;
        public static Func<string, long> FreeSpace = FreeOn;
        public static Func<List<string>> Desktops = DefaultDesktops;
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        static volatile Process cur;                                      // the robocopy / rd we started

        // ------------------------------------------------------------ small helpers
        public static string Norm(string p)
        {
            try { return Path.GetFullPath((p ?? "").Trim()).TrimEnd('\\'); }
            catch (Exception) { return null; }
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        public static bool Under(string child, string parent) { return child.StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
        static string GbR(double bytes) { return (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ','); }

        static long FreeOn(string path)
        {
            try { return new DriveInfo(path.Substring(0, 1)).AvailableFreeSpace; }
            catch (Exception) { return -1; }
        }

        static bool LongPathsOn()
        {
            try
            {
                object o = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 0);
                return o != null && Convert.ToInt32(o, CultureInfo.InvariantCulture) == 1;
            }
            catch (Exception) { return false; }
        }

        static List<string> DefaultDesktops()
        {
            List<string> l = new List<string>();
            try { l.Add(Finder.DesktopDir()); } catch (Exception) { }
            try { string c = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory); if (!string.IsNullOrEmpty(c)) l.Add(c); } catch (Exception) { }
            return l;
        }

        // ------------------------------------------------------------ the tree walk that does not care about the 260 character limit
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attr;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Res0, Res1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string name, int level, out FindData data, int op, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool FindNextFileW(IntPtr h, out FindData data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        public static string Lp(string p) { return p.StartsWith(@"\\?\", StringComparison.Ordinal) ? p : @"\\?\" + p; }

        // bytes, files and the longest relative path of a tree; junctions / symlinks are counted apart and not entered
        public static TreeStats Scan(string dir, Func<bool> cancel, Action<TreeStats> tick)
        {
            TreeStats s = new TreeStats();
            Walk(Lp(dir.TrimEnd('\\')), "", s, cancel, tick);
            return s;
        }

        static void Walk(string dirLp, string rel, TreeStats s, Func<bool> cancel, Action<TreeStats> tick)
        {
            if (cancel != null && cancel()) return;
            FindData fd;
            IntPtr h = FindFirstFileExW(dirLp + "\\*", 1, out fd, 0, IntPtr.Zero, 2);
            if (h == new IntPtr(-1)) { if (rel.Length > 0) s.Unreadable++; return; }
            try
            {
                do
                {
                    string n = fd.Name;
                    if (n == "." || n == "..") continue;
                    string r = rel.Length == 0 ? n : rel + "\\" + n;
                    if (r.Length > s.MaxRel) { s.MaxRel = r.Length; s.Longest = r; }
                    if ((fd.Attr & 0x400) != 0) { s.Reparse++; continue; }
                    if ((fd.Attr & 0x10) != 0) { s.Dirs++; Walk(dirLp + "\\" + n, r, s, cancel, tick); }
                    else
                    {
                        s.Files++;
                        s.Bytes += ((long)fd.SizeHigh << 32) | fd.SizeLow;
                        if (tick != null && s.Files % 4000 == 0) tick(s);
                    }
                } while (FindNextFileW(h, out fd));
            }
            finally { FindClose(h); }
        }

        // programs whose exe lies inside the folder, as "name (full path)"; our own "GAMMA Coop.exe --net" daemon is not one of them
        public static List<string> RunningFrom(string root)
        {
            List<string> names = new List<string>();
            foreach (string[] pr in Probe(root))
            {
                if (IsDaemon(root, pr)) continue;
                string nm = Path.GetFileName(pr[1]) + " (" + pr[1] + ")";
                if (!names.Contains(nm)) names.Add(nm);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        // pr = { pid, exe path, command line }: exactly <root>\GAMMA Coop.exe started with --net
        static bool IsDaemon(string root, string[] pr)
        {
            return string.Equals(pr[1], Path.Combine(root.TrimEnd('\\'), "GAMMA Coop.exe"), StringComparison.OrdinalIgnoreCase)
                && pr[2].IndexOf("--net", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // before a move: stop our own --net daemon of this folder (nothing else), wait up to 5 s; returns how many were stopped
        public static int StopDaemon(string root)
        {
            int n = 0;
            try
            {
                foreach (string[] pr in Probe(root))
                {
                    if (!IsDaemon(root, pr)) continue;
                    int pid;
                    if (!int.TryParse(pr[0], out pid)) continue;
                    // the pid may have been reused since the list was made: look again right before the kill
                    bool still = false;
                    foreach (string[] p2 in Probe(root)) if (p2[0] == pr[0] && IsDaemon(root, p2)) still = true;
                    if (!still) continue;
                    Log("Останавливаю сетевой помощник лаунчера (pid " + pid + ") перед переездом");
                    Kill(pid); n++;
                }
                for (int i = 0; n > 0 && i < 50; i++)
                {
                    bool any = false;
                    foreach (string[] pr in Probe(root)) if (IsDaemon(root, pr)) any = true;
                    if (!any) break;
                    Thread.Sleep(100);
                }
            }
            catch (Exception e) { Log("Не удалось остановить сетевой помощник: " + e.Message); }
            return n;
        }

        static void KillPid(int pid)
        {
            using (Process p = Process.GetProcessById(pid)) p.Kill();
        }

        // { pid, exe path, command line } of every process whose exe is inside the folder (QueryFullProcessImageName works for 32/64-bit alike).
        // The command line (WMI) is read only for GAMMA Coop.exe, the others get ""
        static List<string[]> ProbeProcs(string root)
        {
            List<string[]> res = new List<string[]>();
            string pre = root.TrimEnd('\\') + "\\";
            int me = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me) continue;
                    IntPtr h = OpenProcess(0x1000, false, p.Id);
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        StringBuilder sb = new StringBuilder(2048);
                        int n = sb.Capacity;
                        if (QueryFullProcessImageNameW(h, 0, sb, ref n))
                        {
                            string path = sb.ToString();
                            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
                            if (path.StartsWith(pre, StringComparison.OrdinalIgnoreCase))
                                res.Add(new string[] { p.Id.ToString(), path, string.Equals(Path.GetFileName(path), "GAMMA Coop.exe", StringComparison.OrdinalIgnoreCase) ? CmdLine(p.Id) : "" });
                        }
                    }
                    finally { CloseHandle(h); }
                }
                catch (Exception) { }
                finally { p.Dispose(); }
            }
            return res;
        }

        static string CmdLine(int pid)
        {
            try
            {
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pid))
                    foreach (System.Management.ManagementBaseObject o in s.Get()) return (string)o["CommandLine"] ?? "";
            }
            catch (Exception) { }
            return "";
        }

        // ------------------------------------------------------------ the check (read only)
        public static MovePlan Check(string fromIn, string toIn, string appDir, Func<string, string, string> pathCheck, Func<bool> cancel, Action<string> progress)
        {
            MovePlan p = new MovePlan();
            string from = Norm(fromIn), to = Norm(toIn);
            p.From = from ?? (fromIn ?? ""); p.To = to ?? (toIn ?? "");
            List<MoveLine> bad = new List<MoveLine>(), warn = new List<MoveLine>(), ok = new List<MoveLine>();
            bool fromOk = from != null && Directory.Exists(from);
            if (!fromOk) bad.Add(new MoveLine("bad", "Папка с игрой не найдена: " + p.From));
            if (to == null || to.Length < 4) bad.Add(new MoveLine("bad", "Новая папка не указана или это не путь вроде D:\\GAMES\\STALKER_GAMMA"));
            if (fromOk && to != null && to.Length >= 4)
            {
                bool same = from.Length > 1 && to.Length > 1 && from[1] == ':' && to[1] == ':' && char.ToUpperInvariant(from[0]) == char.ToUpperInvariant(to[0]);
                p.SameDrive = same;
                p.Mode = same && !ForceCopy ? "rename" : "copy";

                // programs that run from the folder keep their files open
                List<string> run = Running(from);
                if (run.Count > 0) bad.Add(new MoveLine("bad", "Закрой программы, запущенные из папки игры: " + string.Join(", ", run.ToArray())));

                // where to
                bool geometry = true;
                if (Same(from, to)) { bad.Add(new MoveLine("bad", "Новая папка — та же, где игра лежит сейчас")); geometry = false; }
                else if (Under(to, from)) { bad.Add(new MoveLine("bad", "Новая папка лежит внутри текущей папки игры — так нельзя")); geometry = false; }
                else if (Under(from, to)) { bad.Add(new MoveLine("bad", "Текущая папка игры лежит внутри новой — так нельзя")); geometry = false; }
                if (geometry)
                {
                    if (File.Exists(to)) bad.Add(new MoveLine("bad", "Новый путь — это файл, а не папка"));
                    else if (Directory.Exists(to))
                    {
                        bool any = false;
                        try { foreach (string e in Directory.EnumerateFileSystemEntries(to)) { any = true; break; } } catch (Exception) { any = true; }
                        if (any) bad.Add(new MoveLine("bad", "Новая папка уже есть и в ней лежат файлы — нужна пустая или ещё не существующая"));
                    }
                    string pc = pathCheck == null ? null : pathCheck(to, appDir);
                    if (pc != null) bad.Add(new MoveLine("bad", pc));
                }

                // size, long paths
                TreeStats s = Scan(from, cancel, delegate (TreeStats t) { if (progress != null) progress("Считаю файлы… " + t.Files); });
                p.Bytes = s.Bytes; p.Files = s.Files;
                ok.Add(new MoveLine("ok", "В папке " + GbR(s.Bytes) + " ГБ, файлов: " + s.Files));
                if (s.Unreadable > 0) warn.Add(new MoveLine("warn", "Не смог прочитать папок: " + s.Unreadable + " (нет доступа) — их содержимое не посчитано"));
                int oldLen = from.Length + 1 + s.MaxRel, newLen = to.Length + 1 + s.MaxRel;
                if (newLen > 259 && !LongPaths())
                {
                    if (oldLen <= 259) bad.Add(new MoveLine("bad", "Часть файлов получит слишком длинный путь (до " + newLen + " знаков, а Windows без длинных путей держит 259) — выбери путь покороче, например D:\\GAMES\\STALKER_GAMMA"));
                    else if (newLen > oldLen) warn.Add(new MoveLine("warn", "Часть путей и сейчас длиннее 259 знаков, после переезда станут ещё длиннее (до " + newLen + ")"));
                }

                // by mode
                if (p.Mode == "rename") ok.Add(new MoveLine("ok", "Тот же диск — переезд мгновенный (переименование папки)"));
                else
                {
                    int mins = Math.Max(1, (int)Math.Ceiling(s.Bytes / (150.0 * 1048576) / 60));
                    warn.Add(new MoveLine("warn", "Другой диск — копирование ~" + GbR(s.Bytes) + " ГБ, примерно " + mins + " мин; старая папка удалится только после проверки копии"));
                    long free = FreeSpace(to), need = s.Bytes + 2L * 1073741824;
                    if (free < 0) bad.Add(new MoveLine("bad", "Не получилось узнать свободное место на диске " + to.Substring(0, 2)));
                    else if (free < need) bad.Add(new MoveLine("bad", "На диске " + to.Substring(0, 2) + " свободно " + GbR(free) + " ГБ, а нужно " + GbR(need) + " ГБ (игра " + GbR(s.Bytes) + " ГБ + 2 ГБ запаса)"));
                    if (s.Reparse > 0) bad.Add(new MoveLine("bad", "В папке есть ярлыки-перенаправления (junction, " + s.Reparse + " шт.) — при копировании на другой диск они потеряются. На тот же диск такая папка переезжает целиком."));
                }
                if (Directory.Exists(Path.Combine(from, ".stfolder"))) warn.Add(new MoveLine("warn", "Папку синхронизирует Syncthing — после переезда поменяй путь в Syncthing"));
                try { p.Shortcuts = FixShortcuts(Desktops(), from, to, null, false); } catch (Exception) { }
                if (p.Shortcuts.Count > 0) ok.Add(new MoveLine("ok", "Ярлыки, которые обновлю: " + string.Join(", ", p.Shortcuts.ToArray())));
                ok.Add(new MoveLine("ok", "Пути в ModOrganizer.ini и файлах GAMMA Coop поправлю сам; исключения Defender предложу обновить в конце"));
            }
            p.Lines.AddRange(bad); p.Lines.AddRange(warn); p.Lines.AddRange(ok);
            p.CanGo = bad.Count == 0;
            return p;
        }

        // ------------------------------------------------------------ the journal
        public static MoveJournal Load()
        {
            try
            {
                if (!File.Exists(JournalPath)) return null;
                Dictionary<string, object> d = Js.DeserializeObject(File.ReadAllText(JournalPath, Encoding.UTF8)) as Dictionary<string, object>;
                if (d == null) return null;
                MoveJournal j = new MoveJournal();
                j.From = Str(d, "from"); j.To = Str(d, "to"); j.Mode = Str(d, "mode"); j.State = Str(d, "state"); j.TempApp = Str(d, "tempApp");
                j.Created = Str(d, "created"); j.Updated = Str(d, "updated"); j.Note = Str(d, "note"); j.DoneAt = Str(d, "doneAt");
                int pid; int.TryParse(Str(d, "pid"), out pid); j.Pid = pid;
                object o; j.TargetWasEmpty = d.TryGetValue("targetWasEmpty", out o) && o is bool && (bool)o;   // a damaged journal never lets us delete the target
                if (j.From.Length == 0 || j.To.Length == 0 || j.State.Length == 0) return null;
                if (j.Mode != "copy") j.Mode = "rename";
                return j;
            }
            catch (Exception) { return null; }
        }

        static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? o.ToString() : ""; }

        public static void Save(MoveJournal j)
        {
            if (j.Created.Length == 0) j.Created = DateTime.Now.ToString("s");
            j.Updated = DateTime.Now.ToString("s");
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["from"] = j.From; d["to"] = j.To; d["mode"] = j.Mode; d["state"] = j.State; d["pid"] = j.Pid; d["tempApp"] = j.TempApp;
            d["targetWasEmpty"] = j.TargetWasEmpty; d["created"] = j.Created; d["updated"] = j.Updated; d["note"] = j.Note;
            if (j.DoneAt.Length > 0) d["doneAt"] = j.DoneAt;
            Directory.CreateDirectory(Path.GetDirectoryName(JournalPath));
            string tmp = JournalPath + ".tmp";
            File.WriteAllText(tmp, Js.Serialize(d), new UTF8Encoding(false));
            if (File.Exists(JournalPath)) File.Replace(tmp, JournalPath, null);
            else File.Move(tmp, JournalPath);
        }

        public static void DeleteJournal()
        {
            try { if (File.Exists(JournalPath)) File.Delete(JournalPath); } catch (Exception) { }
        }

        static void SetState(MoveJournal j, string state, string note)
        {
            j.State = state; j.Note = note ?? "";
            Save(j);
            Log("Переезд: состояние " + state + (note != null && note.Length > 0 ? " (" + note + ")" : ""));
        }

        static MoveStop Stop(MoveJournal j, string state, string text)
        {
            try { SetState(j, state, text); } catch (Exception) { }
            return new MoveStop(text);
        }

        // ------------------------------------------------------------ the run
        public static void Abort()
        {
            Process p = cur;
            if (p != null) { try { if (!p.HasExited) p.Kill(); } catch (Exception) { } }
        }

        // continues from wherever the journal says; safe to call again after any stop
        public static MoveReport Run(MoveJournal j, string appDir, Action<double, string> prog, Func<bool> cancel)
        {
            MoveReport r = new MoveReport();
            r.Mode = j.Mode;
            try { if (j.State != "done" && j.From != null) StopDaemon(Norm(j.From) ?? j.From); }
            catch (Exception) { }
            try { Execute(j, appDir, prog, cancel, r); }
            catch (MoveStop e) { r.Error = e.Message; }
            catch (Exception e)
            {
                r.Error = "Переезд остановился: " + e.Message;
                Log("Переезд: ошибка " + e);
                try { SetState(j, "failed", e.Message); } catch (Exception) { }
            }
            return r;
        }

        static bool HasEntries(string dir)
        {
            try { foreach (string e in Directory.EnumerateFileSystemEntries(dir)) return true; }
            catch (Exception) { return true; }
            return false;
        }

        static void Execute(MoveJournal j, string appDir, Action<double, string> prog, Func<bool> cancel, MoveReport r)
        {
            string from = Norm(j.From), to = Norm(j.To);
            if (from == null || to == null || from.Length < 4 || to.Length < 4) throw new MoveStop("Журнал переезда повреждён (пути не читаются)");
            if (j.State == "done") return;
            string app = appDir == null ? null : Norm(appDir);
            if (app != null && Directory.Exists(from) && (Same(app, from) || Under(app, from))) throw new MoveStop("Установщик запущен из папки, которая переезжает. Запусти его заново и повтори");
            bool fromHere = Directory.Exists(from), toHere = Directory.Exists(to);
            if (!fromHere && !toHere) throw new MoveStop("Не нашёл ни старую, ни новую папку игры: " + from + " / " + to + ". Посмотри, не переименовал ли их кто-то");
            string st = j.State;
            if (fromHere)
            {
                if (st == "deleting-old")
                {
                    prog(0.9, "Проверяю копию ещё раз перед удалением старой папки…");
                    if (Verify(from, to, cancel) != null) st = "copying";   // never delete on trust
                }
                if (st == "fixing") r.Warnings.Add("Старая папка осталась на месте: " + from);
                else if (j.Mode == "rename" && (st == "planned" || st == "renaming" || st == "failed")) DoRename(j, from, to, prog);
                else if (j.Mode == "rename") throw new MoveStop("Журнал переезда не сходится с папками — реши сам, какая из них нужна: " + from + " / " + to);
                else DoCopy(j, from, to, prog, cancel, r, st == "deleting-old");
            }
            // the game is on the new place now (or was already): fix what still points to the old one
            SetState(j, "fixing", "");
            prog(0.97, "Правлю пути…");
            Fix(from, to, appDir, r);
            j.DoneAt = DateTime.Now.ToString("s");
            SetState(j, "done", "");
            prog(1.0, "Готово");
        }

        static void DoRename(MoveJournal j, string from, string to, Action<double, string> prog)
        {
            prog(0.3, "Переименовываю папку…");
            string parent = Path.GetDirectoryName(to);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
            if (Directory.Exists(to))
            {
                if (HasEntries(to)) throw Stop(j, "failed", "Новая папка уже не пустая: " + to + ". Старая папка не тронута");
                Directory.Delete(to);   // only an empty folder
            }
            SetState(j, "renaming", "");
            for (int i = 0; ; i++)
            {
                try { Directory.Move(from, to); break; }
                catch (Exception e)
                {
                    if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                    Log("Переезд: переименование не вышло (" + (i + 1) + "): " + e.Message);
                    if (i >= 2) throw Stop(j, "failed", "Папку держит другая программа (окно проводника в этой папке, антивирус, Syncthing, игра) — закрой и попробуй снова. Ничего не перемещено");
                    Thread.Sleep(RetryDelayMs);
                }
            }
        }

        static void DoCopy(MoveJournal j, string from, string to, Action<double, string> prog, Func<bool> cancel, MoveReport r, bool afterVerify)
        {
            if (!afterVerify)
            {
                prog(0.01, "Считаю файлы…");
                TreeStats total = Scan(from, cancel, null);
                long already = Directory.Exists(to) ? Scan(to, cancel, null).Bytes : 0;   // resume: part of it is there already
                SetState(j, "copying", "");
                long free0 = FreeSpace(to);
                string output;
                int ec = Robo("\"" + from + "\" \"" + to + "\" /E /COPY:DAT /DCOPY:DAT /XJ /R:2 /W:2 /MT:16 /NP /NFL /NDL /NJH /NJS", delegate ()
                {
                    long now = FreeSpace(to);
                    long drop = free0 >= 0 && now >= 0 ? Math.Max(0, free0 - now) : 0;
                    long done = Math.Min(total.Bytes, already + drop);
                    prog(0.02 + 0.8 * (total.Bytes > 0 ? done / (double)total.Bytes : 1.0), "Копирую: " + GbR(done) + " из " + GbR(total.Bytes) + " ГБ");
                }, cancel, out output);
                if (ec == -1) throw new MoveStop("Остановлено. Старая папка не тронута, копирование можно продолжить позже");
                if (ec >= 8) throw Stop(j, "failed", "Копирование не удалось (код " + ec + "): " + Tail(output) + " Старая папка не тронута");
                SetState(j, "verifying", "");
                prog(0.85, "Проверяю копию…");
                string why = Verify(from, to, cancel);
                if (why != null) throw Stop(j, "failed", "Копия не совпала со старой папкой: " + why + ". Старая папка не тронута — можно повторить");
            }
            if (from.Length < 4) throw new MoveStop("Отказ удалять: слишком короткий путь");
            SetState(j, "deleting-old", "");
            prog(0.9, "Удаляю старую папку (копия проверена)…");
            string o2;
            Shell("cmd.exe", "/c rd /s /q \"" + Lp(from) + "\"", Environment.SystemDirectory, 60 * 60 * 1000, out o2);
            if (Directory.Exists(from)) r.Warnings.Add("Старую папку удалить не вышло, удали её сам: " + from + " (игра уже работает из новой папки)");
            else r.OldDeleted = true;
        }

        static string Tail(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 200 ? s.Substring(s.Length - 200) : s;
        }

        // null = the copy is complete: nothing left to copy and the same bytes / files
        static string Verify(string from, string to, Func<bool> cancel)
        {
            string o;
            int ec = Robo("\"" + from + "\" \"" + to + "\" /E /L /XJ /NJH /NJS /NP /NFL /NDL", null, cancel, out o);
            if (ec == -1) return "остановлено";
            if ((ec & 1) != 0 || ec >= 8) return "robocopy нашёл, что ещё копировать (код " + ec + ")";
            TreeStats a = Scan(from, cancel, null), b = Scan(to, cancel, null);
            if (a.Files != b.Files) return "файлов " + a.Files + " и " + b.Files;
            if (a.Bytes != b.Bytes) return "размер " + a.Bytes + " и " + b.Bytes + " байт";
            return null;
        }

        // robocopy; poll is called twice a second; -1 = cancelled (the process is killed)
        static int Robo(string args, Action poll, Func<bool> cancel, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "robocopy.exe"), args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            StringBuilder sb = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) { if (sb.Length < 20000) sb.AppendLine(e.Data); } };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start();
                cur = p;
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                try
                {
                    while (!p.WaitForExit(500))
                    {
                        if (cancel != null && cancel()) { try { p.Kill(); } catch (Exception) { } p.WaitForExit(); output = ""; return -1; }
                        if (poll != null) poll();
                    }
                    p.WaitForExit();
                }
                finally { cur = null; }
                lock (sb) { output = sb.ToString(); }
                return p.ExitCode;
            }
        }

        public static int Shell(string exe, string args, string workDir, int timeoutMs, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.WorkingDirectory = workDir;
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                StringBuilder sb = new StringBuilder();
                DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) { if (sb.Length < 20000) sb.AppendLine(e.Data); } };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start();
                cur = p;
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                try
                {
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch (Exception) { } output = "время вышло"; return -2; }
                    p.WaitForExit();
                }
                finally { cur = null; }
                lock (sb) { output = sb.ToString(); }
                return p.ExitCode;
            }
        }

        // deletes the half-made copy: only when this program made / found it empty, and the old folder is there
        public static string DeletePartial(MoveJournal j)
        {
            string from = Norm(j.From), to = Norm(j.To);
            if (from == null || to == null || to.Length < 4) return "Путь новой папки не читается";
            if (!j.TargetWasEmpty) return "Новая папка не была пустой до переезда — сам её не трогаю";
            if (!Directory.Exists(from)) return "Старой папки нет — копию не трогаю";
            if (Same(from, to) || Under(to, from) || Under(from, to)) return "Папки вложены друг в друга — не трогаю";
            if (!Directory.Exists(to)) return null;
            string o;
            Shell("cmd.exe", "/c rd /s /q \"" + Lp(to) + "\"", Environment.SystemDirectory, 60 * 60 * 1000, out o);
            return Directory.Exists(to) ? "Не получилось удалить " + to + " целиком — удали её сам" : null;
        }

        // ------------------------------------------------------------ fixing the paths that still point to the old folder
        // the old root in three spellings (D:\a\b, D:\\a\\b, D:/a/b) -> the same spelling of the new one; only where the root is followed by \ / " ) or the end of a line
        public static string ReplaceRoot(string text, string oldRoot, string newRoot, out int count)
        {
            int n = 0;
            if (Same(oldRoot, newRoot) || text.Length < oldRoot.Length) { count = 0; return text; }
            string o1 = oldRoot, o2 = oldRoot.Replace("\\", "\\\\"), o3 = oldRoot.Replace('\\', '/');
            Regex re = new Regex("(?<![A-Za-z0-9])(?:(?<d>" + Regex.Escape(o2) + ")|(?<f>" + Regex.Escape(o3) + ")|(?<s>" + Regex.Escape(o1) + "))(?![^\\\\/\"\\)\\r\\n])", RegexOptions.IgnoreCase);
            string n1 = newRoot, n2 = newRoot.Replace("\\", "\\\\"), n3 = newRoot.Replace('\\', '/');
            string res = re.Replace(text, delegate (Match m)
            {
                n++;
                return m.Groups["d"].Success ? n2 : (m.Groups["f"].Success ? n3 : n1);
            });
            count = n;
            return res;
        }

        static bool BytesEq(byte[] a, int ao, byte[] b)
        {
            if (a.Length - ao != b.Length) return false;
            for (int i = 0; i < b.Length; i++) if (a[ao + i] != b[i]) return false;
            return true;
        }

        // rewrites one text file in its own encoding and line ends; false = nothing changed (or not safe to change)
        static bool FixFile(string path, string oldRoot, string newRoot, string backupDir, string relName)
        {
            byte[] b = File.ReadAllBytes(path);
            int bom = 0;
            Encoding enc;
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { bom = 3; enc = new UTF8Encoding(false, true); }
            else if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { bom = 2; enc = new UnicodeEncoding(false, false); }
            else if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) { bom = 2; enc = new UnicodeEncoding(true, false); }
            else enc = new UTF8Encoding(false, true);
            string text;
            try { text = enc.GetString(b, bom, b.Length - bom); }
            catch (Exception) { enc = Encoding.Default; text = enc.GetString(b, bom, b.Length - bom); }   // not UTF-8: the system code page
            if (!BytesEq(b, bom, enc.GetBytes(text))) { Log("Переезд: " + relName + " не пересохранён — кодировка не читается без потерь"); return false; }
            int n;
            string nt = ReplaceRoot(text, oldRoot, newRoot, out n);
            if (n == 0) return false;
            byte[] nb = enc.GetBytes(nt);
            if (enc.GetString(nb) != nt) { Log("Переезд: " + relName + " не пересохранён — новый путь не влезает в кодировку файла"); return false; }
            string bk = Path.Combine(backupDir, relName);
            Directory.CreateDirectory(Path.GetDirectoryName(bk));
            File.Copy(path, bk, true);
            byte[] all = new byte[bom + nb.Length];
            Array.Copy(b, 0, all, 0, bom);
            Array.Copy(nb, 0, all, bom, nb.Length);
            string tmp = path + ".gcmove.tmp";
            File.WriteAllBytes(tmp, all);
            try { File.Replace(tmp, path, null); }
            catch (Exception) { File.Copy(tmp, path, true); File.Delete(tmp); }
            Log("Переезд: поправил пути в " + relName + " (" + n + ")");
            return true;
        }

        static string Rel(string root, string f) { return f.Substring(root.TrimEnd('\\').Length + 1); }

        public static void Fix(string oldRoot, string newRoot, string appDir, MoveReport r)
        {
            string backup = Path.Combine(newRoot, @"GAMMA Coop\backup\move-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            List<string> files = new List<string>();
            files.Add(Path.Combine(newRoot, @"GAMMA\ModOrganizer.ini"));
            files.Add(Path.Combine(newRoot, @"GAMMA\.Grok's Modpack Installer\resources\Data\FCConfig\FastCopy2.ini"));
            files.Add(Path.Combine(newRoot, @"GAMMA\.Grok's Modpack Installer\resources\Data\settings\fcpyPortableSettings.ini"));
            string coop = Path.Combine(newRoot, "GAMMA Coop");
            try
            {
                if (Directory.Exists(coop))
                    foreach (string pat in new string[] { "*.ini", "*.json", "*.txt", "*.cfg" })
                        foreach (string f in Directory.GetFiles(coop, pat))
                        {
                            string ext = Path.GetExtension(f).ToLowerInvariant();
                            if (ext != pat.Substring(1)) continue;   // the 8.3 matching of GetFiles also finds longer extensions
                            if (new FileInfo(f).Length > 2 * 1024 * 1024) continue;
                            if (!files.Exists(delegate (string x) { return Same(x, f); })) files.Add(f);
                        }
            }
            catch (Exception e) { r.Warnings.Add("Не смог просмотреть папку GAMMA Coop: " + e.Message); }
            foreach (string f in files)
            {
                try { if (File.Exists(f) && FixFile(f, oldRoot, newRoot, backup, Rel(newRoot, f))) r.FixedFiles.Add(Path.GetFileName(f)); }
                catch (Exception e) { r.Warnings.Add("Не смог поправить " + Path.GetFileName(f) + ": " + e.Message); Log("Переезд: " + f + ": " + e); }
            }
            // last_root.txt of the installer inside the game folder and of the running copy
            List<string> lr = new List<string>();
            string inGame = Path.Combine(newRoot, @"GAMMA Coop\app\installer");
            if (Directory.Exists(inGame)) lr.Add(Path.Combine(inGame, "last_root.txt"));
            if (appDir != null && File.Exists(Path.Combine(appDir, "last_root.txt")) && !lr.Exists(delegate (string x) { return Same(x, Path.Combine(appDir, "last_root.txt")); })) lr.Add(Path.Combine(appDir, "last_root.txt"));
            foreach (string f in lr)
            {
                try { File.WriteAllText(f, newRoot, new UTF8Encoding(false)); Log("Переезд: last_root.txt -> " + f); }
                catch (Exception e) { r.Warnings.Add("last_root.txt не записан: " + e.Message); }
            }
            // desktop shortcuts
            try { r.FixedLinks.AddRange(FixShortcuts(Desktops(), oldRoot, newRoot, Path.Combine(backup, "desktop"), true)); }
            catch (Exception e) { r.Warnings.Add("Ярлыки не обновились: " + e.Message); }
        }

        // ------------------------------------------------------------ shortcuts (WScript.Shell by late binding, like Coop.MakeShortcut)
        public static void ReadLink(string lnk, out string target, out string work, out string args, out string icon)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new Exception("WScript.Shell недоступен");
            object sh = Activator.CreateInstance(t);
            object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            Type lt = l.GetType();
            target = Convert.ToString(lt.InvokeMember("TargetPath", BindingFlags.GetProperty, null, l, null));
            work = Convert.ToString(lt.InvokeMember("WorkingDirectory", BindingFlags.GetProperty, null, l, null));
            args = Convert.ToString(lt.InvokeMember("Arguments", BindingFlags.GetProperty, null, l, null));
            icon = Convert.ToString(lt.InvokeMember("IconLocation", BindingFlags.GetProperty, null, l, null));
        }

        // the shortcuts of the folders whose target / working folder / arguments lie in the old root; apply = rewrite them (the old .lnk goes to backupDir first)
        public static List<string> FixShortcuts(List<string> dirs, string oldRoot, string newRoot, string backupDir, bool apply)
        {
            List<string> done = new List<string>();
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return done;
            object sh = Activator.CreateInstance(t);
            foreach (string d in dirs)
            {
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                string[] files;
                try { files = Directory.GetFiles(d, "*.lnk"); } catch (Exception) { continue; }
                foreach (string f in files)
                {
                    try
                    {
                        if (!string.Equals(Path.GetExtension(f), ".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                        object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { f });
                        Type lt = l.GetType();
                        string[] props = { "TargetPath", "WorkingDirectory", "Arguments", "IconLocation" };
                        string[] now = new string[4], nw = new string[4];
                        int total = 0;
                        for (int i = 0; i < 4; i++)
                        {
                            now[i] = Convert.ToString(lt.InvokeMember(props[i], BindingFlags.GetProperty, null, l, null)) ?? "";
                            int c;
                            nw[i] = ReplaceRoot(now[i], oldRoot, newRoot, out c);
                            if (i < 3) total += c;   // the icon alone is no reason to touch a shortcut
                        }
                        if (total == 0) continue;
                        if (apply)
                        {
                            if (backupDir != null) { Directory.CreateDirectory(backupDir); File.Copy(f, Path.Combine(backupDir, Path.GetFileName(f)), true); }
                            for (int i = 0; i < 4; i++) if (nw[i] != now[i]) lt.InvokeMember(props[i], BindingFlags.SetProperty, null, l, new object[] { nw[i] });
                            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
                            Log("Переезд: ярлык " + f + " теперь ведёт в " + nw[0]);
                        }
                        done.Add(Path.GetFileName(f));
                    }
                    catch (Exception e) { Log("Переезд: ярлык " + f + ": " + e.Message); }
                }
            }
            return done;
        }

        // ------------------------------------------------------------ the copy of the installer that does the move from %TEMP%
        // top = the folder with GAMMA Coop.bat and installer\ (the parent of appDir); returns the temp folder, script = gamma_coop.ps1 inside it
        public static string CopyApp(string appDir, out string script)
        {
            string app = Norm(appDir);
            string top = string.Equals(Path.GetFileName(app), "installer", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(app) : app;
            string tmp = Path.Combine(Path.GetTempPath(), @"GammaCoopMove\" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            CopyTree(top, tmp, Path.Combine(app, "logs"));
            script = Path.Combine(tmp + app.Substring(top.Length), "gamma_coop.ps1");
            if (!File.Exists(script)) throw new Exception("gamma_coop.ps1 не скопировался");
            return tmp;
        }

        static void CopyTree(string src, string dst, string skipDir)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".zip" || ext == ".tmp") continue;
                string t = Path.Combine(dst, Path.GetFileName(f));
                File.Copy(f, t, true);
                File.SetAttributes(t, FileAttributes.Normal);
            }
            foreach (string d in Directory.GetDirectories(src))
            {
                if (Same(d, skipDir)) continue;
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                CopyTree(d, Path.Combine(dst, Path.GetFileName(d)), skipDir);
            }
        }

        // the copy takes over (admin like us); the caller quits afterwards
        public static bool SpawnMove(string script, string tmp)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -Move \"" + JournalPath + "\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = tmp;
                Process p = Process.Start(psi);
                Log("Переезд: запущена копия установщика из " + tmp + " (pid " + (p == null ? 0 : p.Id) + ")");
                return p != null;
            }
            catch (Exception e) { Log("Переезд: копия не запустилась: " + e.Message); return false; }
        }

        // temp copies of earlier moves older than a day (not the one we run from, not one a journal still needs)
        public static void CleanTemp(string runningFrom)
        {
            try
            {
                string d = Path.Combine(Path.GetTempPath(), "GammaCoopMove");
                if (!Directory.Exists(d)) return;
                MoveJournal j = Load();
                string pend = j != null && j.State != "done" && j.TempApp.Length > 0 ? Norm(j.TempApp) : null;
                string me = runningFrom == null ? null : Norm(runningFrom);
                foreach (string s in Directory.GetDirectories(d))
                {
                    try
                    {
                        if (me != null && (Same(me, s) || Under(me, s))) continue;
                        if (pend != null && Same(pend, s)) continue;
                        if ((DateTime.Now - Directory.GetLastWriteTime(s)).TotalHours < 24) continue;
                        Directory.Delete(s, true);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }
    }

    // the pages of the move: check, progress (a job), done, "not finished"
    public partial class App
    {
        bool movingNow;                                              // a move runs: Esc / closing the window do not cancel it silently
        readonly List<string> simMoveSteps = new List<string>();     // -Simulate: what would have been done

        void MoverInit()
        {
            Mover.Log = Log;
            string mj = Environment.GetEnvironmentVariable("GC_MOVE_JOURNAL");   // test hook
            if (Environment.GetEnvironmentVariable("GC_MOVE_TEST") == "copy") Mover.ForceCopy = true;   // test hook: copy mode on the same drive
            if (!string.IsNullOrEmpty(mj)) Mover.JournalPath = mj;
            else if (simulate) Mover.JournalPath = Path.Combine(Path.GetTempPath(), "gc_sim_move_" + Process.GetCurrentProcess().Id + ".json");
        }

        // the "latin letters, no spaces, not Program Files" rule; the simulation and the test hook GC_MOVE_TEST=1 skip it (their folders live in %TEMP%)
        Func<string, string, string> MovePathCheck()
        {
            if (simulate || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GC_MOVE_TEST"))) return delegate (string t, string a) { return null; };
            return Safety.PathProblem;
        }

        // ------------------------------------------------------------ 1. the new folder, 2. the check
        void StartMove(string r)
        {
            OpenEdit("НОВАЯ ПАПКА ДЛЯ ИГРЫ", @"Новая папка: латиница, цифры, _ и -, например D:\GAMES\STALKER_GAMMA", "", delegate (string t)
            {
                if (t.Trim().Length == 0) { SetMsg("Впиши путь новой папки", CWarn, 4); return false; }
                MoveCheckStart(r, t);
                return true;
            }, "Папка: ", "folder");
        }

        void MoveCheckStart(string from, string to)
        {
            Log("Переезд: проверка " + from + " -> " + to);
            RunJob("Проверяю, можно ли переехать…", delegate (Job jb)
            {
                return Mover.Check(from, to, appDir, MovePathCheck(), delegate () { return jb.Cancel; }, delegate (string s) { jb.Label = s; });
            }, delegate (Job jb)
            {
                MovePlan plan = jb.Res as MovePlan;
                if (plan == null) { ErrorPage("ПЕРЕЕЗД", jb.Err ?? "Не получилось проверить папки"); return; }
                ShowMoveCheck(plan);
            });
        }

        void ShowMoveCheck(MovePlan plan)
        {
            Page p = NewPage("ПЕРЕЕЗД ИГРЫ");
            p.Kind = "moveCheck";
            LW(p, plan.From + "  →  " + plan.To, CMuted);
            List<object> dl = new List<object>();
            foreach (MoveLine l in plan.Lines)
            {
                LW(p, (l.Tone == "bad" ? "✗ " : (l.Tone == "warn" ? "! " : "✓ ")) + l.Text, l.Tone == "bad" ? CBad : (l.Tone == "warn" ? CWarn : COk));
                dl.Add(Dict("tone", l.Tone, "text", l.Text));
            }
            p.Data = Dict("from", plan.From, "to", plan.To, "sameDrive", plan.SameDrive, "sizeBytes", plan.Bytes, "files", plan.Files, "lines", dl, "canGo", plan.CanGo, "mode", plan.Mode);
            p.Keys = plan.CanGo ? "[Enter] Переехать   [Esc] Отмена" : "[Esc] Отмена";
            string from = plan.From;
            p.OnEsc = delegate () { ShowSettings(from); };
            if (plan.CanGo) p.OnEnter = delegate (int i) { StartMoveGo(plan); };
            pg = p;
        }

        // ------------------------------------------------------------ 3. go
        void StartMoveGo(MovePlan plan)
        {
            MoveJournal j = new MoveJournal();
            j.From = plan.From; j.To = plan.To; j.Mode = plan.Mode; j.State = "planned"; j.TargetWasEmpty = true;
            j.Pid = Process.GetCurrentProcess().Id;
            if (simulate)
            {
                // nothing is copied or started: the steps are only recorded
                simMoveSteps.Add("journal:planned:" + j.Mode);
                bool under = Directory.Exists(j.From) && Mover.Under(Mover.Norm(appDir) ?? appDir, j.From);
                simMoveSteps.Add(under ? "copyApp+spawn" : "run");
                MoveReport rep = new MoveReport();
                rep.Mode = j.Mode; rep.OldDeleted = j.Mode == "copy";
                rep.FixedFiles.Add("ModOrganizer.ini"); rep.FixedLinks.Add(Engine.GameLnkName);
                j.State = "done";
                ShowMoveDone(rep, j);
                return;
            }
            LaunchMove(j);
        }

        // from the game's own folder the move runs in a copy of the installer from %TEMP% (our files are inside what moves); otherwise right here
        void LaunchMove(MoveJournal j)
        {
            string app = Mover.Norm(appDir) ?? appDir, from = Mover.Norm(j.From) ?? j.From;
            j.Pid = Process.GetCurrentProcess().Id;
            if (Directory.Exists(from) && Mover.Under(app, from))
            {
                string script, tmp;
                try
                {
                    tmp = Mover.CopyApp(appDir, out script);
                    j.TempApp = tmp;
                    Mover.Save(j);
                }
                catch (Exception e)
                {
                    Log("Переезд: не вышло подготовить копию установщика: " + e);
                    ErrorPage("ПЕРЕЕЗД", "Не получилось подготовить копию установщика во временной папке: " + e.Message);
                    return;
                }
                if (!Mover.SpawnMove(script, tmp)) { ErrorPage("ПЕРЕЕЗД", "Не получилось запустить копию установщика из временной папки."); return; }
                Log("Переезд: передаю работу копии из " + tmp + ", это окно закрывается");
                quit = true;
                return;
            }
            try { Mover.Save(j); }
            catch (Exception e) { Log("Переезд: журнал не записан: " + e); ErrorPage("ПЕРЕЕЗД", "Не получилось записать журнал переезда: " + e.Message); return; }
            RunMoveNow(j, 0);
        }

        // waitPid: the window that handed the move over (gone in a moment)
        void RunMoveNow(MoveJournal j, int waitPid)
        {
            movingNow = true;
            try { Directory.SetCurrentDirectory(Path.GetTempPath()); } catch (Exception) { }   // no folder of ours must be the working directory
            RunJob("Переезжаю — не закрывай окно", delegate (Job jb)
            {
                if (waitPid > 0)
                {
                    jb.Label = "Жду, пока закроется старое окно…";
                    try { using (Process o = Process.GetProcessById(waitPid)) o.WaitForExit(60000); } catch (Exception) { }
                }
                int pause; if (int.TryParse(Environment.GetEnvironmentVariable("GC_MOVE_PAUSE"), out pause) && pause > 0) { jb.Pct = 0.05; jb.Label = "Начинаю переезд…"; Thread.Sleep(pause); }   // test hook: time for a screenshot
                return Mover.Run(j, appDir, delegate (double f, string l) { jb.Pct = f; jb.Label = l; }, delegate () { return false; });
            }, delegate (Job jb)
            {
                movingNow = false;
                MoveReport rep = jb.Res as MoveReport;
                if (rep == null) { rep = new MoveReport(); rep.Error = jb.Err ?? "Неизвестная ошибка"; }
                if (rep.Error.Length > 0) { Log("Переезд: " + rep.Error); ShowMovePending(j, rep.Error); return; }
                ShowMoveDone(rep, j);
            });
        }

        // ------------------------------------------------------------ 5. done
        void ShowMoveDone(MoveReport rep, MoveJournal j)
        {
            string from = j.From, to = j.To;
            hRoot = to;
            Page p = NewPage("ПЕРЕЕЗД ГОТОВ");
            p.Kind = "moveDone";
            LW(p, "Игра переехала: " + from + "  →  " + to, COk);
            L(p, "", CText);
            if (rep.FixedFiles.Count > 0) LW(p, "Поправил пути в файлах (" + rep.FixedFiles.Count + "): " + string.Join(", ", rep.FixedFiles.ToArray()), CText);
            else LW(p, "Файлов со старым путём не нашёл — править нечего.", CMuted);
            if (rep.FixedLinks.Count > 0) LW(p, "Обновил ярлыки (" + rep.FixedLinks.Count + "): " + string.Join(", ", rep.FixedLinks.ToArray()), CText);
            List<string> warns = new List<string>(rep.Warnings);
            try { if (Directory.Exists(Path.Combine(to, ".stfolder"))) warns.Add("Папку синхронизирует Syncthing — поменяй путь в Syncthing на новый."); } catch (Exception) { }
            if (rep.Mode == "copy" && rep.OldDeleted) LW(p, "Копия проверена, старая папка удалена.", CText);
            foreach (string w in warns) LW(p, "! " + w, CWarn);
            L(p, "", CText);
            LW(p, "[D] — обновить исключения Windows Defender: добавлю новые папки игры и уберу старые.", CMuted);
            string bat = Path.Combine(to, @"GAMMA Coop\app\GAMMA Coop.bat");
            bool canOpen = File.Exists(bat);
            p.Data = Dict("from", from, "to", to, "mode", rep.Mode, "fixed", new List<object>(rep.FixedFiles.ToArray()), "links", new List<object>(rep.FixedLinks.ToArray()),
                "warnings", new List<object>(warns.ToArray()), "oldDeleted", rep.OldDeleted, "canOpen", canOpen);
            p.Keys = "[D] Обновить исключения Defender   [Enter] " + (canOpen ? "Открыть установщик из новой папки" : "В меню") + "   [Esc] В меню";
            p.OnEnter = delegate (int i) { MoveOpenNew(to); };
            p.Hot[ConsoleKey.D] = delegate () { MoveDefender(from, to); };
            pg = p;
            RefreshHubCache();
        }

        static string PsList(List<string> l)
        {
            List<string> q = new List<string>();
            foreach (string s in l) q.Add("'" + s.Replace("'", "''") + "'");
            return string.Join(",", q.ToArray());
        }

        void MoveDefender(string from, string to)
        {
            List<string> add = new List<string>(), rem = new List<string>();
            foreach (string s in new string[] { "ANOMALY", "GAMMA", @"GAMMA\cache" })
            {
                string d = Path.Combine(to, s);
                if (Directory.Exists(d)) add.Add(d);
                rem.Add(Path.Combine(from, s));
            }
            string cmd = (add.Count > 0 ? "Add-MpPreference -ExclusionPath " + PsList(add) + "; " : "") + "Remove-MpPreference -ExclusionPath " + PsList(rem);
            Log("Переезд: Defender: " + cmd);
            if (simulate) { simMoveSteps.Add("defender:" + cmd); SetMsg("Исключения Defender обновлены (имитация)", COk, 5); return; }
            try
            {
                string o;
                int ec = Mover.Shell(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -Command \"" + cmd + "\"", Environment.SystemDirectory, 40000, out o);
                if (ec == 0) SetMsg("Исключения Defender обновлены: новые папки добавлены, старые убраны", COk, 7);
                else { Log("Переезд: Defender код " + ec + ": " + o); SetMsg("Defender не дал поменять исключения (возможно, стоит другой антивирус) — добавь папки сам", CWarn, 8); }
            }
            catch (Exception e) { Log("Переезд: Defender: " + e.Message); SetMsg("Не получилось обновить исключения Defender: " + e.Message, CWarn, 8); }
        }

        // "[Enter]": this installer closes, the one in the new folder opens (its .bat is the same as the shortcut's)
        void MoveOpenNew(string to)
        {
            string bat = Path.Combine(to, @"GAMMA Coop\app\GAMMA Coop.bat");
            if (!File.Exists(bat)) { hRoot = to; HubHome(); return; }
            if (simulate) { simMoveSteps.Add("open:" + bat); hRoot = to; HubHome(); return; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c \"\"" + bat + "\"\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = Path.GetDirectoryName(bat);
                psi.EnvironmentVariables["GC_WAIT_PID"] = Process.GetCurrentProcess().Id.ToString();   // the new window waits until this one has let go of the single-instance lock
                psi.EnvironmentVariables.Remove("GC_MOVE"); psi.EnvironmentVariables.Remove("GC_SMOKE_MOVE");
                string after = Environment.GetEnvironmentVariable("GC_SMOKE_AFTER");   // test hook: the script of the next window
                if (!string.IsNullOrEmpty(after)) psi.EnvironmentVariables["GC_SMOKE"] = after; else psi.EnvironmentVariables.Remove("GC_SMOKE");
                Process.Start(psi);
                Log("Переезд: открываю установщик из новой папки " + bat);
                quit = true;
            }
            catch (Exception e) { Log("Переезд: не открылся установщик из новой папки: " + e.Message); SetMsg("Не получилось открыть установщик из новой папки: " + e.Message, CWarn, 8); }
        }

        // ------------------------------------------------------------ a move that did not finish (shown on every start until it is done or cancelled)
        void ShowMovePending(MoveJournal j, string why)
        {
            string from = Mover.Norm(j.From) ?? j.From, to = Mover.Norm(j.To) ?? j.To;
            bool fromHere = Directory.Exists(from), toHere = Directory.Exists(to), toEmpty = true;
            try { if (toHere) foreach (string e in Directory.EnumerateFileSystemEntries(to)) { toEmpty = false; break; } } catch (Exception) { toEmpty = false; }
            string choice, text, keys;
            if (!fromHere && toHere) { choice = "finish"; text = "Папка игры уже переехала на новое место (" + to + "), осталось поправить пути в файлах и ярлыках. Это безопасно."; keys = "[Enter] Закончить   [Esc] Позже"; }
            else if (!fromHere) { choice = "manual"; text = "Не нашёл ни старую папку (" + from + "), ни новую (" + to + "). Посмотри, не переименовал ли их кто-то."; keys = "[Del] Убрать запись о переезде   [Esc] Позже"; }
            else if (j.State == "deleting-old" || j.State == "fixing") { choice = "finish"; text = "Копия игры в новой папке проверена, осталось удалить старую папку и поправить пути. Игре это не мешает."; keys = "[Enter] Закончить   [Esc] Позже"; }
            else if (j.Mode == "copy" && (j.State == "copying" || j.State == "verifying" || j.State == "failed" || !toEmpty)) { choice = "copy"; text = "Копирование игры в новую папку не закончилось. Старая папка на месте и цела; копирование продолжится с того места, где остановилось."; keys = "[Enter] Продолжить копирование   [Del] Отменить   [Esc] Позже"; }
            else if (toEmpty) { choice = "retry"; text = "Переезд не успел начаться или остановился в самом начале: папка игры на месте, ничего не потеряно."; keys = "[Enter] Попробовать снова   [Esc] Отменить"; }
            else { choice = "manual"; text = "Не могу решить сам: новая папка уже есть и в ней лежат файлы. Посмотри, что в " + to + ", и убери запись о переезде."; keys = "[Del] Убрать запись о переезде   [Esc] Позже"; }
            Page p = NewPage("ПЕРЕЕЗД НЕ ЗАКОНЧЕН");
            p.Kind = "movePending";
            if (!string.IsNullOrEmpty(why)) { LW(p, why, CBad); L(p, "", CText); }
            LW(p, "Прошлый переезд игры не закончился (" + j.State + "): " + from + "  →  " + to, CWarn);
            L(p, "", CText);
            LW(p, text, CText);
            p.Data = Dict("from", from, "to", to, "state", j.State, "mode", j.Mode, "note", j.Note, "choice", choice, "confirm", false, "why", why ?? "");
            p.Keys = keys;
            if (choice == "retry" || choice == "copy" || choice == "finish") p.OnEnter = delegate (int i) { LaunchMove(j); };
            if (choice == "retry") p.OnEsc = delegate () { Mover.DeleteJournal(); Log("Переезд: отменён"); HubHome(); };
            if (choice == "copy") p.Hot[ConsoleKey.Delete] = delegate () { ShowMoveDeleteConfirm(j); };
            if (choice == "manual") p.Hot[ConsoleKey.Delete] = delegate () { Mover.DeleteJournal(); Log("Переезд: запись убрана"); HubHome(); };
            pg = p;
        }

        void ShowMoveDeleteConfirm(MoveJournal j)
        {
            Page p = NewPage("ОТМЕНИТЬ ПЕРЕЕЗД");
            p.Kind = "movePending";
            LW(p, "Удалить недокопированную папку " + j.To + "? Старая папка с игрой не тронется.", CWarn);
            p.Data = Dict("from", j.From, "to", j.To, "state", j.State, "mode", j.Mode, "note", j.Note, "choice", "confirm", "confirm", true, "why", "");
            p.Keys = "[Enter] Да, удалить   [Esc] Нет";
            p.OnEsc = delegate () { ShowMovePending(j, null); };
            p.OnEnter = delegate (int i)
            {
                RunJob("Удаляю недокопированную папку…", delegate (Job jb) { return Mover.DeletePartial(j); }, delegate (Job jb)
                {
                    string err = jb.Res as string;
                    if (jb.Err != null) err = jb.Err;
                    if (err != null) { ErrorPage("ПЕРЕЕЗД", err); return; }
                    Mover.DeleteJournal();
                    Log("Переезд: отменён, недокопированная папка удалена");
                    InfoPage("ПЕРЕЕЗД ОТМЕНЁН", COk, "Недокопированная папка удалена. Игра осталась там, где была: " + j.From);
                });
            };
            pg = p;
        }

        // after HubInit on every start: a move handed over to this process runs; an unfinished one is offered; true = a move page / job is on the screen
        bool MoveStartup()
        {
            try
            {
                string env = Environment.GetEnvironmentVariable("GC_MOVE");
                if (!string.IsNullOrEmpty(env))
                {
                    Mover.JournalPath = env;
                    MoveJournal j = Mover.Load();
                    if (j == null) { ErrorPage("ПЕРЕЕЗД", "Не нашёл журнал переезда: " + env); return true; }
                    int old = j.Pid;
                    j.Pid = Process.GetCurrentProcess().Id;
                    Log("Переезд: этот процесс продолжает переезд " + j.From + " -> " + j.To + " (" + j.State + ")");
                    RunMoveNow(j, old);
                    return true;
                }
                if (simulate) return false;
                Thread th = new Thread(delegate () { Mover.CleanTemp(appDir); });
                th.IsBackground = true;
                th.Start();
                MoveJournal pj = Mover.Load();
                if (pj != null && pj.State != "done") { Log("Переезд: найден незаконченный (" + pj.State + ")"); ShowMovePending(pj, null); return true; }
            }
            catch (Exception e) { Log("Переезд: " + e.Message); }
            return false;
        }
    }
}
