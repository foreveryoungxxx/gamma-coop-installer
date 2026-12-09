using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using SD = System.Drawing;

namespace GammaCoop
{
    class MediaFile
    {
        public string Path, Name, Group = "";
        public long Size;
        public DateTime Time;
    }

    // hub pages [S] Скриншоты and [J] Логи, [D] ModDB, and the helpers they use (clipboard, opening things for the user)
    public partial class App
    {
        const string ModdbUrl = "https://www.moddb.com/mods/stalker-anomaly/addons";
        const string ShotsBase = "https://shots.gammacoop.example/";
        const int LogView = 64 * 1024, LogCopy = 2 * 1024 * 1024;

        // -Simulate: what would have been copied / opened (the selftest reads them)
        readonly List<string> simClips = new List<string>(), simOpened = new List<string>();
        string simMediaRoot;           // -Simulate: a fake game folder with screenshots and logs (made on first use)

        // ------------------------------------------------------------ helpers
        static string FmtSize(long b)
        {
            if (b >= 1024 * 1024) return (b / 1048576.0).ToString("0.0", Inv).Replace('.', ',') + " МБ";
            return Math.Max(1, (b + 1023) / 1024) + " КБ";
        }

        // the game folder for the media pages: the known one; the simulation has its own fake one
        string MediaRoot()
        {
            string r = KnownRoot();
            if (r == null && simulate)
            {
                if (simMediaRoot == null)
                {
                    simMediaRoot = Path.Combine(Path.GetTempPath(), "gc_media_" + Guid.NewGuid().ToString("N"));
                    MakeMediaRoot(simMediaRoot);
                    string tmpRoot = simMediaRoot;
                    AppDomain.CurrentDomain.ProcessExit += delegate (object s, EventArgs ev) { try { Directory.Delete(tmpRoot, true); } catch (Exception) { } };
                }
                r = simMediaRoot;
            }
            return r;
        }

        // -Simulate: a run that was killed leaves its fake game folders in %TEMP%; at the start the ones older than a day are removed
        void CleanOldSimDirs()
        {
            try
            {
                foreach (string d in Directory.GetDirectories(Path.GetTempPath(), "gc_media_*"))
                {
                    try { if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromDays(1)) Directory.Delete(d, true); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        // the process is admin: files, folders and addresses open through explorer, so the user's own programs handle them
        void OpenForUser(string target)
        {
            if (simulate) simOpened.Add(target);
            LaunchUnelevated(target);
        }

        void ShowInFolder(string file)
        {
            if (simulate) simOpened.Add("select:" + file);
            OpenInExplorer(file);
        }

        // clipboard needs an STA thread: works the same in the console and in the window
        static bool ClipRun(Action a)
        {
            bool ok = false;
            Thread t = new Thread(delegate ()
            {
                for (int i = 0; i < 5 && !ok; i++)
                {
                    try { a(); ok = true; }
                    catch (Exception) { Thread.Sleep(100); }   // the clipboard is busy for a moment
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return ok;
        }

        bool ClipText(string text)
        {
            if (simulate) { simClips.Add("text:" + text.Length); return true; }
            return ClipRun(delegate () { System.Windows.Forms.Clipboard.SetDataObject(text, true); });
        }

        bool ClipImage(string file)
        {
            if (simulate) { simClips.Add("image:" + Path.GetFileName(file)); return true; }
            return ClipRun(delegate ()
            {
                using (SD.Image src = SD.Image.FromFile(file))
                {
                    SD.Bitmap bmp = new SD.Bitmap(src);   // a copy: the file is not kept locked
                    System.Windows.Forms.Clipboard.SetDataObject(bmp, true);
                }
            });
        }

        static string DecodeLog(byte[] b, int off, int cnt)
        {
            if (cnt >= 3 && b[off] == 0xEF && b[off + 1] == 0xBB && b[off + 2] == 0xBF) { off += 3; cnt -= 3; }
            UTF8Encoding strict = new UTF8Encoding(false, true);
            for (int cut = 0; cut <= 3 && cut <= cnt; cut++)   // a log that is being written may end in half a letter
            {
                try { return strict.GetString(b, off, cnt - cut); }
                catch (Exception) { }
            }
            return Encoding.Default.GetString(b, off, cnt);   // xray logs are ANSI
        }

        // the last max bytes of a text file, cut to a line start; the file may be open for writing by the game
        static string ReadTailText(string path, int max, out bool truncated, out long size)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                size = len;
                long start = Math.Max(0, len - max);
                truncated = start > 0;
                fs.Seek(start, SeekOrigin.Begin);
                byte[] buf = new byte[len - start];
                int n = 0;
                while (n < buf.Length)
                {
                    int r = fs.Read(buf, n, buf.Length - n);
                    if (r <= 0) break;
                    n += r;
                }
                int off = 0;
                if (truncated)
                {
                    int i = Array.IndexOf(buf, (byte)10, 0, n);
                    if (i >= 0) off = i + 1;
                }
                return DecodeLog(buf, off, n - off).Replace("\0", "");
            }
        }

        // ------------------------------------------------------------ [D] ModDB
        void OpenModdb()
        {
            OpenForUser(ModdbUrl);
            SetMsg("Открываю ModDB в браузере", COk, 4);
        }

        // ------------------------------------------------------------ [S] Скриншоты
        void StartShots()
        {
            string r = MediaRoot();
            if (r != null) { ShowShots(r); return; }
            PickRoot(null, delegate (string pr) { hRoot = pr; ShowShots(pr); });
        }

        static List<MediaFile> ScanShots(string dir)
        {
            List<MediaFile> l = new List<MediaFile>();
            try
            {
                if (!Directory.Exists(dir)) return l;
                foreach (string f in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".bmp" && ext != ".dds") continue;
                    FileInfo fi = new FileInfo(f);
                    l.Add(new MediaFile { Path = f, Name = fi.Name, Size = fi.Length, Time = fi.LastWriteTime });
                }
            }
            catch (Exception) { }
            l.Sort(delegate (MediaFile a, MediaFile b) { return b.Time.CompareTo(a.Time); });
            if (l.Count > 300) l.RemoveRange(300, l.Count - 300);
            return l;
        }

        static string ShotsSig(List<MediaFile> l) { return l.Count + (l.Count > 0 ? "|" + l[0].Name + "|" + l[0].Time.Ticks : ""); }

        void ShowShots(string r)
        {
            string dir = Path.Combine(r, @"ANOMALY\appdata\screenshots");
            Page p = NewPage("СКРИНШОТЫ");
            p.Kind = "shots";
            List<MediaFile> files = new List<MediaFile>();
            string sig = null;
            Action<List<MediaFile>, string> apply = delegate (List<MediaFile> now, string keep)
            {
                files = now;
                sig = ShotsSig(now);
                p.Lines.Clear(); p.Cols.Clear(); p.WText.Clear(); p.WCols.Clear();
                p.Hot.Clear();
                bool folder = Directory.Exists(dir);
                if (folder) p.Hot[ConsoleKey.O] = delegate () { OpenForUser(dir); };
                List<object> fl = new List<object>();
                if (now.Count == 0)
                {
                    p.Items = null; p.Sel = 0; p.Scroll = 0;
                    LW(p, "Скриншотов пока нет. В игре скриншот — клавиша F12, они появятся здесь.", CText);
                    p.Keys = folder ? "[O] Открыть папку   [Esc] Назад" : "[Esc] Назад";
                    p.OnEnter = null;
                }
                else
                {
                    p.Items = new List<string>();
                    int idx = -1;
                    for (int i = 0; i < now.Count; i++)
                    {
                        MediaFile m = now[i];
                        string ext = Path.GetExtension(m.Name).ToLowerInvariant();
                        string when = m.Time.ToString("dd.MM.yyyy HH:mm", Inv);
                        p.Items.Add(when + "  " + m.Name);
                        fl.Add(Dict("name", m.Name, "when", when, "size", FmtSize(m.Size), "img", ext != ".dds"));
                        if (keep != null && m.Name == keep) idx = i;
                    }
                    p.Sel = idx >= 0 ? idx : Math.Min(p.Sel, now.Count - 1);
                    p.Keys = "[Enter] Открыть  [C] Копировать картинку  [F] Показать в папке  [O] Открыть папку  [Esc] Назад";
                    p.OnEnter = delegate (int i) { if (i >= 0 && i < files.Count) OpenForUser(files[i].Path); };
                    p.Hot[ConsoleKey.C] = delegate ()
                    {
                        if (p.Sel < 0 || p.Sel >= files.Count) return;
                        MediaFile m = files[p.Sel];
                        if (Path.GetExtension(m.Name).ToLowerInvariant() == ".dds") { SetMsg("DDS нельзя скопировать картинкой — открой папку", CWarn, 5); return; }
                        if (ClipImage(m.Path)) SetMsg("Картинка скопирована — вставь её через Ctrl+V", COk, 4);
                        else SetMsg("Не получилось скопировать картинку — попробуй ещё раз", CWarn, 5);
                    };
                    p.Hot[ConsoleKey.F] = delegate () { if (p.Sel >= 0 && p.Sel < files.Count) ShowInFolder(files[p.Sel].Path); };
                }
                p.Data = Dict("dir", dir, "base", ShotsBase, "files", fl);
            };
            apply(ScanShots(dir), null);
            p.Poll = delegate ()
            {
                List<MediaFile> now = ScanShots(dir);
                if (ShotsSig(now) != sig) apply(now, p.Sel >= 0 && p.Sel < files.Count ? files[p.Sel].Name : null);
            };
            p.NextPoll = clock.Elapsed.TotalSeconds + 2;
            pg = p;
        }

        // ------------------------------------------------------------ [J] Логи
        void StartLogs() { ShowLogs(MediaRoot()); }

        string InstallerLogDir(string r) { return simulate && r != null ? Path.Combine(r, "_installer_logs") : Path.Combine(appDir, "logs"); }

        static void AddLogs(List<MediaFile> l, string dir, string pattern, string group, int max)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                List<MediaFile> part = new List<MediaFile>();
                foreach (string f in Directory.GetFiles(dir, pattern))
                {
                    FileInfo fi = new FileInfo(f);
                    part.Add(new MediaFile { Path = f, Name = fi.Name, Size = fi.Length, Time = fi.LastWriteTime, Group = group });
                }
                part.Sort(delegate (MediaFile a, MediaFile b) { return b.Time.CompareTo(a.Time); });
                if (part.Count > max) part.RemoveRange(max, part.Count - max);
                l.AddRange(part);
            }
            catch (Exception) { }
        }

        List<MediaFile> ScanLogs(string r)
        {
            List<MediaFile> l = new List<MediaFile>();
            AddLogs(l, InstallerLogDir(r), "*.log", "Установщик", 30);
            if (r != null)
            {
                string coop = Path.Combine(r, "GAMMA Coop");
                AddLogs(l, coop, "launcher*.log", "Лаунчер", 100);
                AddLogs(l, coop, "net*.log", "Лаунчер", 100);
                AddLogs(l, Path.Combine(r, @"ANOMALY\appdata\logs"), "*.log", "Игра", 100);
                try
                {
                    string cd = Path.Combine(coop, "crash_logs");
                    if (Directory.Exists(cd))
                        foreach (string sub in Directory.GetDirectories(cd))
                        {
                            AddLogs(l, sub, "*.log", "Вылеты", 20);
                            AddLogs(l, sub, "*.txt", "Вылеты", 20);
                        }
                }
                catch (Exception) { }
            }
            l.Sort(delegate (MediaFile a, MediaFile b) { return b.Time.CompareTo(a.Time); });
            return l;
        }

        void ShowLogs(string r)
        {
            List<MediaFile> logs = ScanLogs(r);
            Page p = NewPage("ЛОГИ");
            p.Kind = "logs";
            List<object> il = new List<object>();
            p.Items = new List<string>();
            foreach (MediaFile m in logs)
            {
                p.Items.Add(m.Time.ToString("dd.MM HH:mm", Inv) + "  [" + m.Group + "] " + m.Name + "  " + FmtSize(m.Size));
                il.Add(Dict("name", m.Name, "group", m.Group, "when", m.Time.ToString("dd.MM.yyyy HH:mm", Inv), "size", FmtSize(m.Size), "path", m.Path));
            }
            if (logs.Count == 0) { p.Items = null; LW(p, "Журналов пока нет.", CText); p.Keys = "[Esc] Назад"; p.Data = Dict("items", il, "view", null); pg = p; return; }
            int loaded = -1;
            long vSize = -1; DateTime vTime = DateTime.MinValue;
            string vText = "";
            Action<int> load = delegate (int i)
            {
                loaded = i;
                MediaFile m = logs[i];
                try
                {
                    bool tr; long size;
                    vText = ReadTailText(m.Path, LogView, out tr, out size);
                    vSize = size; vTime = File.GetLastWriteTimeUtc(m.Path);
                    p.Data = Dict("items", il, "view", Dict("name", m.Name, "path", m.Path, "group", m.Group, "size", FmtSize(size), "text", vText, "truncated", tr));
                }
                catch (Exception e)
                {
                    vText = "Не получилось прочитать файл: " + e.Message;
                    vSize = -1;
                    p.Data = Dict("items", il, "view", Dict("name", m.Name, "path", m.Path, "group", m.Group, "size", FmtSize(m.Size), "text", vText, "truncated", false));
                }
            };
            load(0);
            p.Tick = delegate () { if (p.Sel != loaded && p.Sel >= 0 && p.Sel < logs.Count) load(p.Sel); };
            p.Poll = delegate ()
            {
                if (loaded < 0 || loaded >= logs.Count) return;
                try
                {
                    string f = logs[loaded].Path;
                    if (new FileInfo(f).Length != vSize || File.GetLastWriteTimeUtc(f) != vTime) load(loaded);
                }
                catch (Exception) { }
            };
            p.NextPoll = clock.Elapsed.TotalSeconds + 2;
            p.Detail = delegate (int i)
            {
                List<string> d = new List<string>();
                string[] ls = vText.Replace("\r", "").Split('\n');
                for (int k = ls.Length - 1; k >= 0 && d.Count < 3; k--) if (ls[k].Trim().Length > 0) d.Insert(0, ls[k]);
                return d;
            };
            p.OnEnter = delegate (int i) { if (i >= 0 && i < logs.Count) OpenForUser(logs[i].Path); };
            p.Hot[ConsoleKey.O] = delegate () { if (p.Sel >= 0 && p.Sel < logs.Count) ShowInFolder(logs[p.Sel].Path); };
            p.Hot[ConsoleKey.C] = delegate ()
            {
                if (p.Sel < 0 || p.Sel >= logs.Count) return;
                try
                {
                    bool tr; long size;
                    string text = ReadTailText(logs[p.Sel].Path, LogCopy, out tr, out size);
                    if (!ClipText(text)) SetMsg("Не получилось скопировать — попробуй ещё раз", CWarn, 5);
                    else if (tr) SetMsg("Файл большой: скопировал последние 2 МБ из " + FmtSize(size), COk, 5);
                    else SetMsg("Скопировал весь лог (" + FmtSize(size) + ")", COk, 4);
                }
                catch (Exception e) { SetMsg("Не прочитал файл: " + e.Message, CWarn, 6); }
            };
            p.Keys = "[↑↓] Выбор  [C] Копировать  [Enter] Открыть  [O] Открыть папку  [Esc] Назад";
            pg = p;
        }

        // ------------------------------------------------------------ -Simulate: a fake game folder
        static void MakeShot(string file, SD.Imaging.ImageFormat fmt, SD.Color c1, SD.Color c2, string text)
        {
            using (SD.Bitmap b = new SD.Bitmap(640, 360))
            {
                using (SD.Graphics g = SD.Graphics.FromImage(b))
                {
                    using (SD.Drawing2D.LinearGradientBrush br = new SD.Drawing2D.LinearGradientBrush(new SD.Rectangle(0, 0, 640, 360), c1, c2, 40f))
                        g.FillRectangle(br, 0, 0, 640, 360);
                    using (SD.Font f = new SD.Font("Segoe UI", 26f, SD.FontStyle.Bold))
                        g.DrawString(text, f, SD.Brushes.White, 24f, 140f);
                }
                b.Save(file, fmt);
            }
        }

        static void MakeMediaRoot(string d)
        {
            DateTime now = DateTime.Now;
            string sd = Path.Combine(d, @"ANOMALY\appdata\screenshots");
            Directory.CreateDirectory(sd);
            string f1 = Path.Combine(sd, "ss_sim_001.png"), f2 = Path.Combine(sd, "ss_sim_002.jpg"), f3 = Path.Combine(sd, "ss_sim_003.png"), f4 = Path.Combine(sd, "ss_sim_004.dds");
            MakeShot(f1, SD.Imaging.ImageFormat.Png, SD.Color.FromArgb(20, 80, 40), SD.Color.FromArgb(150, 200, 90), "Кордон, утро");
            MakeShot(f2, SD.Imaging.ImageFormat.Jpeg, SD.Color.FromArgb(60, 40, 90), SD.Color.FromArgb(220, 120, 80), "Свалка, вечер");
            MakeShot(f3, SD.Imaging.ImageFormat.Png, SD.Color.FromArgb(30, 60, 100), SD.Color.FromArgb(120, 170, 200), "Тёмная долина");
            File.WriteAllBytes(f4, new byte[] { 0x44, 0x44, 0x53, 0x20, 0, 0, 0, 0 });
            File.SetLastWriteTime(f1, now.AddMinutes(-2)); File.SetLastWriteTime(f2, now.AddMinutes(-20));
            File.SetLastWriteTime(f3, now.AddHours(-5)); File.SetLastWriteTime(f4, now.AddDays(-2));

            string coop = Path.Combine(d, "GAMMA Coop");
            Directory.CreateDirectory(coop);
            StringBuilder sb = new StringBuilder();
            for (int i = 1; i <= 120; i++) sb.Append("12:" + (i / 60).ToString("00") + ":" + (i % 60).ToString("00") + "  лаунчер: строка " + i + ", всё в порядке\r\n");
            File.WriteAllText(Path.Combine(coop, "launcher.log"), sb.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(coop, "net.log"), "net: хост 26.10.20.30 ответил за 24 мс\r\nnet: друг 26.11.22.33 подключён\r\n", new UTF8Encoding(false));
            string ad = Path.Combine(d, @"ANOMALY\appdata\logs");
            Directory.CreateDirectory(ad);
            StringBuilder x = new StringBuilder();
            x.Append("[12/09 21:30:11] Загрузка уровня: Кордон\r\n");
            for (int i = 1; i <= 80; i++) x.Append("* xray: проверка " + i + " — всё хорошо, текстуры загружены\r\n");
            File.WriteAllText(Path.Combine(ad, "xray_test.log"), x.ToString(), Encoding.GetEncoding(1251));
            string cr = Path.Combine(coop, @"crash_logs\20261209-101500");
            Directory.CreateDirectory(cr);
            File.WriteAllText(Path.Combine(cr, "crash.log"), "FATAL ERROR\r\n[error] Expression: пример вылета\r\n", new UTF8Encoding(false));
            string il = Path.Combine(d, "_installer_logs");
            Directory.CreateDirectory(il);
            File.WriteAllText(Path.Combine(il, "gamma_coop_sim.log"), "21:00:01  Старт установщика\r\n21:00:02  Окно запущено\r\n", new UTF8Encoding(true));
            File.SetLastWriteTime(Path.Combine(ad, "xray_test.log"), now.AddMinutes(-1));
            File.SetLastWriteTime(Path.Combine(coop, "launcher.log"), now.AddMinutes(-3));
            File.SetLastWriteTime(Path.Combine(coop, "net.log"), now.AddMinutes(-4));
            File.SetLastWriteTime(Path.Combine(cr, "crash.log"), now.AddMinutes(-30));
            File.SetLastWriteTime(Path.Combine(il, "gamma_coop_sim.log"), now.AddHours(-3));
        }

        // selftest of the media pages and the radmin status: returns the keys for the result line
        string RunMediaSim()
        {
            Action<string> em = ViewCheck;   // only the snapshot check, no frame
            string shotsOk = "no", logsOk = "no", modbOk = "no", radOk = "no";
            simClips.Clear(); simOpened.Clear(); simRadminActions.Clear();
            string old = simMediaRoot;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_media_" + Guid.NewGuid().ToString("N"));
            try
            {
                MakeMediaRoot(tmp);
                simMediaRoot = tmp;
                screen = 3; pg = null; msg = null;
                HubKey(Key(ConsoleKey.S, 's')); em("hub: [S] shots");
                bool a = pg != null && pg.Kind == "shots" && pg.Items != null && pg.Items.Count == 4 && pg.Items[0].EndsWith("ss_sim_001.png");
                HubKey(Key(ConsoleKey.C, 'c')); em("hub: [S] shots, copy first");
                bool b = simClips.Count == 1 && simClips[0] == "image:ss_sim_001.png";
                for (int i = 0; i < 3; i++) HubKey(Key(ConsoleKey.DownArrow, '\0'));
                em("hub: [S] shots, dds selected");
                HubKey(Key(ConsoleKey.C, 'c'));
                bool c = simClips.Count == 1 && msg != null && msg.Contains("DDS");
                HubKey(Key(ConsoleKey.F, 'f')); HubKey(Key(ConsoleKey.O, 'o')); HubKey(Key(ConsoleKey.Enter, '\r'));
                bool d = simOpened.Count == 3 && simOpened[0].StartsWith("select:") && simOpened[0].EndsWith("ss_sim_004.dds") && simOpened[1].EndsWith("screenshots") && simOpened[2].EndsWith("ss_sim_004.dds");
                bool snapOk = pg.Data != null && ((List<object>)pg.Data["files"]).Count == 4;
                HubKey(Key(ConsoleKey.Escape, (char)27)); em("hub: menu, after shots");
                shotsOk = (a && b && c && d && snapOk && pg == null).ToString();

                simClips.Clear(); simOpened.Clear();
                HubKey(Key(ConsoleKey.J, 'j')); em("hub: [J] logs");
                bool l1 = pg != null && pg.Kind == "logs" && pg.Items != null && pg.Items.Count == 5;
                int xi = -1;
                if (l1) for (int i = 0; i < pg.Items.Count; i++) if (pg.Items[i].Contains("xray_test.log")) xi = i;
                bool l2 = false;
                if (xi >= 0)
                {
                    while (pg.Sel < xi) HubKey(Key(ConsoleKey.DownArrow, '\0'));
                    while (pg.Sel > xi) HubKey(Key(ConsoleKey.UpArrow, '\0'));
                    PumpHub();
                    em("hub: [J] logs, xray selected");
                    Dictionary<string, object> v = pg.Data["view"] as Dictionary<string, object>;
                    string txt = v == null ? "" : (string)v["text"];
                    l2 = v != null && (string)v["name"] == "xray_test.log" && txt.Length > 0 && (Encoding.Default.CodePage != 1251 || txt.Contains("Загрузка уровня"));
                }
                HubKey(Key(ConsoleKey.C, 'c'));
                bool l3 = simClips.Count == 1 && simClips[0].StartsWith("text:") && simClips[0] != "text:0";
                HubKey(Key(ConsoleKey.O, 'o')); HubKey(Key(ConsoleKey.Enter, '\r'));
                bool l4 = simOpened.Count == 2 && simOpened[0].StartsWith("select:") && simOpened[1].EndsWith("xray_test.log");
                HubKey(Key(ConsoleKey.Escape, (char)27)); em("hub: menu, after logs");
                logsOk = (l1 && l2 && l3 && l4 && pg == null).ToString();

                simOpened.Clear();
                HubKey(Key(ConsoleKey.D, 'd')); em("hub: [D] moddb");
                modbOk = (simOpened.Count == 1 && simOpened[0] == ModdbUrl && msg != null && msg.Contains("ModDB") && pg == null).ToString();

                HubKey(Key(ConsoleKey.W, 'w')); em("hub: [W] radmin");
                Dictionary<string, object> app = BuildSnapshot()["app"] as Dictionary<string, object>;
                Dictionary<string, object> rd = app == null ? null : app["radmin"] as Dictionary<string, object>;
                radOk = (rd != null && (string)rd["state"] == "on" && (string)rd["ip"] == "26.10.20.30" && (bool)rd["gui"] && simRadminActions.Count == 1 && RadminLine() != null && RadminLine().Contains("26.10.20.30")).ToString();
            }
            catch (Exception ex) { shotsOk = logsOk = modbOk = radOk = "ошибка " + ex.Message; }
            finally
            {
                simMediaRoot = old;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
                screen = 3; pg = null; msg = null;
            }
            return "\"hubShots\":\"" + shotsOk + "\",\"hubLogs\":\"" + logsOk + "\",\"hubModdb\":\"" + modbOk + "\",\"hubRadmin\":\"" + radOk + "\"";
        }
    }
}
