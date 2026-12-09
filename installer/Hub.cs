using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace GammaCoop
{
    // background work with a progress line (searching, verifying, building); Esc cancels
    class Job
    {
        public volatile string Label = "";
        public double Pct = -1;
        public volatile bool Done, Cancel;
        public string Err;
        public object Res;
    }

    // one screen of the hub: text lines, an optional list, hotkeys
    class Page
    {
        public string Title = "";
        public List<string> Lines = new List<string>();
        public List<int> Cols = new List<int>();
        public List<string> Items;                 // optional list under the lines
        public int Sel, Scroll;
        public Func<int, List<string>> Detail;     // lines under the list for the selected item
        public string Keys = "";
        public Action<int> OnEnter;                // Enter: index of the selected item (-1 without a list)
        public Action OnEsc;                       // Esc: default is back to the menu
        public Func<string, bool> OnPath;          // [P] or Ctrl+V: the user typed / pasted a path; true = accepted
        public string PathTitle = "ПУТЬ", PathHint = "";
        public readonly Dictionary<ConsoleKey, Action> Hot = new Dictionary<ConsoleKey, Action>();
        public Action Poll;                        // called every 2 seconds while the page is open
        public double NextPoll;
        public Func<ConsoleKeyInfo, bool> OnKey;   // sees every key first; true = handled
        public Action<Page> Draw;                  // custom content inside the box (instead of lines / list)
        public Action Tick;                        // called on every frame while the page is open
        public string Kind = "generic";            // window UI: which renderer draws the page (see View.cs / ui\mock.js)
        public Dictionary<string, object> Data;    // window UI: kind-specific data
        public string PathBrowse = "";             // window UI: the path dialog gets an "Обзор…" button: folder | zip | txt
        public readonly List<string> WText = new List<string>();   // window UI: the lines as paragraphs (LW does not wrap them)
        public readonly List<int> WCols = new List<int>();
    }

    // the start menu: install / load a build / save a build / repair, and the flows behind them
    public partial class App
    {
        static readonly string[] HubItems = {
            "Установить G.A.M.M.A. с нуля (бета)",
            "Загрузить сборку — обновить игру как у друга/хоста",
            "Сохранить сборку — сделать файл для друзей",
            "Починить кооп",
            "Проверить целостность" };
        static readonly string[] HubDesc = {
            "новая установка Anomaly, G.A.M.M.A. и кооп в пустую папку",
            "найду файл сборки сам (Загрузки, LocalSend, рабочий стол) и покажу, что изменится",
            "файл с твоими модами для друзей · [H] моды для починки · [G] файл базы G.A.M.M.A. для друга",
            "поставить кооп заново из последней сборки (или применить файл починки от хоста)",
            "сверю моды со списком файлов хоста: что пропало или изменилось, и что делать" };

        int hubSel;
        Page pg;                       // current page; null = the menu
        Job job;
        Action<Job> jobDone;
        string jobTitle = "";
        bool syncJobs;                 // headless run: jobs execute inline
        bool pathRelaxed;              // the folder is a game that is already installed: the strict "latin, no spaces" rule does not apply
        bool hEdit;
        string hEditTitle = "", hEditHint = "", hEditLabel = "Путь: ", hEditBrowse = "";
        int editSeq;                   // window UI: grows whenever the text of a path dialog is replaced from outside (open, paste), so the page knows to refill the input
        Func<string, bool> hEditOk;
        string hRoot, loadFile, loadRoot;
        bool loadAuto, hAuto;          // load_request.txt had "auto": apply a new build without asking, then start the launcher
        bool hAutoStay;                // a friend's «Обновиться от хоста»: the same auto apply, but afterwards the window stays (the game starts with [F5])
        Func<string, bool> autoLaunchHook;   // tests: instead of starting the launcher
        string hBaseHint = "";         // [2] diff screen: where the GAMMA base will come from (computed with the diff)
        PackInfo hPack;
        PackPlan hPlan;
        bool hPreset;                  // the build file came from the launcher: "back" goes to the menu
        bool hCoopProfile = true;      // [P] on the diff screen: build goes to the GAMMA Coop profile (true) or the current one
        bool hTakeKeys;                // [B] on the diff screen: also take the sender's key bindings
        bool simSame, simGammaDiff, simNoList;    // simulation switches for the diff screen (simNoList: no CLI list of installed mods -> no [U])

        const string SimRoot = @"D:\GAMES\STALKER_GAMMA";

        // ------------------------------------------------------------ jobs
        void RunJob(string title, Func<Job, object> work, Action<Job> done)
        {
            Job j = new Job();
            job = j; jobTitle = title; jobDone = done; pg = null;
            ThreadStart body = delegate ()
            {
                try { j.Res = work(j); }
                catch (Exception e) { j.Err = e.Message; Log("Задача «" + title + "»: " + e); }
                j.Done = true;
            };
            if (syncJobs) { body(); PumpJob(); return; }
            Thread th = new Thread(body);
            th.IsBackground = true;
            th.Start();
        }

        void PumpJob()
        {
            if (job == null || !job.Done) return;
            Job j = job;
            Action<Job> d = jobDone;
            job = null; jobDone = null;
            if (d != null) d(j);
        }

        // the launcher drops <appDir>\load_request.txt while this window is already open: every 2 s, when the app is idle on the hub, take it like at start-up
        string reqDir;                 // tests: a folder instead of appDir (in -Simulate the real one is never polled)
        double reqPollAt;
        string reqSkipKey;             // the request file that could not be deleted (path + mtime): not retried
        Action<string, string> startLoadHook;   // tests: instead of StartLoad
        bool HubIdle() { return screen == 3 && pg == null && job == null && !hEdit && !movingNow && !hAuto; }

        // true = a request was taken and the load started
        bool PollLoadRequest()
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now < reqPollAt) return false;
            reqPollAt = now + 2;
            if (simulate && reqDir == null) return false;
            try
            {
                string req = Path.Combine(reqDir ?? appDir, "load_request.txt");
                if (!File.Exists(req) || !HubIdle()) return false;
                string key = req + "|" + File.GetLastWriteTimeUtc(req).Ticks;
                if (key == reqSkipKey) return false;
                loadFile = null;
                try { ReadLoadRequest(reqDir ?? appDir, req); }
                catch (Exception e) { reqSkipKey = key; Log("load_request.txt не удалился (" + e.Message + ") — больше не трогаю этот файл"); return false; }
                if (loadFile == null) return false;
                Log("Новая сборка от лаунчера: " + loadFile);
                if (startLoadHook != null) startLoadHook(loadFile, loadRoot); else StartLoad(loadFile, loadRoot);
                return true;
            }
            catch (Exception e) { Log("load_request.txt: " + e.Message); return false; }
        }

        void PumpHub()
        {
            PumpJob();
            PollLoadRequest();
            UpdatePump();
            if (hStuckLoad && eng != null && eng.Load)
            {
                if (eng.Phase == Phase.Failed) hStuckLoad = false;
                else if (eng.Phase == Phase.Done) { hStuckLoad = false; FinishStuckLoad(hRoot, eng.CheckRes); }
            }
            if (hAuto && eng != null && eng.Load)
            {
                if (eng.Phase == Phase.Failed) { hAuto = false; hAutoStay = false; }
                else if (eng.Phase == Phase.Done)
                {
                    hAuto = false;
                    AutoLoadDone(eng.CheckRes);
                }
            }
            SyncResult sr = syncRes;
            if (sr != null && clock.Elapsed.TotalSeconds >= msgUntil) { syncRes = null; ShowSync(sr); }
            Page p = pg;
            if (p != null && p.Tick != null) p.Tick();
            if (p != null && p.Poll != null)
            {
                double now = clock.Elapsed.TotalSeconds;
                if (now >= p.NextPoll) { p.NextPoll = now + 2; p.Poll(); }
            }
        }

        // the automatic load is applied: the launcher's request starts the launcher and leaves, a friend's update from the host stays in the window
        void AutoLoadDone(IntegrityResult cr)
        {
            bool stay = hAutoStay;
            hAutoStay = false;
            if (stay) { Log("Автозагрузка (от хоста): сборка применена, остаюсь в установщике"); return; }
            if (cr == null || cr.Ok) { Log("Автозагрузка: сборка применена, запускаю лаунчер"); StartLauncherAndQuit(hRoot); }
            else Log("Автозагрузка: проверка целостности нашла проблемы — остаюсь в установщике");
        }

        void HubInit()
        {
            hubSel = 0;
            StartRadminWatch();
            StartTeamWatch();
            StartUpdateCheck();
            if (simulate) CleanOldSimDirs();
            if (!simulate && !Resumable() && ((fstate == FolderState.Ours && fprog != null && fprog.Finished) || fstate == FolderState.ExistingGamma)) hubSel = 1;
            CrashCheck();
            RefreshHubCache();
        }

        // ------------------------------------------------------------ [L] Вылеты
        readonly HashSet<string> crashChecked = new HashSet<string>();
        string simCrashRoot;           // -Simulate: a fake game folder with fake dumps / logs

        // the game folder the hub already knows (null = none; the simulation never looks at a real folder)
        string KnownRoot()
        {
            if (simulate) return simCrashRoot;
            if (!string.IsNullOrEmpty(hRoot) && Finder.IsGammaRoot(hRoot)) return hRoot;
            if (!string.IsNullOrEmpty(root) && Finder.IsGammaRoot(root)) return root;
            return null;
        }

        // once per game folder and hub run: save the dumps / logs the game left, tell how many
        void CrashCheck()
        {
            try
            {
                string r = KnownRoot();
                if (r == null || !crashChecked.Add(r.ToLowerInvariant())) return;
                string last;
                int n = CrashLogs.Collect(r, out last);
                Log("Вылеты: сохранено " + n + (n > 0 ? ", " + last : ""));
                if (n > 0) SetMsg("Сохранено вылетов: " + n + " — смотри [L]", CWarn, 8);
                StartSyncNotice(r);
                StartVoiceFw(r);
            }
            catch (Exception e) { Log("Вылеты: " + e.Message); }
        }

        // the game against the build both players should be on: checked in the background, the result shows up as a one-line message
        volatile SyncResult syncRes;

        void StartSyncNotice(string r)
        {
            hubSync = null;
            if (syncJobs) { ShowSync(SyncCheck.Run(r)); return; }
            Thread th = new Thread(delegate () { syncRes = SyncCheck.Run(r); });
            th.IsBackground = true;
            th.Start();
        }

        // the firewall rule for the proximity voice helper, in the background (the hub runs as admin)
        void StartVoiceFw(string r)
        {
            if (syncJobs) { Coop.EnsureVoiceFirewall(r, simulate, Log); return; }
            Thread th = new Thread(delegate () { Coop.EnsureVoiceFirewall(r, simulate, Log); });
            th.IsBackground = true;
            th.Start();
        }

        void ShowSync(SyncResult s)
        {
            Log("Сверка со сборкой: роль " + (s.Role.Length > 0 ? s.Role : "-") + (s.NoReference ? ", сборки для сверки нет" : "") + ", модов " + s.ModsChecked + ", отличий " + s.Problems.Count
                + (s.Problems.Count > 0 ? " (" + s.Summary(5) + ")" : "") + ", " + s.Seconds.ToString("0.0", Inv) + " с" + (s.Error.Length > 0 ? ", ошибка: " + s.Error : ""));
            if (s.Problems.Count == 0)
            {
                if (!s.NoReference && s.Error.Length == 0) hubSync = new string[] { "ok", s.Role == "host" ? "Моды совпадают с последней сохранённой сборкой ✓" : "Игра совпадает со сборкой хоста ✓" };
                RefreshHubCache();
                return;
            }
            hubSync = new string[] { "warn", s.Role == "host" ? "Моды изменились после последней сборки (" + s.Problems.Count + ") — сделай новую [3]" : "Игра отличается от сборки хоста (" + s.Problems.Count + " модов) — смотри [5]" };
            RefreshHubCache();
            if (s.Role == "host") SetMsg("Моды изменились после последней сборки (" + s.Problems.Count + ") — сделай новую [3]", CWarn, 12);
            else SetMsg("Игра отличается от сборки хоста (" + s.Problems.Count + " модов) — смотри [5]", CWarn, 12);
        }

        void StartCrashes()
        {
            string r = KnownRoot();
            if (r != null) { ShowCrashes(r); return; }
            PickRoot(null, delegate (string pr) { hRoot = pr; ShowCrashes(pr); });
        }

        void ShowCrashes(string r)
        {
            string last;
            CrashLogs.Collect(r, out last);
            List<string[]> list = CrashLogs.List(r);
            Page p = NewPage("ВЫЛЕТЫ");
            p.Kind = "crashes";
            LW(p, "Сохраняются сюда: " + Path.Combine(r, @"GAMMA Coop\crash_logs"), CMuted);
            if (!File.Exists(Path.Combine(r, "GAMMA Coop.exe")))
                LW(p, "Логи сохраняются, когда открыт этот хаб или ярлык GAMMA Coop. Запускай игру через ярлык GAMMA Coop — тогда лог сохранится сразу после вылета.", CWarn);
            L(p, "", CText);
            if (list.Count == 0) L(p, "Вылетов не найдено", CText);
            else
            {
                p.Items = new List<string>();
                foreach (string[] c in list) p.Items.Add(c[1] + "  " + (c[2].Length > 0 ? c[2] : "причина не определена"));
                p.OnEnter = delegate (int i) { if (i >= 0 && i < list.Count) OpenInExplorer(list[i][0]); };
                p.Hot[ConsoleKey.O] = delegate () { if (p.Sel >= 0 && p.Sel < list.Count) OpenInExplorer(list[p.Sel][0]); };
            }
            p.Keys = list.Count == 0 ? "[Esc] Назад" : "[↑↓] Выбор   [Enter/O] Открыть папку   [Esc] Назад";
            pg = p;
        }

        void HubHome()
        {
            hAuto = false; hAutoStay = false;
            if (job != null) job.Cancel = true;
            job = null; jobDone = null; pg = null; hEdit = false; pathRelaxed = false;
            screen = 3;
            if (pendRoot != null) { try { if (!UpdateGuard.Pending(pendRoot)) pendRoot = null; } catch (Exception) { pendRoot = null; } }
            CrashCheck();
            RefreshHubCache();
        }

        // ------------------------------------------------------------ page helpers
        static Page NewPage(string title) { Page p = new Page(); p.Title = title; return p; }
        static void L(Page p, string text, int c) { p.Lines.Add(text); p.Cols.Add(c); p.WText.Add(text); p.WCols.Add(c); }
        static void LW(Page p, string text, int c) { p.WText.Add(text); p.WCols.Add(c); foreach (string s in Wrap(text, 88)) { p.Lines.Add(s); p.Cols.Add(c); } }

        // window UI: page data as a dictionary (key, value, key, value, ...)
        static Dictionary<string, object> Dict(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        void InfoPage(string title, int c, params string[] lines)
        {
            Page p = NewPage(title);
            p.Kind = c == CBad ? "error" : "info";
            foreach (string s in lines) { if (s.Length == 0) L(p, "", CText); else LW(p, s, c); }
            p.Keys = "[Enter] В меню";
            p.OnEnter = delegate (int i) { HubHome(); };
            pg = p;
        }

        void ErrorPage(string title, string text)
        {
            Page p = NewPage(title);
            p.Kind = "error";
            foreach (string raw in FriendlyError(text).Replace("\r", "").Split('\n')) { if (raw.Trim().Length > 0) LW(p, raw.Trim(), CBad); }
            L(p, "", CText);
            L(p, "Ничего не изменено.", CText);
            p.Keys = "[Enter] В меню";
            p.OnEnter = delegate (int i) { HubHome(); };
            pg = p;
        }

        // ------------------------------------------------------------ keys
        void HubKey(ConsoleKeyInfo k)
        {
            if (job != null)
            {
                if (k.Key == ConsoleKey.Escape && !movingNow) { Log("Задача отменена"); HubHome(); }   // a move is not stopped by a key: files are half way
                return;
            }
            if (hEdit) { HubEditKey(k); return; }
            if (pg != null) { PageKey(k); return; }
            switch (k.Key)
            {
                case ConsoleKey.UpArrow: hubSel = (hubSel + HubItems.Length - 1) % HubItems.Length; break;
                case ConsoleKey.DownArrow: hubSel = (hubSel + 1) % HubItems.Length; break;
                case ConsoleKey.D1: case ConsoleKey.NumPad1: HubEnter(0); break;
                case ConsoleKey.D2: case ConsoleKey.NumPad2: HubEnter(1); break;
                case ConsoleKey.D3: case ConsoleKey.NumPad3: HubEnter(2); break;
                case ConsoleKey.D4: case ConsoleKey.NumPad4: HubEnter(3); break;
                case ConsoleKey.D5: case ConsoleKey.NumPad5: HubEnter(4); break;
                case ConsoleKey.H: StartRepairHelper(); break;
                case ConsoleKey.G: StartBaseHelper(); break;
                case ConsoleKey.K: StartKeys(); break;
                case ConsoleKey.V: StartGfx(); break;
                case ConsoleKey.L: StartCrashes(); break;
                case ConsoleKey.C: StartChars(); break;
                case ConsoleKey.S: StartShots(); break;
                case ConsoleKey.J: StartLogs(); break;
                case ConsoleKey.D: OpenModdb(); break;
                case ConsoleKey.W: RadminKey(); break;
                case ConsoleKey.T: StartTeam(); break;
                case ConsoleKey.A: StartAch(); break;
                case ConsoleKey.U: UpdateKey(); break;
                case ConsoleKey.M: StartAddMod(); break;
                case ConsoleKey.N: StartSettings(); break;
                case ConsoleKey.P: StartPlayProfile(); break;
                case ConsoleKey.F5: LaunchGame(); break;
                case ConsoleKey.R: if (pendRoot != null) ShowPending(pendRoot); break;
                case ConsoleKey.Enter: HubEnter(hubSel); break;
                case ConsoleKey.Q:
                case ConsoleKey.Escape: Log("Выход (клавиша)"); quit = true; break;
            }
        }

        void PageKey(ConsoleKeyInfo k)
        {
            Page p = pg;
            if (p.OnKey != null && p.OnKey(k)) return;
            if (IsPaste(k) && p.OnPath != null)
            {
                string pt = PasteText();
                if (pt.Length == 0) SetMsg("Буфер обмена пуст или недоступен", CWarn, 3);
                else OpenEdit(p.PathTitle, p.PathHint, pt, p.OnPath, "Путь: ", p.PathBrowse);
                return;
            }
            if (p.Items != null && p.Items.Count > 0)
            {
                if (k.Key == ConsoleKey.UpArrow && p.Sel > 0) { p.Sel--; return; }
                if (k.Key == ConsoleKey.DownArrow && p.Sel < p.Items.Count - 1) { p.Sel++; return; }
            }
            if (k.Key == ConsoleKey.Enter) { if (p.OnEnter != null) p.OnEnter(p.Items != null ? p.Sel : -1); return; }
            if (k.Key == ConsoleKey.Escape) { if (p.OnEsc != null) p.OnEsc(); else HubHome(); return; }
            if (k.Key == ConsoleKey.P && p.OnPath != null) { OpenEdit(p.PathTitle, p.PathHint, "", p.OnPath, "Путь: ", p.PathBrowse); return; }
            Action a;
            if (p.Hot.TryGetValue(k.Key, out a)) a();
        }

        void OpenEdit(string title, string hint, string text, Func<string, bool> ok) { OpenEdit(title, hint, text, ok, "Путь: ", ""); }

        void OpenEdit(string title, string hint, string text, Func<string, bool> ok, string label) { OpenEdit(title, hint, text, ok, label, ""); }

        // browse: window UI only, which native dialog the "Обзор…" button opens (folder | zip | txt | "" = none)
        void OpenEdit(string title, string hint, string text, Func<string, bool> ok, string label, string browse)
        {
            hEditLabel = label; hEditBrowse = browse;
            hEdit = true; hEditTitle = title; hEditHint = hint; hEditOk = ok;
            ed.Open(text); lastCharT = -1; editScroll = 0; editSeq++;
        }

        void HubEditKey(ConsoleKeyInfo k)
        {
            if (IsPaste(k))
            {
                string pt = PasteText();
                if (pt.Length == 0) SetMsg("Буфер обмена пуст или недоступен", CWarn, 3);
                else { ed.Replace(pt); lastCharT = -1; editSeq++; }
                return;
            }
            if (k.Key == ConsoleKey.Escape) { hEdit = false; return; }
            if (k.Key == ConsoleKey.Enter)
            {
                if (clock.Elapsed.TotalSeconds - lastCharT < 0.05) return;   // a line break inside a pasted burst
                string p = ed.Text.Trim().Trim('"', '\'').Trim().TrimEnd('\\');
                Func<string, bool> ok = hEditOk;
                hEdit = false;
                if (ok != null && !ok(p)) hEdit = true;
                return;
            }
            bool ctrl = (k.Modifiers & ConsoleModifiers.Control) != 0;
            bool shift = (k.Modifiers & ConsoleModifiers.Shift) != 0;
            if (ctrl && k.Key == ConsoleKey.A) ed.SelectAll();
            else if (k.KeyChar == (char)127 || k.KeyChar == (char)23) ed.WordBackspace();
            else if (k.Key == ConsoleKey.Backspace) { if (ctrl) ed.WordBackspace(); else ed.Backspace(); }
            else if (k.Key == ConsoleKey.Delete) ed.Delete();
            else if (k.Key == ConsoleKey.LeftArrow) ed.Left(shift, ctrl);
            else if (k.Key == ConsoleKey.RightArrow) ed.Right(shift, ctrl);
            else if (k.Key == ConsoleKey.Home) ed.MoveTo(0, shift);
            else if (k.Key == ConsoleKey.End) ed.MoveTo(ed.Text.Length, shift);
            else if (k.KeyChar == '"') { lastCharT = clock.Elapsed.TotalSeconds; }
            else if (k.KeyChar >= ' ' && k.KeyChar != (char)127) { ed.Insert(k.KeyChar); lastCharT = clock.Elapsed.TotalSeconds; }
        }

        // ------------------------------------------------------------ drawing
        void DrawHub(double t)
        {
            double now = clock.Elapsed.TotalSeconds;
            string rl = ResumeLine();
            if (pendRoot != null && pg == null && job == null) { string pw = "Обновление не закончено — [R] вернуть моды как были"; Markup((W - pw.Length) / 2, 21, pw, CBad); }
            else if (rl != null && pg == null && job == null) Markup((W - Math.Min(rl.Length, W - 2)) / 2, 21, Trunc(rl, W - 2), fprog.Finished ? COk : CWarn);
            string keys;
            if (job != null) { DrawJob(t); keys = "[Esc] Отмена"; }
            else if (pg != null) { DrawPage(pg); keys = pg.Keys; }
            else
            {
                DrawMenu();
                keys = "[1-5] Пункт [H] Чинить [G] База [K] Клавиши [V] Графика [L] Вылеты [P] Профиль [F5] Играть [Q] Выход";
                // the Radmin VPN status in the top border of the menu ([W] starts / downloads it); the media keys in the free row above it
                string rdl = RadminLine();
                RadminInfo rdi = RadminNow();
                if (rdl != null) Markup(94 - rdl.Length - 2, 22, " " + rdl + " ", rdi.State == "on" ? COk : (rdi.State == "off" ? CWarn : CMuted));
                string mk = "[C] Сейвы [S] Скриншоты [J] Логи [D] ModDB [W] VPN [M] Мод [N] Настройки [T] Команда [A] Достижения";
                if (pendRoot == null && rl == null) Markup((W - mk.Length) / 2, 21, mk, CMuted);
                if (UpAvail()) Markup(20, 22, " Вышла " + upCheck.Latest + " — [U] обновить ", COk);
            }
            if (hEdit) keys = "[Enter] Дальше   [Ctrl+V] Заменить путь   [Esc] Отмена";
            if (msg != null && now < msgUntil && !hEdit) PutC(34, msg, msgColor);
            else Markup((W - keys.Length) / 2, 34, keys, CMuted);
            PutC(35, "Ctrl + плюс / Ctrl + минус — крупнее/мельче", CDim);
            if (hEdit) DrawHubEdit(t, now);
        }

        void DrawMenu()
        {
            Box(3, 22, 96, 33, "ЧТО ДЕЛАЕМ");
            for (int i = 0; i < HubItems.Length; i++)
            {
                int y = 23 + i * 2;
                bool sel = i == hubSel;
                Put(5, y, sel ? "▸" : " ", Tone[5]);
                Markup(7, y, "[" + (i + 1) + "] " + HubItems[i], sel ? Tone[7] : CText);
                Put(11, y + 1, HubDesc[i], sel ? CMuted : CDim);
            }
            Put(5, 33, " " + Trunc("Оригинал: " + Official.Where + " · чужие копии — на свой риск", 86) + " ", CDim);   // in the bottom border: no room for a line
        }

        void DrawJob(double t)
        {
            Box(3, 22, 96, 28, "ЖДИ");
            Put(5, 24, Spin[(int)(t * 12) % Spin.Length].ToString(), Tone[5]);
            Put(7, 24, Trunc(jobTitle, 86), CText);
            Job j = job;
            double f = j.Pct;
            if (f >= 0) { Bar(7, 26, 70, f, Tone[5]); Put(79, 26, ((int)(f * 100)).ToString(Inv) + "%", CText); }
            else
            {
                Put(7, 26, new string('░', 70), CDim);
                Put(7 + (int)(t * 14) % 66, 26, "████", Tone[4]);
            }
            string lb = j.Label;
            if (lb != null && lb.Length > 0) Put(7, 27, Trunc(lb, 86), CMuted);
        }

        void DrawPage(Page p)
        {
            Box(3, 22, 96, 33, p.Title);
            if (p.Draw != null) { p.Draw(p); return; }
            int y = 23;
            for (int i = 0; i < p.Lines.Count && y <= 32; i++) Put(5, y++, Trunc(p.Lines[i], 90), p.Cols[i]);
            if (p.Items != null && p.Items.Count > 0)
            {
                int win = Math.Min(p.Items.Count, 5);
                if (p.Sel < p.Scroll) p.Scroll = p.Sel;
                if (p.Sel >= p.Scroll + win) p.Scroll = p.Sel - win + 1;
                for (int i = p.Scroll; i < p.Scroll + win && y <= 32; i++)
                {
                    bool sel = i == p.Sel;
                    Put(5, y, sel ? "▸" : " ", Tone[5]);
                    Put(7, y, Trunc(p.Items[i], 88), sel ? Tone[7] : CText);
                    y++;
                }
                if (p.Items.Count > win && y <= 32) { Put(7, y, "(" + (p.Sel + 1) + " из " + p.Items.Count + ")", CDim); y++; }
                if (p.Detail != null)
                {
                    y++;
                    foreach (string s in p.Detail(p.Sel)) { if (y > 32) break; Put(7, y++, Trunc(s, 88), CMuted); }
                }
            }
        }

        void DrawHubEdit(double t, double now)
        {
            string h1 = hEditHint;
            int bw = Math.Max(h1.Length, 66) + 6, x1 = (W - bw) / 2;
            Fill(x1, 14, x1 + bw, 20);
            Box(x1, 14, x1 + bw, 20, hEditTitle);
            Put(x1 + 3, 15, h1, CMuted);
            Put(x1 + 3, 16, "Ctrl+V — заменить путь · Ctrl+A — выделить всё · Esc — отмена", CMuted);
            if (msg != null && now < msgUntil) Put(x1 + 3, 19, Trunc(msg, bw - 6), msgColor);
            string pre = hEditLabel;
            Put(x1 + 3, 18, pre, CMuted);
            int fx = x1 + 3 + pre.Length, fw = bw - 6 - pre.Length;
            if (ed.Pos < editScroll) editScroll = ed.Pos;
            if (ed.Pos > editScroll + fw - 1) editScroll = ed.Pos - fw + 1;
            if (editScroll < 0) editScroll = 0;
            string vis = ed.Text.Substring(editScroll, Math.Min(fw, ed.Text.Length - editScroll));
            Put(fx, 18, vis, CText);
            if (ed.HasSel)
            {
                int a = Math.Max(ed.SelStart, editScroll), b = Math.Min(ed.SelEnd, editScroll + vis.Length);
                if (b > a) PutBg(fx + a - editScroll, 18, ed.Text.Substring(a, b - a), Tone[0], Tone[5]);
            }
            else if (((int)(t * 2)) % 2 == 0)
            {
                int cx = ed.Pos - editScroll;
                if (cx < vis.Length) PutBg(fx + cx, 18, vis.Substring(cx, 1), Tone[0], Tone[7]);
                else Put(fx + cx, 18, "█", Tone[7]);
            }
        }

        // ------------------------------------------------------------ menu actions
        void HubEnter(int i)
        {
            hubSel = i;
            Log("Меню: пункт " + (i + 1));
            if (i == 0)
            {
                int have = (!simulate || loadGuardTest) ? WorkingInstallMods(root) : -1;
                if (have >= 0) { ShowReinstallConfirm(root, have); return; }
                pathRelaxed = false; RefreshFolder(); screen = 0;
            }
            else if (i == 1) StartLoad(null, null);
            else if (i == 2) StartSave();
            else if (i == 3) StartRepairHub();
            else StartIntegrity();
        }

        // the folder already holds a working install and no unfinished one: installed.json, or ModOrganizer.exe + more than 500 mod folders.
        // The number of mod folders, -1 = not a working install (empty, unfinished, ...)
        static int WorkingInstallMods(string r)
        {
            try
            {
                if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) return -1;
                ProgressFile pf = ProgressFile.Load(r);
                if (pf != null && !pf.Finished) return -1;
                string mods = Path.Combine(r, @"GAMMA\mods");
                int n = Directory.Exists(mods) ? Directory.GetDirectories(mods).Length : 0;
                if (File.Exists(Coop.InstalledJson(r)) || (File.Exists(Path.Combine(r, @"GAMMA\ModOrganizer.exe")) && n > 500)) return n;
            }
            catch (Exception) { }
            return -1;
        }

        // [1] on a working install: the safe choice is the main one
        void ShowReinstallConfirm(string r, int mods)
        {
            Page p = NewPage("ИГРА УЖЕ УСТАНОВЛЕНА");
            p.Kind = "info";
            LW(p, "Игра уже установлена в " + r + ". Переустановка заново проверит все ~" + (mods > 0 ? mods : 437) + " модов на ModDB (долго, ModDB может временно ограничить). Для игры просто нажми «Запустить G.A.M.M.A.». Всё равно переустановить?", CWarn);
            p.Keys = "[Enter] Не переустанавливать   [F5] Запустить G.A.M.M.A.   [Y] Всё равно переустановить";
            p.OnEnter = delegate (int i) { HubHome(); };
            p.Hot[ConsoleKey.F5] = delegate () { LaunchGame(); };
            p.Hot[ConsoleKey.Y] = delegate () { Log("Переустановка заново: подтверждена"); pg = null; pathRelaxed = false; RefreshFolder(); screen = 0; };
            pg = p;
        }

        // ------------------------------------------------------------ finding the game folder
        void PickRoot(string preset, Action<string> next)
        {
            if (preset != null && (simulate || Finder.IsGammaRoot(preset))) { next(preset.TrimEnd('\\')); return; }
            RunJob("Ищу папку с игрой (там, где лежат GAMMA и ANOMALY)…", delegate (Job j)
            {
                if (simulate) { SimWork(j, "проверяю диски", 600); return new List<string>(new string[] { SimRoot }); }
                return Finder.FindGammaRoots();
            }, delegate (Job j)
            {
                List<string> r = j.Res as List<string>;
                if (r == null || r.Count == 0) AskRoot(next, "Не нашёл папку с игрой — укажи её сам.");
                else if (r.Count == 1) { Log("Папка с игрой: " + r[0]); next(r[0]); }
                else ShowRootList(r, next);
            });
        }

        Func<string, bool> RootCheck(Action<string> next)
        {
            return delegate (string p)
            {
                if (!Finder.IsGammaRoot(p)) { SetMsg("Здесь нет GAMMA\\ModOrganizer.exe и ANOMALY\\bin", CWarn, 5); return false; }
                next(p);
                return true;
            };
        }

        const string RootHint = @"Введи путь к папке, где лежат GAMMA и ANOMALY, например D:\GAMES\STALKER_GAMMA";

        void AskRoot(Action<string> next, string why)
        {
            Page p = NewPage("ПАПКА С ИГРОЙ");
            LW(p, why, CWarn);
            L(p, "", CText);
            LW(p, @"Нужна папка, внутри которой лежат GAMMA и ANOMALY (например D:\GAMES\STALKER_GAMMA).", CText);
            p.OnPath = RootCheck(next); p.PathTitle = "ПАПКА С ИГРОЙ"; p.PathHint = RootHint; p.PathBrowse = "folder";
            p.Kind = "askRoot";
            p.Keys = "[P] Ввести путь   [Ctrl+V] Вставить путь   [Esc] Назад";
            pg = p;
            OpenEdit(p.PathTitle, p.PathHint, "", p.OnPath, "Путь: ", "folder");
        }

        void ShowRootList(List<string> roots, Action<string> next)
        {
            Page p = NewPage("ПАПКА С ИГРОЙ");
            L(p, "Нашёл несколько папок с игрой — выбери нужную:", CText);
            L(p, "", CText);
            p.Items = roots;
            p.OnEnter = delegate (int i) { Log("Папка с игрой: " + roots[i]); next(roots[i]); };
            p.OnPath = RootCheck(next); p.PathTitle = "ПАПКА С ИГРОЙ"; p.PathHint = RootHint; p.PathBrowse = "folder";
            p.Kind = "rootList";
            p.Keys = "[↑↓] Выбрать   [Enter] Эта папка   [P] Другой путь   [Esc] Назад";
            pg = p;
        }

        // simulation: fake progress so that the screens can be looked at
        void SimWork(Job j, string label, int ms)
        {
            j.Label = label;
            if (syncJobs) { j.Pct = 1; return; }
            for (int i = 1; i <= 10 && !j.Cancel; i++) { j.Pct = i / 10.0; Thread.Sleep(ms / 10); }
        }

        // ------------------------------------------------------------ [3] Сохранить сборку
        string SaveDir()
        {
            string d = Finder.DesktopDir();
            if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d;
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        PackInfo SimPack()
        {
            PackInfo p = new PackInfo();
            p.Path = @"C:\Users\Player\Downloads\GAMMA_Coop_build_20261126-1405.zip";
            p.Build = Coop.BuildName; p.AppVersion = Coop.CurrentVersion; p.Created = "2026-11-26T09:05:00Z"; p.CreatedUtc = new DateTime(2026, 11, 26, 9, 5, 0, DateTimeKind.Utc);
            p.BuildId = "3fa91c07be42"; p.Source = "HOST-PC"; p.Format = 2; p.HasKeybinds = true; p.Size = 214748364; p.Where = "Загрузки";
            p.Mods.AddRange(new string[] { "xrRazom Co-op", "Faction-Based Voiced Actor", "Discord RPC", "GAMMA Coop - Silent Inspect Voice", "xrRazom - Saiga M2 world position fix" });
            p.Gamma["Stalker_GAMMA"] = "ab0f743af42a3b3b0b0ee853b3676f5189f7f0d0";
            return p;
        }

        void StartSave()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                if (!simulate) WriteLastRoot(r);
                PickSaveProfile(r);
            });
        }

        // which MO2 profile the build is made from: the one selected in MO2 is preselected
        List<string> simProfiles;      // -Simulate: the fake profile list (renames change it)

        void PickSaveProfile(string r)
        {
            string gamma = Path.Combine(r, "GAMMA");
            if (simulate && simProfiles == null) simProfiles = new List<string>(new string[] { "G.A.M.M.A", "GAMMA Coop", "GAMMA COOP STABLE" });
            List<string> profs = simulate ? new List<string>(simProfiles) : Coop.Profiles(gamma);
            string active = simulate ? "GAMMA Coop" : Coop.ActiveProfile(gamma);
            if (profs.Count <= 1) { SaveFromProfile(r, profs.Count == 1 ? profs[0] : active); return; }
            Page p = NewPage("СОХРАНИТЬ СБОРКУ — ИЗ КАКОГО ПРОФИЛЯ");
            p.Kind = "profilePick";
            LW(p, "Выбери профиль MO2, моды которого получат друзья. Сейчас в MO2 выбран: «" + active + "».", CText);
            L(p, "", CText);
            p.Items = new List<string>();
            foreach (string n in profs) p.Items.Add(n + (string.Equals(n, active, StringComparison.OrdinalIgnoreCase) ? "   ← выбран в MO2" : ""));
            int ai = profs.FindIndex(delegate (string n) { return string.Equals(n, active, StringComparison.OrdinalIgnoreCase); });
            p.Sel = ai >= 0 ? ai : 0;
            p.OnEnter = delegate (int i) { if (i >= 0 && i < profs.Count) SaveFromProfile(r, profs[i]); };
            p.Keys = "[↑↓] Выбрать   [Enter] Собрать из этого профиля   [Esc] Назад";
            pg = p;
        }

        // [R] on the "build ready" screen: renames the profile the build was made from (the build file itself does not change)
        void RenameSavedProfile(string r, string old, Action<string> done)
        {
            OpenEdit("ПЕРЕИМЕНОВАТЬ ПРОФИЛЬ «" + old + "»", "Латиница, цифры, пробел, . - _ ( ). Mod Organizer должен быть закрыт. Сборка не меняется.", old, delegate (string nn)
            {
                nn = (nn ?? "").Trim();
                string err;
                if (simulate)
                {
                    err = nn.Length == 0 ? "имя пустое" : null;
                    if (err == null && simProfiles != null && simProfiles.IndexOf(old) >= 0) simProfiles[simProfiles.IndexOf(old)] = nn;
                }
                else
                {
                    try { err = Coop.RenameProfile(r, old, nn, Log); }
                    catch (Exception e) { err = e.Message; }
                }
                if (err != null) { SetMsg("Не переименовал: " + err, CWarn, 6); return false; }
                SetMsg("Профиль переименован: «" + old + "» → «" + nn + "»", COk, 5);
                done(nn);
                return true;
            }, "Имя: ");
        }

        void SaveFromProfile(string r, string profile)
        {
            {
                if (profile != null) Log("Сборка из профиля: " + profile);
                string outDir = SaveDir();
                string outZip = Path.Combine(outDir, Coop.NewBuildName(profile));
                RunJob("Собираю сборку из твоей игры (файлы игры только читаются)…", delegate (Job j)
                {
                    if (simulate) { SimWork(j, "сжимаю файлы: 1200 / 1743", 1500); return new object[] { SimPack(), 1743 }; }
                    string res = Coop.Build(r, outZip, Log, Path.Combine(appDir, "passport"),
                        delegate (double f, string w) { j.Pct = f; j.Label = w; }, delegate () { return j.Cancel; }, profile, appDir);
                    PackInfo pk = Coop.Probe(outZip);
                    if (pk == null) throw new Exception("собранный файл не открывается: " + outZip);
                    SyncCheck.SetLastSaved(r, outZip);
                    return new object[] { pk, int.Parse(res.Split('|')[0], Inv) };
                }, delegate (Job j)
                {
                    if (j.Err != null) { ErrorPage("Не получилось собрать сборку", j.Err); return; }
                    object[] o = (object[])j.Res;
                    ShowSaved((PackInfo)o[0], (int)o[1], r, profile, true);
                });
            }
        }

        void ShowSaved(PackInfo pk, int files, string r, string profile, bool first)
        {
            if (first) Log("Сборка сохранена: " + pk.Path + ", " + pk.Mods.Count + " модов, id " + pk.BuildId);
            Page p = NewPage("СБОРКА ГОТОВА");
            p.Kind = "saved";
            p.Data = Dict("path", pk.Path, "profile", profile ?? "", "sizeMb", Mb(pk.Size), "files", files, "id", pk.BuildId, "hasFiles", pk.HasFiles, "mods", pk.Mods.ToArray());
            L(p, "✓ Файл сборки сохранён", COk);
            LW(p, pk.Path, Tone[7]);
            if (!string.IsNullOrEmpty(profile)) L(p, "Из профиля MO2: «" + profile + "»   ([R] — переименовать его, сборка не изменится)", CText);
            L(p, "Размер " + Mb(pk.Size) + " МБ · файлов " + files + " · id " + pk.BuildId + (pk.HasFiles ? " · список файлов модов есть ✓" : ""), CMuted);
            LW(p, "Моды (" + pk.Mods.Count + "): " + string.Join(", ", pk.Mods.ToArray()), CText);
            L(p, "", CText);
            LW(p, "Отправь этот файл друзьям (например через LocalSend). У них: ярлык «G.A.M.M.A. Coop» с зажатым Shift → [2] Загрузить сборку (или просто запуск ярлыка — он сам предложит обновиться).", CWarn);
            p.Keys = "[Enter] В меню   [S] Отправить через LocalSend   [O] Показать файл в папке" + (!string.IsNullOrEmpty(profile) ? "   [R] Переименовать профиль" : "");
            p.OnEnter = delegate (int i) { HubHome(); };
            string path = pk.Path;
            p.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(path); };
            p.Hot[ConsoleKey.S] = delegate ()
            {
                if (SendViaLocalSend(pk.Path)) SetMsg("LocalSend открыт, файл уже выбран — выбери друга", COk, 6);
                else SetMsg("LocalSend не найден — поставь его с localsend.org", CWarn, 6);
            };
            if (!string.IsNullOrEmpty(profile))
                p.Hot[ConsoleKey.R] = delegate ()
                {
                    RenameSavedProfile(r, profile, delegate (string nn)
                    {
                        // the build file follows the profile name: same contents, only the file name changes
                        string fn = Path.GetFileName(pk.Path), fresh = Coop.NewBuildName(nn);
                        // keep the original date part ("yyyyMMdd-HHmm.zip", 17 chars) so the name still says when it was made
                        if (fn.Length >= 17 && fresh.Length >= 17) fresh = fresh.Substring(0, fresh.Length - 17) + fn.Substring(fn.Length - 17);
                        string np = Path.Combine(Path.GetDirectoryName(pk.Path), fresh);
                        if (!simulate && File.Exists(pk.Path) && !File.Exists(np))
                        {
                            try { File.Move(pk.Path, np); Log("Файл сборки переименован: " + np); pk.Path = np; SyncCheck.SetLastSaved(r, np); }
                            catch (Exception e) { Log("Файл сборки не переименован: " + e.Message); }
                        }
                        else if (simulate) pk.Path = np;
                        ShowSaved(pk, files, r, nn, false);
                    });
                };
            pg = p;
            if (first)
            {
                OpenInExplorer(path);
                if (SendViaLocalSend(pk.Path)) SetMsg("LocalSend открыт, файл уже выбран — выбери друга", COk, 6);
            }
        }

        // LocalSend exe: the Send To shortcut target, then the usual install folders, then the uninstall registry; null if not found
        static string FindLocalSend()
        {
            try
            {
                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\SendTo\LocalSend.lnk");
                if (File.Exists(lnk))
                {
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    object sh = Activator.CreateInstance(t);
                    object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                    string tg = (string)sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null);
                    if (!string.IsNullOrEmpty(tg) && File.Exists(tg)) return tg;
                }
            }
            catch (Exception) { }
            try
            {
                foreach (string d in new string[] { Environment.GetEnvironmentVariable("ProgramFiles"), Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Programs") })
                {
                    if (string.IsNullOrEmpty(d)) continue;
                    string f = Path.Combine(d, @"LocalSend\localsend_app.exe");
                    if (File.Exists(f)) return f;
                }
            }
            catch (Exception) { }
            try
            {
                foreach (Microsoft.Win32.RegistryKey hive in new Microsoft.Win32.RegistryKey[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                    foreach (string sub in new string[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                        using (Microsoft.Win32.RegistryKey u = hive.OpenSubKey(sub))
                        {
                            if (u == null) continue;
                            foreach (string n in u.GetSubKeyNames())
                                using (Microsoft.Win32.RegistryKey k = u.OpenSubKey(n))
                                {
                                    string dn = k == null ? null : k.GetValue("DisplayName") as string;
                                    string loc = k == null ? null : k.GetValue("InstallLocation") as string;
                                    if (dn == null || loc == null || dn.IndexOf("LocalSend", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                    string f = Path.Combine(loc.Trim('"'), "localsend_app.exe");
                                    if (File.Exists(f)) return f;
                                }
                        }
            }
            catch (Exception) { }
            return null;
        }

        List<string> simLocalSend = new List<string>();   // -Simulate: the file paths LocalSend would have been started with

        // opens LocalSend with the build file already selected; returns false if LocalSend isn't installed
        bool SendViaLocalSend(string path)
        {
            Log("LocalSend: " + path);
            if (simulate) { simLocalSend.Add(path); return true; }
            string exe = FindLocalSend();
            if (exe == null) return false;
            try
            {
                ProcessStartInfo si = new ProcessStartInfo(exe, "\"" + path + "\"");
                si.UseShellExecute = false;
                Process.Start(si);
                return true;
            }
            catch (Exception e) { Log("LocalSend не запустился: " + e.Message); return false; }
        }

        void OpenInExplorer(string path)
        {
            Log("Показываю файл в проводнике: " + path);
            if (simulate) return;
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception e) { Log("Проводник не открылся: " + e.Message); }
        }

        // ------------------------------------------------------------ [2] Загрузить сборку
        PackPlan SimPlan(PackInfo pi)
        {
            PackPlan pl = new PackPlan();
            pl.Info = pi; pl.Mods = pi.Mods;
            return pl;
        }

        PackDiff SimDiff()
        {
            PackDiff d = new PackDiff();
            d.Same = simSame;
            d.Add.Add("Faction-Based Voiced Actor"); d.Add.Add("xrRazom - Saiga M2 world position fix");
            d.Update.Add("xrRazom Co-op"); d.Update.Add("GAMMA Coop - Silent Inspect Voice");
            d.Keep.Add("Discord RPC");
            d.Remove.Add("Old Custom Mod");
            d.BinChanged = true; d.GdChanged = true;
            if (simGammaDiff) { d.GammaDiff.Add("Stalker_GAMMA"); d.GammaDiff.Add("gamma_large_files_v2"); }
            return d;
        }

        void StartLoad(string file, string rootPreset)
        {
            hPreset = file != null;
            hAuto = loadAuto && file != null; loadAuto = false;
            if (!hAuto) hAutoStay = false;
            PickRoot(rootPreset, delegate (string r)
            {
                hRoot = r;
                if (!simulate || loadGuardTest)
                {
                    ProgressFile pf = Safety.Inspect(r) == FolderState.Ours ? ProgressFile.Load(r) : null;
                    if (pf != null && !pf.Finished)
                    {
                        if (OnlyAnomalyOpen(r, pf)) { ShowStuckLoad(r, file); return; }
                        InfoPage("НЕЛЬЗЯ ПРИМЕНИТЬ", CWarn, "В этой папке установка G.A.M.M.A. не закончена.", "", "Сначала закончи её: в меню выбери [1] — установщик продолжит с места.");
                        return;
                    }
                }
                if (file != null) ChooseBuild(r, file);
                else OfferRepairFile(r, delegate () { ChooseBuild(r, null); });
            });
        }

        bool hStuckLoad;               // the load was started over an install whose only open part is the Anomaly check: finish the install when the load is done
        bool loadGuardTest;            // tests: the "install is not finished" guard of StartLoad also works in -Simulate (on a fake folder)

        // the install stopped only at the Anomaly check: the GAMMA base is there (ModOrganizer.exe + the mods), the stages before the check are done
        // (the check failing un-marks "install" itself, so a done install is not required when the last error is the Anomaly check)
        static bool OnlyAnomalyOpen(string r, ProgressFile pf)
        {
            try
            {
                if (!pf.IsDone("tool") || !pf.IsDone("config") || pf.IsDone("check")) return false;
                if (!File.Exists(Path.Combine(r, @"GAMMA\ModOrganizer.exe"))) return false;
                string mods = Path.Combine(r, @"GAMMA\mods");
                if (!Directory.Exists(mods) || Directory.GetDirectories(mods).Length < 100) return false;
                return pf.IsDone("install") || (pf.LastError ?? "").IndexOf("Anomaly", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception) { return false; }
        }

        void ShowStuckLoad(string r, string file)
        {
            Page p = NewPage("УСТАНОВКА НЕ ЗАКОНЧЕНА");
            p.Kind = "info";
            LW(p, "Установка не закончена: не прошла проверка файлов Anomaly. Загрузка сборки сама вернёт bin и gamedata и проверит их.", CWarn);
            p.Keys = "[Enter] Загрузить сборку всё равно   [1] Сначала доустановить   [Esc] Назад";
            Action go = delegate ()
            {
                Log("Загрузка сборки поверх незаконченной установки (не прошла проверка Anomaly)");
                hStuckLoad = true;
                if (file != null) ChooseBuild(r, file);
                else OfferRepairFile(r, delegate () { ChooseBuild(r, null); });
            };
            p.OnEnter = delegate (int i) { go(); };
            p.Hot[ConsoleKey.D1] = delegate () { pg = null; HubEnter(0); };
            p.Hot[ConsoleKey.NumPad1] = p.Hot[ConsoleKey.D1];
            pg = p;
        }

        // the load and its integrity check went fine -> the install counts as finished (false = the check found problems)
        bool FinishStuckLoad(string r, IntegrityResult cr)
        {
            if (cr != null && !cr.Ok) { Log("Установка остаётся незаконченной: проверка целостности нашла проблемы"); return false; }
            ProgressFile pf = ProgressFile.Load(r);
            if (pf != null && !pf.Finished) { pf.SetFinished(); Log("Сборка загружена и проверена — установка отмечена законченной"); }
            return true;
        }

        string BuildLine(PackInfo p, string curId)
        {
            string s = p.When + " · с " + (p.Source.Length > 0 ? p.Source : "?") + " · модов " + p.Mods.Count + " · " + p.Where;
            if (curId.Length > 0 && string.Equals(curId, p.BuildId, StringComparison.OrdinalIgnoreCase)) s += " · уже стоит ✓";
            string an = AppNote(p);
            if (an.Length > 0) s += " · " + an;
            return s;
        }

        static string AppNote(PackInfo p)
        {
            return p.AppVersion.Length > 0 ? "установщик хоста " + p.AppVersion + (p.AppVersion != Coop.CurrentVersion ? " (у тебя " + Coop.CurrentVersion + ")" : "") : "";
        }

        void ChooseBuild(string r, string file)
        {
            if (file != null)
            {
                PackInfo pi = simulate ? SimPack() : Coop.Probe(file);
                if (pi == null) { ErrorPage("Файл сборки не открывается", file + " — это не файл сборки или он повреждён."); return; }
                VerifyBuild(r, pi);
                return;
            }
            RunJob("Ищу файл сборки (Загрузки, LocalSend, рабочий стол, папка установщика)…", delegate (Job j)
            {
                if (simulate) { SimWork(j, "смотрю папки", 600); return new List<PackInfo>(new PackInfo[] { SimPack() }); }
                return Finder.FindBuildFiles(r, appDir);
            }, delegate (Job j)
            {
                List<PackInfo> list = j.Res as List<PackInfo> ?? new List<PackInfo>();
                Func<string, bool> byPath = delegate (string path)
                {
                    PackInfo pi = Coop.Probe(path);
                    if (pi == null) { SetMsg("Это не файл сборки (или он повреждён)", CWarn, 5); return false; }
                    VerifyBuild(r, pi);
                    return true;
                };
                Page p = NewPage("ФАЙЛ СБОРКИ");
                p.Kind = "buildList"; p.Data = Dict("builds", new List<object>());
                p.OnPath = byPath; p.PathTitle = "ФАЙЛ СБОРКИ"; p.PathHint = @"Введи путь к файлу сборки, например C:\Users\Имя\Downloads\GAMMA_Coop_build_20261126-1405.zip"; p.PathBrowse = "zip";
                if (list.Count == 0)
                {
                    L(p, "Не нашёл файл сборки (GAMMA_Coop_build_….zip).", CWarn);
                    L(p, "", CText);
                    LW(p, "Положи его в «Загрузки» (или туда, куда LocalSend сохраняет файлы) и нажми [R] — поищу снова.", CText);
                    LW(p, "Или укажи путь к файлу: [P] / Ctrl+V.", CText);
                    p.Keys = "[R] Искать снова   [P] Свой путь   [Esc] Назад";
                    p.Hot[ConsoleKey.R] = delegate () { ChooseBuild(r, null); };
                    pg = p;
                    return;
                }
                string cur = "";
                if (!simulate) { InstalledInfo ii = Coop.ReadInstalled(r); if (ii != null) cur = ii.BuildId; }
                L(p, list.Count == 1 ? "Нашёл сборку:" : "Нашёл сборки, новые сверху:", CText);
                p.Items = new List<string>();
                List<object> wb = new List<object>();
                foreach (PackInfo x in list)
                {
                    p.Items.Add(BuildLine(x, cur));
                    wb.Add(Dict("when", x.When, "source", x.Source.Length > 0 ? x.Source : "?", "mods", x.Mods.ToArray(), "where", x.Where,
                        "installed", cur.Length > 0 && string.Equals(cur, x.BuildId, StringComparison.OrdinalIgnoreCase), "appNote", AppNote(x),
                        "path", x.Path, "id", x.BuildId, "sizeMb", Mb(x.Size)));
                }
                p.Data["builds"] = wb;
                p.Detail = delegate (int i)
                {
                    PackInfo x = list[i];
                    List<string> d = new List<string>();
                    d.Add(x.Path);
                    d.Add("Моды: " + string.Join(", ", x.Mods.ToArray()));
                    d.Add("id " + (x.BuildId.Length > 0 ? x.BuildId : "(старый формат)") + " · " + Mb(x.Size) + " МБ");
                    if (x.AppVersion.Length > 0) d.Add("Установщик хоста: " + x.AppVersion + " · твой: " + Coop.CurrentVersion);
                    return d;
                };
                p.OnEnter = delegate (int i) { VerifyBuild(r, list[i]); };
                p.Keys = "[↑↓] Другая   [Enter] Загрузить эту   [P] Свой путь   [Esc] Назад";
                pg = p;
            });
        }

        void VerifyBuild(string r, PackInfo pi)
        {
            RunJob("Проверяю файл сборки: контрольные суммы и пути (в игре пока ничего не меняется)…", delegate (Job j)
            {
                PackPlan plan;
                PackDiff d;
                if (simulate)
                {
                    SimWork(j, "проверка файла сборки", 1200);
                    plan = SimPlan(pi); d = SimDiff();
                    hBaseHint = "База G.A.M.M.A. — беру из твоей установки G.A.M.M.A., без интернета: Stalker_GAMMA, gamma_large_files_v2";
                    return new object[] { plan, d };
                }
                plan = Coop.Verify(pi.Path, Path.Combine(r, "ANOMALY"), Path.Combine(r, "GAMMA"), Log,
                    delegate (double f, string w) { j.Pct = f; j.Label = w; }, delegate () { return j.Cancel; });
                if (plan == null) return null;
                j.Pct = -1; j.Label = "сравниваю с тем, что стоит у тебя…";
                d = Coop.Diff(r, plan, Coop.PassportRepos(Path.Combine(appDir, "passport")));
                hBaseHint = "";
                try
                {
                    if (d.GammaDiff.Count > 0)
                    {
                        List<string[]> bf = Finder.FindBaseFiles(r, appDir);
                        hBaseHint = Coop.BaseHint(r, plan.Info.Gamma, d.GammaDiff, Coop.PickBaseZip(bf, plan.Info.Gamma));
                    }
                }
                catch (Exception e) { Log("База GAMMA: откуда брать — не определил: " + e.Message); }
                return new object[] { plan, d };
            }, delegate (Job j)
            {
                if (j.Err != null) { ErrorPage("Файл сборки не подходит", j.Err); return; }
                if (j.Res == null) { HubHome(); return; }
                object[] o = (object[])j.Res;
                hTakeKeys = false;
                hCoopProfile = true;
                PackDiff dd = (PackDiff)o[1];
                if (hAuto)
                {
                    hAuto = false;
                    if (!simulate && dd.GammaDiff.Count == 0)
                    {
                        if (dd.Same)
                        {
                            if (hAutoStay) { hAutoStay = false; Log("Автозагрузка (от хоста): сборка уже применена"); ShowHostSame(pi.BuildId, pi.AppVersion); return; }
                            Log("Автозагрузка: сборка уже применена, запускаю лаунчер"); if (StartLauncherAndQuit(r)) return;
                        }
                        else { hPack = pi; hPlan = (PackPlan)o[0]; hAuto = true; Log("Автозагрузка: применяю новую сборку без вопросов"); ApplyGate(false); return; }
                    }
                    hAutoStay = false;
                }
                ShowDiff(r, pi, (PackPlan)o[0], dd);
            });
        }

        // the launcher asked for an automatic load: after it, start GAMMA Coop.exe (not elevated, through explorer) and leave
        bool StartLauncherAndQuit(string r)
        {
            if (autoLaunchHook != null) return autoLaunchHook(r);
            string exe = Path.Combine(r, "GAMMA Coop.exe");
            try
            {
                if (!File.Exists(exe)) { Log("Автозагрузка: нет " + exe + " — показываю обычные страницы"); return false; }
                Process.Start("explorer.exe", "\"" + exe + "\"");
                quit = true;
                return true;
            }
            catch (Exception e) { Log("Автозагрузка: лаунчер не запустился: " + e.Message); return false; }
        }

        // [F5]: start the game through GAMMA Coop.exe (the same way as after an automatic load) and leave
        List<string> simLaunch = new List<string>();   // -Simulate: the exe that would have been started
        string simPlayChosen;                          // -Simulate: the play profile chosen with [P] (nothing is written)

        void LaunchGame()
        {
            if (job != null || eng != null || hEdit) return;
            if (pg != null && pg.OnKey == KeysKey && kCap != 0) return;   // F5 (quick save) is being bound as a game key, not a launch
            if (pg != null && pg.OnKey == KeysKey && Keys.ChangedCount(kM) > 0) { if (kMode == 0) PageKey(Key(ConsoleKey.Escape, (char)27)); return; }
            if (pg != null && pg.OnKey == GfxKey && Graphics.ChangedCount(xM) > 0) { if (xMode == 0) PageKey(Key(ConsoleKey.Escape, (char)27)); return; }
            string k = KnownRoot();
            if (k != null) { LaunchFrom(k); return; }
            PickRoot(null, delegate (string r) { LaunchFrom(r); });
        }

        void LaunchFrom(string r)
        {
            hRoot = r;
            string exe = Path.Combine(r, "GAMMA Coop.exe");
            if (simulate) { simLaunch.Add(exe); return; }
            if (!File.Exists(exe)) { SetMsg("Нет GAMMA Coop.exe в папке игры — сначала установи игру ([1]) или почини кооп ([4])", CWarn, 6); return; }
            if (!StartLauncherAndQuit(r)) SetMsg("Не получилось запустить GAMMA Coop.exe — подробности в логе", CWarn, 6);
        }

        // ------------------------------------------------------------ [P] the profile the game opens with
        // same rule as Launcher.PlayProfile: play_profile.txt, else "GAMMA Coop" if it exists, else the profile MO2 has selected
        string PlayProfileOf(string r, List<string> profs, string mo2)
        {
            string name = null;
            if (simulate) name = simPlayChosen;
            else
            {
                try { string f = Coop.PlayProfileFile(r); if (File.Exists(f)) name = File.ReadAllText(f).Trim(); }
                catch (Exception) { }
            }
            if (string.IsNullOrEmpty(name)) name = Coop.CoopProfile;
            foreach (string n in profs) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return n;
            return mo2;
        }

        const string PlayProfileNote = "Сборки от хоста ставятся в профиль «GAMMA Coop». Если выберешь другой профиль, перед игрой может появиться предупреждение, что игра отличается от сборки хоста.";

        void StartPlayProfile()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                string gamma = Path.Combine(r, "GAMMA");
                if (simulate && simProfiles == null) simProfiles = new List<string>(new string[] { "G.A.M.M.A", "GAMMA Coop", "GAMMA COOP STABLE" });
                List<string> profs = simulate ? new List<string>(simProfiles) : Coop.Profiles(gamma);
                if (profs.Count == 0) { InfoPage("ПРОФИЛЬ ДЛЯ ИГРЫ", CWarn, "Не нашёл профилей Mod Organizer (GAMMA\\profiles) — сначала установи игру ([1])."); return; }
                string mo2 = simulate ? "G.A.M.M.A" : Coop.ActiveProfile(gamma);
                string play = PlayProfileOf(r, profs, mo2);
                Page p = NewPage("ПРОФИЛЬ ДЛЯ ИГРЫ");
                p.Kind = "playProfile";
                List<object> wprof = new List<object>();
                foreach (string n in profs)
                    wprof.Add(Dict("name", n, "play", string.Equals(n, play, StringComparison.OrdinalIgnoreCase), "mo2", string.Equals(n, mo2, StringComparison.OrdinalIgnoreCase),
                        "coop", string.Equals(n, Coop.CoopProfile, StringComparison.OrdinalIgnoreCase)));
                p.Data = Dict("profiles", wprof, "note", PlayProfileNote);
                LW(p, "Выбери профиль MO2, с которым игру открывают кнопка «Запустить G.A.M.M.A.» и ярлык «G.A.M.M.A. Coop».", CText);
                L(p, "", CText);
                p.Items = new List<string>();
                foreach (string n in profs)
                    p.Items.Add(n + (string.Equals(n, play, StringComparison.OrdinalIgnoreCase) ? "   ← сейчас для игры" : "")
                        + (string.Equals(n, mo2, StringComparison.OrdinalIgnoreCase) ? "   · выбран в MO2" : "")
                        + (string.Equals(n, Coop.CoopProfile, StringComparison.OrdinalIgnoreCase) ? "   · кооп-профиль — сюда ставится сборка" : ""));
                int pi = profs.FindIndex(delegate (string n) { return string.Equals(n, play, StringComparison.OrdinalIgnoreCase); });
                p.Sel = pi >= 0 ? pi : 0;
                p.Detail = delegate (int i) { return Wrap(PlayProfileNote, 86); };
                p.OnEnter = delegate (int i)
                {
                    if (i < 0 || i >= profs.Count) return;
                    if (simulate) simPlayChosen = profs[i];
                    else
                    {
                        try
                        {
                            string f = Coop.PlayProfileFile(r);
                            Directory.CreateDirectory(Path.GetDirectoryName(f));
                            File.WriteAllText(f, profs[i], new UTF8Encoding(false));
                        }
                        catch (Exception e) { SetMsg("Не записал профиль: " + e.Message, CWarn, 6); return; }
                    }
                    Log("Профиль для игры: " + profs[i]);
                    HubHome();
                    SetMsg("Профиль для игры: «" + profs[i] + "»", COk, 5);
                };
                p.Keys = "[Esc] Назад   [Enter] Играть в этом профиле";
                pg = p;
            });
        }

        static string ModsLine(string label, List<string> l)
        {
            return l.Count == 0 ? label + ": —" : label + " (" + l.Count + "): " + string.Join(", ", l.ToArray());
        }

        void ShowDiff(string r, PackInfo pi, PackPlan plan, PackDiff d)
        {
            hPack = pi; hPlan = plan;
            Page p = NewPage("ЧТО ИЗМЕНИТСЯ");
            p.Kind = d.Same ? "same" : "diff";
            bool canUpdate = simulate ? !simNoList : File.Exists(Engine.InstalledListJson(r));
            int cfgN = 0;
            foreach (string cp0 in plan.Paths) if (cp0.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)) cfgN++;
            p.Data = Dict("from", Dict("when", pi.When, "source", pi.Source.Length > 0 ? pi.Source : "?", "id", pi.BuildId),
                "add", d.Add.ToArray(), "update", d.Update.ToArray(), "remove", d.Remove.ToArray(), "keep", d.Keep.ToArray(),
                "bin", d.BinChanged, "gd", d.GdChanged, "cfgCount", cfgN,
                "gamma", Dict("same", d.GammaDiff.Count == 0, "diff", d.GammaDiff.ToArray(), "hint", hBaseHint, "canUpdate", canUpdate),
                "coopProfile", hCoopProfile, "keys", Dict("has", pi.HasKeybinds, "take", hTakeKeys));
            L(p, "Сборка от " + pi.When + ", с компьютера " + (pi.Source.Length > 0 ? pi.Source : "?") + (pi.BuildId.Length > 0 ? ", id " + pi.BuildId : ""), CText);
            p.OnEsc = delegate () { if (hPreset) HubHome(); else ChooseBuild(r, null); };
            if (d.Same)
            {
                L(p, "", CText);
                L(p, "✓ Уже актуально — эта сборка уже применена.", COk);
                L(p, "Ничего менять не нужно. Если игра сломалась — в меню [4] Починить кооп.", CText);
                p.Keys = "[Esc] Назад";
                if (d.GammaDiff.Count > 0)
                {
                    L(p, "Но база G.A.M.M.A. другая, чем у отправителя (" + string.Join(", ", d.GammaDiff.ToArray()) + ")", CWarn);
                    if (hBaseHint.Length > 0) LW(p, hBaseHint, hBaseHint.Contains("GitHub") ? CWarn : CMuted);
                    bool canUpd0 = simulate ? !simNoList : File.Exists(Engine.InstalledListJson(r));
                    if (canUpd0)
                    {
                        LW(p, "[U] обновит только отличающееся: репозитории с другой версией и моды, чей архив не совпадает со списком отправителя. Anomaly не качается.", CWarn);
                        p.Keys = "[U] Обновить G.A.M.M.A. до его версии   [Esc] Назад";
                        p.Hot[ConsoleKey.U] = delegate () { ApplyGate(true); };
                    }
                    else
                    {
                        LW(p, "У тебя нет списка установленных модов (G.A.M.M.A. ставилась лаунчером), поэтому по частям не обновить. [U] — полная синхронизация базы G.A.M.M.A. (~32 ГБ, с подтверждением).", CWarn);
                        p.Keys = "[U] Полная синхронизация базы G.A.M.M.A.   [Esc] Назад";
                        p.Hot[ConsoleKey.U] = delegate () { ConfirmFullSync(r, pi, plan, d); };
                    }
                }
                pg = p;
                return;
            }
            L(p, ModsLine("Добавить", d.Add), d.Add.Count > 0 ? COk : CMuted);
            L(p, ModsLine("Обновить", d.Update), d.Update.Count > 0 ? CText : CMuted);
            L(p, ModsLine("Убрать (уйдут в резерв)", d.Remove), d.Remove.Count > 0 ? CWarn : CMuted);
            L(p, ModsLine("Без изменений", d.Keep), CMuted);
            L(p, "Файлы игры: bin — " + (d.BinChanged ? "изменятся" : "как были") + ", gamedata — " + (d.GdChanged ? "изменятся" : "как были") + ", список модов профиля — заменится", CText);
            int cfgCount = 0;
            foreach (string cp in plan.Paths) if (cp.StartsWith("configs/", StringComparison.OrdinalIgnoreCase)) cfgCount++;
            if (cfgCount > 0) L(p, "Настройки модов хоста: " + cfgCount + " файлов (заменятся только отличающиеся)", CText);
            string keys = "[Enter] Применить   [Esc] Назад";
            if (d.GammaDiff.Count == 0) L(p, "База G.A.M.M.A.: такая же, как у отправителя ✓", COk);
            else
            {
                L(p, "У отправителя другая версия G.A.M.M.A. (" + string.Join(", ", d.GammaDiff.ToArray()) + ")", CWarn);
                if (hBaseHint.Length > 0) LW(p, hBaseHint, hBaseHint.Contains("GitHub") ? CWarn : CMuted);
                bool canUpd = simulate ? !simNoList : File.Exists(Engine.InstalledListJson(r));
                if (canUpd)
                {
                    LW(p, "[U] обновит только отличающееся: репозитории с другой версией и моды, чей архив не совпадает со списком отправителя. Anomaly и такие же моды не качаются. Потом применится сборка. Без [U] применю как есть — часть модов может не заработать.", CWarn);
                    keys = "[Enter] Применить как есть   [U] Обновить G.A.M.M.A. до его версии   [Esc] Назад";
                    p.Hot[ConsoleKey.U] = delegate () { ApplyGate(true); };
                }
                else
                {
                    LW(p, "У тебя нет списка установленных модов (G.A.M.M.A. ставилась лаунчером), поэтому по частям не обновить. [U] — полная синхронизация базы G.A.M.M.A. (~32 ГБ, с подтверждением). Без [U] применю только сборку — часть модов может не заработать.", CWarn);
                    keys = "[Enter] Применить как есть   [U] Полная синхронизация базы   [Esc] Назад";
                    p.Hot[ConsoleKey.U] = delegate () { ConfirmFullSync(r, pi, plan, d); };
                }
            }
            LW(p, "Куда ставить: [P] кооп-профиль «GAMMA Coop» / основной профиль — сейчас: " + (hCoopProfile ? "КООП-ПРОФИЛЬ (отдельный список модов; файлы модов, bin и настройки общие для всех профилей)" : "основной профиль (как раньше)"), hCoopProfile ? CText : CWarn);
            keys = keys.Replace("[Esc]", "[P] Куда   [Esc]");
            p.Hot[ConsoleKey.P] = delegate () { hCoopProfile = !hCoopProfile; ShowDiff(r, pi, plan, d); };
            if (pi.HasKeybinds)
            {
                L(p, "Клавиши отправителя: [B] взять / не трогать — сейчас: " + (hTakeKeys ? "ВЗЯТЬ (твои старые клавиши уйдут в резерв)" : "не трогать"), hTakeKeys ? CWarn : CText);
                keys = keys.Replace("[Esc]", "[B] Клавиши   [Esc]");
                p.Hot[ConsoleKey.B] = delegate () { hTakeKeys = !hTakeKeys; ShowDiff(r, pi, plan, d); };
            }
            p.Keys = keys;
            p.OnEnter = delegate (int i) { ApplyGate(false); };
            pg = p;
        }

        // Mod Organizer / the game must be closed: checked every 2 seconds, then it goes on by itself
        bool hFull;                    // [U] as a full sync (no CLI mod list)
        void ApplyGate(bool update) { ApplyGate(update, false); }
        void ApplyGate(bool update, bool full) { hFull = full; WhenClosed(delegate () { BeginLoad(update); }); }

        // GAMMA from the official launcher has no modpack_maker_list.json: [U] is the old full install over it (pinned commits).
        // UpdateGuard cannot back that up (tens of GB), so say so; an interrupted run is resumed by the CLI (--resume).
        void ConfirmFullSync(string r, PackInfo pi, PackPlan plan, PackDiff d)
        {
            Page p = NewPage("ПОЛНАЯ СИНХРОНИЗАЦИЯ БАЗЫ G.A.M.M.A.");
            p.Kind = "fullSync";
            LW(p, "Полная синхронизация базы G.A.M.M.A.: ~32 ГБ загрузки, нужно 40+ ГБ свободного места, займёт ~1 час; не прерывай.", CWarn);
            L(p, "", CText);
            LW(p, "Это полная установка поверх твоей G.A.M.M.A. до версии отправителя. Откатить её нельзя (слишком много файлов) — но если прервётся, установщик продолжит с места. После неё [U] станет быстрым и с защитой от обрыва.", CText);
            p.Keys = "[Enter] Начать   [Esc] Назад";
            p.OnEnter = delegate (int i)
            {
                if (!simulate)
                {
                    try
                    {
                        DriveInfo di = new DriveInfo(r.Substring(0, 1));
                        if (di.AvailableFreeSpace < 40L * 1073741824L)
                        {
                            ErrorPage("Не хватает места", "Для полной синхронизации нужно 40+ ГБ свободного места на диске " + r.Substring(0, 2) + ", свободно " + Gb(di.AvailableFreeSpace) + " ГБ. Освободи место и повтори.");
                            return;
                        }
                    }
                    catch (Exception e) { Log("Свободное место не определено: " + e.Message); }
                }
                ApplyGate(true, true);
            };
            p.OnEsc = delegate () { ShowDiff(r, pi, plan, d); };
            pg = p;
        }

        void WhenClosed(Action go)
        {
            if (simulate || !Finder.GameRunning()) { go(); return; }
            Log("Жду, пока закроют игру и MO2");
            Page p = NewPage("ЗАКРОЙ ИГРУ");
            p.Kind = "closeGame";
            L(p, "Сейчас запущены игра или Mod Organizer 2.", CWarn);
            L(p, "", CText);
            L(p, "Закрой игру и MO2 — я проверяю каждые 2 секунды и продолжу сам.", CText);
            p.Keys = "[Esc] Отмена";
            p.Poll = delegate () { if (!Finder.GameRunning()) { Log("Игра закрыта, продолжаю"); go(); } };
            pg = p;
        }

        void BeginLoad(bool update)
        {
            string blocked = null;
            prog = null;
            try
            {
                root = hRoot; pathRelaxed = true;
                string passDir = Path.Combine(appDir, "passport");
                if (update && !simulate)
                {
                    string ud = Path.Combine(root, @"GAMMA Coop\update");
                    Coop.ExtractPassport(hPack.Path, ud, passDir);
                    pass = Passport.Load(ud);
                }
                else pass = Passport.Load(passDir);
                if (!simulate)
                {
                    RefreshFolder();
                    blocked = FolderBlocker(true);
                    if (blocked == null)
                    {
                        Directory.CreateDirectory(Path.Combine(root, "GAMMA Coop"));
                        prog = (!update && fstate == FolderState.Ours) ? fprog : null;
                        UseInstallLog();
                        WriteLastRoot(root);
                    }
                }
            }
            catch (Exception e)
            {
                Log("Не удалось начать загрузку сборки: " + e);
                ErrorPage("Не удалось начать", e.Message);
                return;
            }
            if (blocked != null) { Log("Загрузка сборки не начата: " + blocked); ErrorPage("Не удалось начать", blocked); return; }
            eng = new Engine(root, pass, Log, simulate, appDir);
            eng.Prog = prog;
            eng.Load = true;
            eng.PackPath = hPack.Path;
            eng.Plan = hPlan;
            eng.TakeKeys = hTakeKeys && hPack.HasKeybinds;
            eng.CoopProfile = hCoopProfile;
            if (update) { eng.Update = true; eng.FullSync = hFull; }
            else
            {
                eng.Repair = true;
                for (int i = 0; i < 7; i++) eng.St[i] = "skip";
                eng.RepairVc = !File.Exists(Coop.InstalledJson(root));
                if (!eng.RepairVc) eng.St[8] = "skip";
            }
            Log("Загрузка сборки " + hPack.BuildId + ": папка " + root + (update ? ", с обновлением GAMMA" : "") + (simulate ? " (симуляция)" : ""));
            pg = null;
            screen = 2;
            eng.Start();
        }

        // ------------------------------------------------------------ [4] Починить кооп
        void StartRepairHub()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                OfferRepairFile(r, delegate () { StartRepairBuild(r); });
            });
        }

        void StartRepairBuild(string r)
        {
            RunJob("Ищу файл сборки для починки…", delegate (Job j)
            {
                if (simulate) { SimWork(j, "смотрю папки", 500); return new List<PackInfo>(new PackInfo[] { SimPack() }); }
                return Finder.FindBuildFiles(r, appDir);
            }, delegate (Job j)
            {
                List<PackInfo> list = j.Res as List<PackInfo>;
                if (list == null || list.Count == 0)
                {
                    InfoPage("НЕТ ФАЙЛА СБОРКИ", CWarn, "Не нашёл файл сборки (GAMMA_Coop_build_….zip) — чинить не из чего.",
                        "", "Положи его в «Загрузки» и выбери этот пункт снова, или возьми файл у друга/хоста.");
                    return;
                }
                PackInfo pk = list[0];
                Page p = NewPage("ПОЧИНИТЬ КООП");
                p.Kind = "repairConfirm";
                L(p, "Переставлю моды кооп из самой новой сборки:", CText);
                L(p, BuildLine(pk, ""), Tone[7]);
                LW(p, pk.Path, CMuted);
                L(p, "", CText);
                LW(p, "Старые файлы не удаляются — они переедут в резерв (GAMMA Coop\\backup).", CMuted);
                p.Keys = "[Enter] Починить   [Esc] Назад";
                p.OnEnter = delegate (int i) { WhenClosed(delegate () { RepairNow(pk); }); };
                pg = p;
            });
        }

        void RepairNow(PackInfo pk)
        {
            root = hRoot; pathRelaxed = true;
            pg = null;
            if (!simulate) WriteLastRoot(root);
            BeginRepair(pk);
            if (screen != 2) { pathRelaxed = false; screen = 3; }
        }

        // ------------------------------------------------------------ [5] Проверить целостность
        bool simIntegrityBad, simRepairFile;
        bool simIntegrityExtras, simLightReport, simRepairLight;   // Alpha 5: extra config files in [5]; a light report in [H]; a light repair file in [4]
        string simPendRoot;            // simulation: a game folder with an unfinished update (real temp files)
        bool simPendReal;

        static IntegrityResult SimIntegrity(bool bad)
        {
            IntegrityResult r = new IntegrityResult();
            r.Mode = "manifest"; r.BuildId = "3fa91c07be42"; r.BuildWhen = "26.11.2026 14:05";
            r.ModsChecked = 578; r.FilesChecked = 71696; r.Seconds = 1.7;
            if (bad)
            {
                ModProblem a = new ModProblem(), b = new ModProblem();
                a.Name = "312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team"; a.Missing = 3; a.Size = 1; a.Total = 940;
                a.Examples.Add(@"gamedata/configs/items/weapons/groza_new_sounds.ltx (нет файла)");
                b.Name = "G.A.M.M.A. UI"; b.Hash = 2; b.Total = 310;
                b.Examples.Add("gamedata/configs/ui/ui_custom_msgs.xml (содержимое другое)");
                r.Bad.Add(a); r.Bad.Add(b);
                r.CopyPath = @"C:\Users\Player\Downloads\GAMMA_Coop_report_20261126-1500.txt";
            }
            return r;
        }

        // extra config files: one mod with only those, one with missing files too
        static IntegrityResult SimIntegrityExtras()
        {
            IntegrityResult r = SimIntegrity(false);
            r.Mode = "manifest";
            ModProblem a = new ModProblem(), b = new ModProblem();
            a.Name = "3DSS Ultimate Light Fixes"; a.Total = 120; a.Extra = 1;
            a.ExtraConfigs.Add("gamedata/configs/mod_system_z_3dss_utlf_configs.ltx");
            b.Name = "312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team"; b.Missing = 3; b.Size = 1; b.Total = 940; b.Extra = 1;
            b.Examples.Add(@"gamedata/configs/items/weapons/groza_new_sounds.ltx (нет файла)");
            b.Files.Add("gamedata/configs/items/weapons/groza_new_sounds.ltx"); b.Files.Add("gamedata/scripts/a.script"); b.Files.Add("gamedata/scripts/b.script"); b.Files.Add("gamedata/textures/big.dds");
            b.ExtraConfigs.Add("gamedata/configs/mod_system_z_test.ltx");
            r.Bad.Add(a); r.Bad.Add(b);
            r.ExtraConfigs = 2;
            r.CopyPath = @"C:\Users\Player\Downloads\GAMMA_Coop_report_20261126-1500.txt";
            return r;
        }

        void StartIntegrity()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                RunIntegrityJob(r, null);
            });
        }

        // the check itself; movedNote = «Перенесено N файлов в …» after [X]
        void RunIntegrityJob(string r, string movedNote)
        {
            RunJob("Проверяю целостность модов (файлы игры только читаются)…", delegate (Job j)
            {
                if (simulate) { SimWork(j, "проверка модов: 300 / 578", 800); return simIntegrityExtras ? SimIntegrityExtras() : SimIntegrity(simIntegrityBad); }
                IntegrityResult res = Integrity.Run(r, null, delegate (double f, string w) { j.Pct = f; j.Label = w; }, delegate () { return j.Cancel; }, Log);
                if (res.Aborted) return null;
                Integrity.SaveReport(r, res, Integrity.ReportFile(r), Finder.DownloadsDir(), Log);
                return res;
            }, delegate (Job j)
            {
                if (j.Err != null) { ErrorPage("Проверка не получилась", j.Err); return; }
                IntegrityResult res = j.Res as IntegrityResult;
                if (res == null) { HubHome(); return; }
                ShowIntegrity(res, movedNote);
            });
        }

        void ShowIntegrity(IntegrityResult res, string movedNote)
        {
            Log("Проверка целостности: " + res.Line() + "; плохих модов " + res.Bad.Count);
            Page p = NewPage("ЦЕЛОСТНОСТЬ МОДОВ");
            p.Kind = "integrity";
            string how = res.Mode == "manifest"
                ? "сверка со списком файлов хоста (сборка " + (res.BuildId.Length > 0 ? res.BuildId : "?") + ")"
                : "только проверка этого компьютера — в сохранённой сборке нет списка файлов (пусть хост сохранит сборку заново: [3])";
            string stats = "модов " + res.ModsChecked + ", файлов " + res.FilesChecked + ", за " + res.Seconds.ToString("F1", Inv) + " с" + (res.NotChecked > 0 ? ", не проверено " + res.NotChecked : "");
            List<string[]> extraItems = new List<string[]>();     // {mod, rel}
            List<string> extraList = new List<string>();          // mod\rel
            foreach (ModProblem em in res.Bad) foreach (string ex in em.ExtraConfigs) { extraItems.Add(new string[] { em.Name, ex }); extraList.Add(em.Name + "\\" + ex.Replace('/', '\\')); }
            List<string> hostNames = res.HostNames();
            string askHost = hostNames.Count > 0 ? "Попроси хоста: Сохранить моды для починки → " + string.Join(", ", hostNames.ToArray()) : "";
            if (res.Ok)
            {
                L(p, "✓ Всё целое — не нашёл ни пропавших, ни изменённых файлов", COk);
                LW(p, stats + " · " + how, CMuted);
                if (movedNote != null) LW(p, movedNote, COk);
                L(p, "", CText);
                LW(p, "Это не значит, что игра точно не вылетит, но моды на месте и такие же, как у хоста.", CText);
            }
            else
            {
                L(p, "✗ Найдены проблемы в модах: " + res.Bad.Count, CBad);
                LW(p, stats + " · " + how, CMuted);
                if (movedNote != null) LW(p, movedNote, COk);
                if (extraItems.Count > 0)
                {
                    LW(p, "Лишних файлов настроек: " + extraItems.Count + " — из-за них xrRazom не пускает в игру. Кнопка [X] перенесёт их в GAMMA Coop\\removed_extras (не удаляя).", CWarn);
                    for (int i = 0; i < extraList.Count && i < 10; i++) { p.Lines.Add("  " + extraList[i]); p.Cols.Add(CText); }   // console only: the window shows the list from the data
                    if (extraList.Count > 10) { p.Lines.Add("  …и ещё " + (extraList.Count - 10)); p.Cols.Add(CDim); }
                    if (!res.HasFileProblems) LW(p, "Хост не нужен: это чинится кнопкой [X] у тебя, потом я проверю моды ещё раз.", COk);
                }
                if (askHost.Length > 0) LW(p, askHost, CWarn);
                if (res.CopyPath.Length > 0) L(p, "Файл для хоста: " + res.CopyPath, Tone[7]);
                else if (res.ReportPath.Length > 0) L(p, "Отчёт: " + res.ReportPath, CMuted);
                for (int i = 0; i < res.Bad.Count && i < 3; i++)
                {
                    ModProblem m = res.Bad[i];
                    L(p, "• " + m.Name + " — " + m.What() + (m.Examples.Count > 0 ? " · напр. " + m.Examples[0] : ""), CText);
                }
                if (res.Bad.Count > 3) L(p, "…и ещё " + (res.Bad.Count - 3) + " (полный список в отчёте)", CDim);
            }
            List<object> wbad = new List<object>();
            foreach (ModProblem bm in res.Bad) wbad.Add(Dict("name", bm.Name, "what", bm.What(), "example", bm.Examples.Count > 0 ? bm.Examples[0] : ""));
            List<object> wlist = new List<object>();
            for (int i = 0; i < extraList.Count && i < 10; i++) wlist.Add(extraList[i]);
            p.Data = Dict("ok", res.Ok, "stats", stats, "how", how, "bad", wbad,
                "askHost", res.Ok ? "" : askHost,
                "copyPath", res.CopyPath, "reportPath", res.ReportPath,
                "extras", extraItems.Count, "extraList", wlist, "extraMore", Math.Max(0, extraList.Count - 10), "needHost", res.HasFileProblems, "moved", movedNote ?? "");
            if (extraItems.Count > 0) p.Data["primary"] = "X";
            p.Keys = (extraItems.Count > 0 ? "[X] Убрать лишние файлы настроек   " : "") + (res.ReportPath.Length > 0 ? "[Enter] В меню   [O] Показать отчёт" : "[Enter] В меню");
            if (extraItems.Count > 0) p.Hot[ConsoleKey.X] = delegate () { ConfirmExtras(res, extraItems, extraList); };
            p.OnEnter = delegate (int i) { HubHome(); };
            string rp = res.CopyPath.Length > 0 ? res.CopyPath : res.ReportPath;
            if (rp.Length > 0) p.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(rp); };
            pg = p;
        }

        // ------------------------------------------------------------ [X] on the integrity page: extra config files out
        void ConfirmExtras(IntegrityResult res, List<string[]> items, List<string> list)
        {
            string r = hRoot;
            Page p = NewPage("ЛИШНИЕ ФАЙЛЫ НАСТРОЕК");
            p.Kind = "extrasConfirm";
            LW(p, "Перенесу " + Cfgs(items.Count) + " в GAMMA Coop\\removed_extras (не удаляю — можно вернуть руками), потом проверю моды снова.", CText);
            L(p, "", CText);
            for (int i = 0; i < list.Count && i < 20; i++) { p.Lines.Add("  " + list[i]); p.Cols.Add(CMuted); }   // console only: the window shows the list from the data
            if (list.Count > 20) { p.Lines.Add("  …и ещё " + (list.Count - 20)); p.Cols.Add(CDim); }
            List<object> wl = new List<object>();
            for (int i = 0; i < list.Count && i < 20; i++) wl.Add(list[i]);
            p.Data = Dict("count", items.Count, "list", wl, "more", Math.Max(0, list.Count - 20));
            p.Keys = "[Enter] Убрать   [Esc] Назад";
            p.OnEsc = delegate () { ShowIntegrity(res, null); };
            p.OnEnter = delegate (int i)
            {
                if (!simulate && Finder.GameRunning()) { SetMsg("Закрой игру и Mod Organizer 2", CWarn, 6); return; }
                RunJob("Переношу лишние файлы настроек…", delegate (Job j)
                {
                    if (simulate) { SimWork(j, "перенос: 1 / " + items.Count, 500); simIntegrityExtras = false; return new object[] { SimRoot + @"\GAMMA Coop\removed_extras\20261209-1530", items.Count }; }
                    int nm;
                    string where = Integrity.MoveExtras(r, items, Log, out nm);
                    return new object[] { where, nm };
                }, delegate (Job j)
                {
                    if (j.Err != null) { ErrorPage("Не получилось убрать лишние файлы", j.Err); return; }
                    object[] mv = (object[])j.Res;
                    RunIntegrityJob(r, "Перенесено " + Fls((int)mv[1]) + " в " + (string)mv[0]);
                });
            };
            pg = p;
        }

        // ------------------------------------------------------------ [H] Сохранить моды для починки (host)
        string hRepairOut = null;      // test hook: where the repair file goes (default: Downloads)
        void StartRepairHelper()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                RunJob("Ищу отчёты друзей (GAMMA_Coop_report_….txt)…", delegate (Job j)
                {
                    if (simulate) { SimWork(j, "смотрю папки", 400); return new List<string[]>(new string[][] { new string[] { @"C:\Users\Player\Downloads\GAMMA_Coop_report_20261126-1500.txt", "Загрузки" } }); }
                    return Finder.FindReportFiles(r, appDir);
                }, delegate (Job j)
                {
                    List<string[]> list = j.Res as List<string[]> ?? new List<string[]>();
                    Page p = NewPage("СОХРАНИТЬ МОДЫ ДЛЯ ПОЧИНКИ");
                    p.Kind = "repairHelper";
                    p.OnPath = delegate (string path)
                    {
                        List<string> m = null;
                        try { m = File.Exists(path) ? Integrity.ReadReportMods(path) : null; } catch (Exception) { }
                        if (m == null || m.Count == 0) { SetMsg("Это не отчёт друга (нет списка модов)", CWarn, 5); return false; }
                        RepairFromReport(r, path, m);
                        return true;
                    };
                    p.PathTitle = "ОТЧЁТ ДРУГА"; p.PathHint = @"Введи путь к файлу отчёта, например C:\Users\Имя\Downloads\GAMMA_Coop_report_20261126-1500.txt"; p.PathBrowse = "txt";
                    p.Hot[ConsoleKey.M] = delegate ()
                    {
                        Func<string, bool> okMods = delegate (string txt)
                        {
                            List<string> m = new List<string>();
                            foreach (string s in txt.Split(';'))
                            {
                                string n = s.Trim();
                                if (n.Length == 0) continue;
                                if (!simulate && !Directory.Exists(Path.Combine(r, @"GAMMA\mods\" + n))) { SetMsg("Нет такого мода: " + n, CWarn, 6); return false; }
                                m.Add(n);
                            }
                            if (m.Count == 0) { SetMsg("Впиши хотя бы один мод", CWarn, 4); return false; }
                            ConfirmRepairBuild(r, m);
                            return true;
                        };
                        OpenEdit("МОДЫ ДЛЯ ПОЧИНКИ", "Названия модов точно как в GAMMA\\mods, через точку с запятой ;", "", okMods, "Моды: ");
                    };
                    if (list.Count == 0)
                    {
                        L(p, "Не нашёл отчётов друзей (GAMMA_Coop_report_….txt).", CWarn);
                        L(p, "", CText);
                        LW(p, "Друг делает [5] Проверить целостность — отчёт появится у него в «Загрузки». Пусть пришлёт его тебе (LocalSend) и положи в свои «Загрузки», потом [R].", CText);
                        LW(p, "Или укажи путь к отчёту ([P]), или выбери моды сам ([M]).", CText);
                        p.Keys = "[R] Искать снова   [P] Путь к отчёту   [M] Выбрать моды сам   [Esc] Назад";
                        p.Hot[ConsoleKey.R] = delegate () { StartRepairHelper(); };
                        pg = p;
                        return;
                    }
                    L(p, "Нашёл отчёты друзей, новые сверху — по какому собрать моды?", CText);
                    p.Items = new List<string>();
                    List<List<string>> mods = new List<List<string>>();
                    foreach (string[] x in list)
                    {
                        List<string> m = new List<string>();
                        try { m = Integrity.ReadReportMods(x[0]); } catch (Exception) { }
                        mods.Add(m);
                        p.Items.Add(File.Exists(x[0]) || !simulate ? Path.GetFileName(x[0]) + " · " + x[1] + " · модов " + m.Count : Path.GetFileName(x[0]) + " · " + x[1]);
                    }
                    p.Detail = delegate (int i) { return Wrap(mods[i].Count > 0 ? "Моды: " + string.Join(", ", mods[i].ToArray()) : "Моды: (в этом отчёте список читается при выборе)", 86); };
                    p.OnEnter = delegate (int i)
                    {
                        List<string> m = simulate ? new List<string>(new string[] { "312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team", "G.A.M.M.A. UI" }) : mods[i];
                        RepairFromReport(r, list[i][0], m);
                    };
                    p.Keys = "[↑↓] Другой   [Enter] Собрать по этому отчёту   [P] Путь к отчёту   [M] Моды сам   [Esc] Назад";
                    pg = p;
                });
            });
        }

        // a report from a friend: with the machine section (Alpha 5) -> a light repair file of the needed files only; an old report -> whole mods
        void RepairFromReport(string r, string path, List<string> mods)
        {
            List<RepairItem> items = null;
            if (simulate) { if (simLightReport) items = SimRepairItems(); }
            else { try { items = Integrity.ReadReportFiles(path); } catch (Exception e) { Log("Отчёт не прочитан как файл починки: " + e.Message); } }
            if (items == null) ConfirmRepairBuild(r, mods);
            else ConfirmRepairFiles(r, items);
        }

        static List<RepairItem> SimRepairItems()
        {
            List<RepairItem> l = new List<RepairItem>();
            string m = "312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team";
            foreach (string rel in new string[] { "gamedata/configs/items/weapons/groza_new_sounds.ltx", "gamedata/scripts/a.script", "gamedata/scripts/b.script", "gamedata/textures/big.dds" })
            { RepairItem it = new RepairItem(); it.Mod = m; it.Rel = rel; l.Add(it); }
            RepairItem x = new RepairItem(); x.Remove = true; x.Mod = "3DSS Ultimate Light Fixes"; x.Rel = "gamedata/configs/mod_system_z_3dss_utlf_configs.ltx"; l.Add(x);
            return l;
        }

        static string Fls(int n) { return n + " " + Plural(n, "файл", "файла", "файлов"); }
        static string Cfgs(int n) { return n + " " + Plural(n, "лишний файл настроек", "лишних файла настроек", "лишних файлов настроек"); }

        static string Gb(long bytes) { return (bytes / 1073741824.0).ToString("F1", Inv); }

        void ConfirmRepairFiles(string r, List<RepairItem> items)
        {
            RunJob("Смотрю, какие файлы нужны (файлы игры только читаются)…", delegate (Job j)
            {
                if (simulate)
                {
                    SimWork(j, "считаю файлы: 120 / 5886", 600);
                    RepairFilePlan sp = new RepairFilePlan();
                    foreach (RepairItem it in items)
                    {
                        if (it.Remove) sp.Removals.Add(new string[] { it.Mod, it.Rel });
                        else { RepairFile f = new RepairFile(); f.Mod = it.Mod; f.Rel = it.Rel; f.Size = 1073741824L; sp.Files.Add(f); sp.Bytes += f.Size; }
                        if (!sp.Mods.Contains(it.Mod)) sp.Mods.Add(it.Mod);
                    }
                    sp.WholeBytes = 38L * 1073741824L; sp.MissingOnHost = 1;
                    return sp;
                }
                return Coop.PlanRepairFiles(r, items);
            }, delegate (Job j)
            {
                if (j.Err != null) { ErrorPage("Не получилось посчитать файлы", j.Err); return; }
                RepairFilePlan plan = (RepairFilePlan)j.Res;
                if (plan.Files.Count == 0 && plan.Removals.Count == 0) { ErrorPage("Нечего собирать", "У тебя нет ни одного из файлов из этого отчёта (" + plan.MissingOnHost + " шт.) — похоже, у тебя другая версия сборки."); return; }
                Page p = NewPage("СОХРАНИТЬ МОДЫ ДЛЯ ПОЧИНКИ");
                p.Kind = "repairBuildConfirm";
                LW(p, "Соберу только нужные файлы: " + Fls(plan.Files.Count) + " из " + plan.Mods.Count + " " + Plural(plan.Mods.Count, "мода", "модов", "модов") + ", ≈" + Gb(plan.Bytes) + " ГБ до сжатия (целыми модами было бы ≈" + Gb(plan.WholeBytes) + " ГБ).", CText);
                if (plan.Removals.Count > 0) LW(p, "У друга уберу " + Cfgs(plan.Removals.Count) + ".", Tone[7]);
                if (plan.MissingOnHost > 0) LW(p, "У тебя нет " + plan.MissingOnHost + " " + Plural(plan.MissingOnHost, "файла", "файлов", "файлов") + " из отчёта — " + Plural(plan.MissingOnHost, "его", "их", "их") + " пропущу (возможно, у тебя другая версия сборки).", CWarn);
                L(p, "", CText);
                LW(p, "У друга заменятся только эти файлы, остальное в его модах не трогаю. Нужен установщик Alpha 5 у друга (он обновится от тебя сам).", CMuted);
                p.Keys = "[Enter] Собрать   [Esc] Назад";
                p.OnEnter = delegate (int i)
                {
                    string outZip = Path.Combine(hRepairOut ?? Finder.DownloadsDir(), Coop.NewRepairName());
                    RunJob("Собираю файл починки (файлы игры только читаются)…", delegate (Job k)
                    {
                        if (simulate) { SimWork(k, "сжимаю файлы: 400 / 5886", 800); return outZip; }
                        Coop.BuildRepairFiles(r, plan, outZip, Log, delegate (double f, string w) { k.Pct = f; k.Label = w; }, delegate () { return k.Cancel; });
                        return outZip;
                    }, delegate (Job k)
                    {
                        if (k.Err != null) { ErrorPage("Не получилось собрать файл починки", k.Err); return; }
                        string path = (string)k.Res;
                        Log("Файл починки (файлы): " + path + ", файлов " + plan.Files.Count + ", модов " + plan.Mods.Count + ", убрать " + plan.Removals.Count);
                        Page d = NewPage("ФАЙЛ ПОЧИНКИ ГОТОВ");
                        d.Kind = "repairDone";
                        L(d, "✓ Файл починки сохранён", COk);
                        LW(d, path, Tone[7]);
                        L(d, "Файлов в нём: " + plan.Files.Count + " (модов " + plan.Mods.Count + "), убрать у друга: " + plan.Removals.Count, CMuted);
                        L(d, "", CText);
                        LW(d, "Отправь его другу (например через LocalSend). У него: ярлык «G.A.M.M.A. Coop» с зажатым Shift → [4] Починить кооп (или [2]) — установщик сам найдёт файл и заменит только эти файлы. Нужен установщик Alpha 5 (он обновится от тебя сам).", CWarn);
                        d.Keys = "[Enter] В меню   [O] Показать файл в папке";
                        d.OnEnter = delegate (int n) { HubHome(); };
                        d.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(path); };
                        pg = d;
                    });
                };
                pg = p;
            });
        }

        void ConfirmRepairBuild(string r, List<string> mods)
        {
            Page p = NewPage("СОХРАНИТЬ МОДЫ ДЛЯ ПОЧИНКИ");
            p.Kind = "repairBuildConfirm";
            L(p, "Соберу файл починки из твоей игры (только чтение) — моды (" + mods.Count + "):", CText);
            LW(p, string.Join(", ", mods.ToArray()), Tone[7]);
            L(p, "", CText);
            LW(p, "У друга эти папки модов целиком заменятся твоими (его старые уйдут в резерв). Настройки MCM тоже станут как у тебя, но клавиши MCM у друга останутся свои.", CMuted);
            p.Keys = "[Enter] Собрать   [Esc] Назад";
            p.OnEnter = delegate (int i)
            {
                string outZip = Path.Combine(hRepairOut ?? Finder.DownloadsDir(), Coop.NewRepairName());
                RunJob("Собираю файл починки (файлы игры только читаются)…", delegate (Job j)
                {
                    if (simulate) { SimWork(j, "сжимаю файлы: 400 / 940", 800); return new object[] { outZip, mods.Count }; }
                    int n = Coop.BuildRepair(r, mods, outZip, Log, delegate (double f, string w) { j.Pct = f; j.Label = w; }, delegate () { return j.Cancel; });
                    return new object[] { outZip, n };
                }, delegate (Job j)
                {
                    if (j.Err != null) { ErrorPage("Не получилось собрать файл починки", j.Err); return; }
                    object[] o = (object[])j.Res;
                    Log("Файл починки: " + o[0] + ", модов " + o[1]);
                    Page d = NewPage("ФАЙЛ ПОЧИНКИ ГОТОВ");
                    d.Kind = "repairDone";
                    L(d, "✓ Файл починки сохранён", COk);
                    LW(d, (string)o[0], Tone[7]);
                    L(d, "Модов в нём: " + o[1], CMuted);
                    L(d, "", CText);
                    LW(d, "Отправь его другу (например через LocalSend). У него: ярлык «G.A.M.M.A. Coop» с зажатым Shift → [4] Починить кооп (или [2]) — установщик сам найдёт файл и заменит эти моды.", CWarn);
                    string path = (string)o[0];
                    d.Keys = "[Enter] В меню   [O] Показать файл в папке";
                    d.OnEnter = delegate (int k) { HubHome(); };
                    d.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(path); };
                    pg = d;
                });
            };
            pg = p;
        }

        // Alpha 5 states of the hub in the simulation (their frames are not counted in hubFrames): extra config files + [X], the light repair file of [H] and [4]
        string RunA5Sim()
        {
            string extrasOk = "no", xOk = "no", afterOk = "no", lightOk = "no", doneOk = "no", offerOk = "no", oldOk = "no";
            ConsoleKeyInfo enter = Key(ConsoleKey.Enter, '\r'), esc = Key(ConsoleKey.Escape, (char)27);
            try
            {
                screen = 3; pg = null; msg = null;
                simIntegrityExtras = true;
                HubEnter(4); ViewCheck("hub: [5] extra configs");
                extrasOk = (pg != null && pg.Kind == "integrity" && pg.Data != null && (int)pg.Data["extras"] == 2 && (bool)pg.Data["needHost"] && ((string)pg.Data["askHost"]).Contains("312- Gunslinger") && !((string)pg.Data["askHost"]).Contains("3DSS")
                    && (string)pg.Data["primary"] == "X" && pg.Keys.StartsWith("[X]") && string.Join("\n", pg.WText.ToArray()).Contains("xrRazom")).ToString();
                HubKey(Key(ConsoleKey.X, 'x')); ViewCheck("hub: [5] [X] confirm");
                xOk = (pg != null && pg.Kind == "extrasConfirm" && pg.Data != null && (int)pg.Data["count"] == 2 && pg.Keys.Contains("[Enter] Убрать")).ToString();
                HubKey(enter); ViewCheck("hub: [5] after X");
                afterOk = (pg != null && pg.Kind == "integrity" && (bool)pg.Data["ok"] && ((string)pg.Data["moved"]).StartsWith("Перенесено 2 файла в ") && !simIntegrityExtras).ToString();
                HubKey(enter);
                simIntegrityExtras = false;
                screen = 3; pg = null;

                // [H]: a report with the machine section -> the light confirm / done; the old flow stays for an old report
                simLightReport = true;
                HubKey(Key(ConsoleKey.H, 'h'));
                HubKey(enter); ViewCheck("hub: [H] light confirm");
                lightOk = (pg != null && pg.Kind == "repairBuildConfirm" && string.Join("\n", pg.WText.ToArray()).Contains("Соберу только нужные файлы: 4 файла из 2 модов") && string.Join("\n", pg.WText.ToArray()).Contains("уберу 1 лишний файл настроек")).ToString();
                HubKey(enter); ViewCheck("hub: [H] light done");
                doneOk = (pg != null && pg.Title == "ФАЙЛ ПОЧИНКИ ГОТОВ" && string.Join("\n", pg.WText.ToArray()).Contains("Файлов в нём: 4 (модов 2), убрать у друга: 1")).ToString();
                HubKey(enter);
                simLightReport = false;
                screen = 3; pg = null;
                HubKey(Key(ConsoleKey.H, 'h')); HubKey(enter);
                oldOk = (pg != null && pg.Kind == "repairBuildConfirm" && string.Join("\n", pg.WText.ToArray()).Contains("Соберу файл починки из твоей игры")).ToString();
                HubKey(esc);
                screen = 3; pg = null;

                // [4]: the offer of a light repair file
                simRepairFile = true; simRepairLight = true;
                HubEnter(3); ViewCheck("hub: [4] light repair file");
                offerOk = (pg != null && pg.Title == "ФАЙЛ ПОЧИНКИ ОТ ХОСТА" && string.Join("\n", pg.WText.ToArray()).Contains("Заменю 5886 файлов в 2 модах (остальные файлы модов не трогаю), уберу 1 лишний файл настроек")).ToString();
                HubKey(esc);
            }
            catch (Exception ex) { extrasOk = "ошибка " + ex.Message; }
            finally
            {
                simIntegrityExtras = false; simLightReport = false; simRepairFile = false; simRepairLight = false;
                screen = 3; pg = null; msg = null;
            }
            return "\"a5Hub\":\"" + extrasOk + "/" + xOk + "/" + afterOk + "/" + lightOk + "/" + doneOk + "/" + oldOk + "/" + offerOk + "\"";
        }

        // ------------------------------------------------------------ [G] Файл базы GAMMA для друга (host)
        string hBaseOut = null;        // test hook: where the base file goes (default: Downloads)
        void StartBaseHelper()
        {
            PickRoot(null, delegate (string r)
            {
                List<string[]> plan;
                if (simulate) plan = new List<string[]>(new string[][] { new string[] { "Stalker_GAMMA", new string('a', 40), "sim" }, new string[] { "gamma_large_files_v2", new string('b', 40), "sim" } });
                else plan = Coop.BasePlan(r);
                Page p = NewPage("ФАЙЛ БАЗЫ G.A.M.M.A. ДЛЯ ДРУГА");
                p.Kind = "basePlan";
                L(p, "Соберу файл с базой G.A.M.M.A. из твоей игры (файлы игры только читаются):", CText);
                bool any = false;
                foreach (string[] x in plan)
                {
                    if (x[2].Length > 0) { any = true; L(p, "  " + x[0] + " — версия " + x[1].Substring(0, 7), COk); }
                    else L(p, "  " + x[0] + " — " + (x[1].Length == 0 ? "версия не определена" : "версии " + x[1].Substring(0, 7) + " нет в твоих папках G.A.M.M.A.") + ", пропущу", CWarn);
                }
                L(p, "", CText);
                if (!any)
                {
                    LW(p, "Класть нечего: базу G.A.M.M.A. не нашёл ни в GAMMA\\downloads, ни в папке лаунчера (.Grok's Modpack Installer).", CBad);
                    p.Keys = "[Esc] Назад";
                    pg = p;
                    return;
                }
                LW(p, "Файл большой (около 5–6 ГБ), сборка идёт десятки минут и нужно столько же свободного места в «Загрузки». Нужен другу только если установщик у него при [U] пишет, что базу придётся качать с GitHub.", CMuted);
                p.Keys = "[Enter] Собрать   [Esc] Назад";
                p.OnEnter = delegate (int i)
                {
                    string outDir = hBaseOut ?? Finder.DownloadsDir();
                    RunJob("Собираю файл базы G.A.M.M.A. (файлы игры только читаются, это надолго)…", delegate (Job j)
                    {
                        if (simulate) { SimWork(j, "пакую базу G.A.M.M.A.: 3.1 из 5.7 ГБ", 800); return new string[] { Path.Combine(outDir, "GAMMA_Coop_base_bbbbbbb.zip"), "6120000000", "" }; }
                        return Coop.BuildBase(r, outDir, Log, delegate (double f, string w) { j.Pct = f; j.Label = w; }, delegate () { return j.Cancel; });
                    }, delegate (Job j)
                    {
                        if (j.Err != null) { ErrorPage("Не получилось собрать файл базы", j.Err); return; }
                        string[] o = j.Res as string[];
                        if (o == null) { HubHome(); return; }
                        Log("Файл базы: " + o[0] + ", " + o[1] + " байт" + (o[2].Length > 0 ? "; " + o[2] : ""));
                        Page d = NewPage("ФАЙЛ БАЗЫ ГОТОВ");
                        d.Kind = "baseDone";
                        L(d, "✓ Файл базы сохранён", COk);
                        LW(d, o[0], Tone[7]);
                        L(d, "Размер: " + (long.Parse(o[1]) / 1073741824.0).ToString("F1", CultureInfo.InvariantCulture) + " ГБ", CMuted);
                        if (o[2].Length > 0) LW(d, "Не вошло: " + o[2], CWarn);
                        L(d, "", CText);
                        LW(d, "Отправь этот файл другу (LocalSend). Он нужен, только если установщик у друга при [U] пишет, что базу придётся качать с GitHub.", CWarn);
                        string path = o[0];
                        d.Keys = "[Enter] В меню   [O] Показать файл в папке";
                        d.OnEnter = delegate (int k) { HubHome(); };
                        d.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(path); };
                        pg = d;
                    });
                };
                pg = p;
            });
        }

        // ------------------------------------------------------------ [K] Клавиши
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        // our window is in front: the console itself, its root owner (Windows Terminal), or any window of this process
        static bool KeysFocused()
        {
            try
            {
                IntPtr fg = GetForegroundWindow(), cw = GetConsoleWindow();
                if (fg == IntPtr.Zero || cw == IntPtr.Zero) return false;
                if (fg == cw || fg == GetAncestor(cw, 3) || GetAncestor(fg, 3) == GetAncestor(cw, 3)) return true;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch (Exception) { return false; }
        }

        bool kFocusCheck;              // the window was recognised when the capture started: ignore keys while another window is in front

        KeyModel kM;
        List<KeyRow> kView = new List<KeyRow>();     // what the list shows: group titles and rows
        int kSel, kScroll;
        bool kOnlyConf, kShowAll;
        int kMode;                     // 0 list, 1 "save before leaving?", 2 "take all the host's keys?"
        int kCap;                      // 0 off, 1 waiting until every key is released, 2 waiting for the new key, 3 waiting for the release again
        bool kCapSecond;
        double kIgnore;                // console key events right after a capture are noise
        string kNote = "";
        int kAllCount;

        void StartKeys()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                RunJob("Читаю клавиши игры и модов (файлы игры только читаются)…", delegate (Job j)
                {
                    if (simulate) { SimWork(j, "читаю user.ltx и MCM", 300); return new object[] { Keys.Demo(), "сборка от HOST-PC (пример)" }; }
                    string gamma = Path.Combine(r, "GAMMA");
                    string ml = Path.Combine(gamma, @"profiles\" + Coop.ActiveProfile(gamma) + @"\modlist.txt");
                    j.Label = "ищу файл сборки хоста…";
                    string zip = null, from = "";
                    List<PackInfo> bl = Finder.FindBuildFiles(r, appDir);
                    foreach (PackInfo pk in bl)
                    {
                        if (!pk.HasKeybinds) continue;
                        zip = pk.Path; from = Path.GetFileName(pk.Path) + " от " + pk.When + (pk.Source.Length > 0 ? ", с " + pk.Source : "");
                        break;
                    }
                    j.Label = "читаю клавиши…";
                    return new object[] { Keys.Load(r, ml, zip), from };
                }, delegate (Job j)
                {
                    if (j.Err != null) { ErrorPage("Не получилось прочитать клавиши", j.Err); return; }
                    object[] o = (object[])j.Res;
                    ShowKeys((KeyModel)o[0], (string)o[1]);
                });
            });
        }

        void ShowKeys(KeyModel m, string from)
        {
            kM = m;
            if (m.HasHost) m.HostFrom = from;
            kOnlyConf = false; kShowAll = false; kMode = 0; kCap = 0; kIgnore = 0; kNote = ""; kSel = 0; kScroll = 0;
            Page p = NewPage("КЛАВИШИ");
            p.Kind = "keys";
            p.OnKey = KeysKey; p.Draw = DrawKeys; p.Tick = KeysTick;
            p.Keys = m.HasHost
                ? "[Enter] Сменить [Del] Снять [T] Как у хоста [A] Все [C] Конфликты [V] MCM [S] Сохранить [Esc] Назад"
                : "[Enter] Сменить   [Del] Снять   [C] Конфликты   [V] Все MCM   [S] Сохранить   [Esc] Назад";
            pg = p;
            KeysView(null);
        }

        KeyRow KeysCur() { return kSel >= 0 && kSel < kView.Count && !kView[kSel].Header ? kView[kSel] : null; }

        void KeysView(KeyRow keep)
        {
            if (keep == null) keep = KeysCur();
            kView = new List<KeyRow>();
            string grp = null;
            foreach (KeyRow r in kM.Rows)
            {
                if (kOnlyConf) { if (r.Flag == ' ') continue; }
                else if (r.Mcm && !kShowAll && r.Own.Length == 0 && !(r.HostKnown && r.Host.Length > 0)) continue;
                if (r.Group != grp)
                {
                    grp = r.Group;
                    KeyRow h = new KeyRow(); h.Header = true; h.Name = grp;
                    kView.Add(h);
                }
                kView.Add(r);
            }
            int i = keep != null ? kView.IndexOf(keep) : -1;
            if (i < 0) { i = 0; while (i < kView.Count && kView[i].Header) i++; }
            kSel = i;
        }

        void KeysMove(int dir)
        {
            int i = kSel;
            while (true)
            {
                i += dir;
                if (i < 0 || i >= kView.Count) return;
                if (!kView[i].Header) { kSel = i; return; }
            }
        }

        bool KeysKey(ConsoleKeyInfo k)
        {
            if (kCap != 0 || clock.Elapsed.TotalSeconds < kIgnore) return true;
            bool shift = (k.Modifiers & ConsoleModifiers.Shift) != 0;
            if (kMode == 1)
            {
                if (k.Key == ConsoleKey.S) KeysSave();
                else if (k.Key == ConsoleKey.N) HubHome();
                else if (k.Key == ConsoleKey.Escape) kMode = 0;
                return true;
            }
            if (kMode == 2)
            {
                if (k.Key == ConsoleKey.Enter || k.Key == ConsoleKey.Y)
                {
                    int n;
                    kNote = Keys.TakeAll(kM, out n);
                    if (kNote.Length == 0) kNote = "Взял клавиши хоста: " + n;
                    kMode = 0; KeysView(null);
                }
                else if (k.Key == ConsoleKey.Escape || k.Key == ConsoleKey.N) kMode = 0;
                return true;
            }
            KeyRow r = KeysCur();
            switch (k.Key)
            {
                case ConsoleKey.UpArrow: KeysMove(-1); break;
                case ConsoleKey.DownArrow: KeysMove(1); break;
                case ConsoleKey.PageUp: for (int i = 0; i < 6; i++) KeysMove(-1); break;
                case ConsoleKey.PageDown: for (int i = 0; i < 6; i++) KeysMove(1); break;
                case ConsoleKey.Home: kSel = -1; KeysMove(1); break;
                case ConsoleKey.End: kSel = kView.Count; KeysMove(-1); break;
                case ConsoleKey.Enter: KeysCapture(r, shift); break;
                case ConsoleKey.D2: case ConsoleKey.NumPad2: KeysCapture(r, true); break;
                case ConsoleKey.Delete: if (r != null) KeysSet(r, shift, ""); break;
                case ConsoleKey.T:
                    if (r == null) break;
                    if (!kM.HasHost) { kNote = "Клавиш хоста нет — нужен файл сборки от хоста"; break; }
                    kNote = Keys.TakeHost(kM, r); KeysView(r);
                    break;
                case ConsoleKey.A:
                    if (!kM.HasHost) { kNote = "Клавиш хоста нет — нужен файл сборки от хоста"; break; }
                    kAllCount = 0;
                    foreach (KeyRow x in kM.Rows) if (Keys.DiffersFromHost(x)) kAllCount++;
                    if (kAllCount == 0) kNote = "У тебя уже всё как у хоста";
                    else { kMode = 2; kNote = ""; }
                    break;
                case ConsoleKey.C: kOnlyConf = !kOnlyConf; KeysView(null); break;
                case ConsoleKey.V: kShowAll = !kShowAll; KeysView(null); break;
                case ConsoleKey.S: KeysSave(); break;
                case ConsoleKey.Escape:
                    if (Keys.ChangedCount(kM) > 0) kMode = 1; else HubHome();
                    break;
            }
            return true;
        }

        void KeysCapture(KeyRow r, bool second)
        {
            if (r == null) return;
            if (r.Mcm && second) { kNote = "У клавиши MCM нет второй клавиши"; return; }
            if (simulate) { kNote = "В симуляции клавиши не ловятся"; return; }
            kNote = ""; kCap = 1; kCapSecond = second;
            kFocusCheck = KeysFocused();   // if the window cannot be recognised at all, do not block the capture
        }

        void KeysSet(KeyRow r, bool second, string key)
        {
            kNote = Keys.SetKey(kM, r, second, key);
            KeysView(r);
        }

        static string KeysDown()
        {
            foreach (int vk in Keys.PollVks) if ((GetAsyncKeyState(vk) & 0x8000) != 0) return Keys.VkName(vk);
            return null;
        }

        // every frame: waits until the keys are released, then takes the first key / mouse button that goes down
        void KeysTick()
        {
            if (kCap == 0) return;
            if (kCap == 2 && kFocusCheck && !KeysFocused()) return;
            if (kCap == 1) { if (KeysDown() == null) kCap = 2; return; }
            if (kCap == 3)
            {
                if (KeysDown() != null) return;
                try { while (Console.KeyAvailable) Console.ReadKey(true); } catch (Exception) { }
                kCap = 0; kIgnore = clock.Elapsed.TotalSeconds + 0.2;
                return;
            }
            string n = KeysDown();
            if (n == null) return;
            kCap = 3;
            KeyRow r = KeysCur();
            if (r == null || n == "ESCAPE") { kNote = ""; return; }
            KeysSet(r, kCapSecond, n == "DELETE" ? "" : n);
        }

        void KeysSave()
        {
            if (Keys.ChangedCount(kM) == 0) { kNote = "Менять нечего — ничего не изменено"; kMode = 0; return; }
            Page before = pg;
            WhenClosed(delegate () { KeysWrite(); });
            if (pg != before && pg != null && pg.Title == "ЗАКРОЙ ИГРУ") pg.OnEsc = delegate () { pg = before; kMode = 0; };
        }

        void KeysWrite()
        {
            List<string> done = Keys.Describe(kM);
            string backup = "(в симуляции ничего не пишется)";
            List<string> prob = new List<string>(), written = new List<string>();
            try
            {
                if (!simulate)
                {
                    backup = Path.Combine(hRoot, @"GAMMA Coop\keys_backup\" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv));
                    Directory.CreateDirectory(backup);
                    bool hasU = File.Exists(kM.UserPath), hasM = kM.McmPath.Length > 0 && File.Exists(kM.McmPath);
                    if (hasU) File.Copy(kM.UserPath, Path.Combine(backup, "user.ltx"));
                    if (hasM) File.Copy(kM.McmPath, Path.Combine(backup, "axr_options.ltx"));
                    string oldU = hasU ? Keys.ReadLatin(kM.UserPath) : "";
                    string newU = Keys.ApplyUserLtx(oldU, kM);
                    string oldM = hasM ? Keys.ReadLatin(kM.McmPath) : "";
                    string newM = hasM ? Keys.ApplyMcm(oldM, kM, prob) : oldM;
                    // both new texts go to .tmp files first; the game files are replaced only when both are ready
                    List<string[]> jobs = new List<string[]>();   // {target, tmp}
                    try
                    {
                        if (newU != oldU) { Directory.CreateDirectory(Path.GetDirectoryName(kM.UserPath)); jobs.Add(new string[] { kM.UserPath, kM.UserPath + ".gc-tmp" }); File.WriteAllBytes(kM.UserPath + ".gc-tmp", Coop.Latin.GetBytes(newU)); }
                        if (newM != oldM) { jobs.Add(new string[] { kM.McmPath, kM.McmPath + ".gc-tmp" }); File.WriteAllBytes(kM.McmPath + ".gc-tmp", Coop.Latin.GetBytes(newM)); }
                        foreach (string[] jb in jobs)
                        {
                            if (File.Exists(jb[0])) File.Replace(jb[1], jb[0], null); else File.Move(jb[1], jb[0]);
                            written.Add(Path.GetFileName(jb[0]));
                        }
                    }
                    finally { foreach (string[] jb in jobs) { try { if (File.Exists(jb[1])) File.Delete(jb[1]); } catch (Exception) { } } }
                }
                Keys.MarkSaved(kM);
            }
            catch (Exception e)
            {
                Log("Клавиши не сохранены: " + e);
                string was = written.Count == 0 ? "Файлы игры не тронуты." : "Успел записать: " + string.Join(", ", written.ToArray()) + ". Остальное не записано.";
                string bk0 = backup.StartsWith("(") ? "" : " Прежние файлы лежат в: " + backup;
                InfoPage("НЕ ПОЛУЧИЛОСЬ СОХРАНИТЬ КЛАВИШИ", CBad, e.Message, "", was + bk0, "", "Закрой игру и MO2 и попробуй ещё раз.");
                return;
            }
            Log("Клавиши сохранены: " + done.Count + " изменений, копия " + backup);
            Page p = NewPage("КЛАВИШИ СОХРАНЕНЫ");
            p.Kind = "info";
            L(p, "✓ Сохранено изменений: " + done.Count, COk);
            for (int i = 0; i < done.Count && i < 5; i++) L(p, "  " + done[i], CText);
            if (done.Count > 5) L(p, "  …и ещё " + (done.Count - 5), CMuted);
            foreach (string s in prob) LW(p, "Не нашёл строку в файле MCM: " + s, CWarn);
            L(p, "", CText);
            L(p, "Прежние файлы лежат здесь:", CMuted);
            LW(p, backup, Tone[7]);
            p.Keys = "[Enter] В меню   [O] Открыть папку с копией";
            p.OnEnter = delegate (int i) { HubHome(); };
            string bk = backup;
            p.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(bk); };
            pg = p;
        }

        // the summary line under the key list (also in the window: conflicts counter)
        string KeysFooter(out int tone)
        {
            string f = kOnlyConf ? "Показаны только конфликты  [C] — показать все" : "Конфликтов: " + kM.Conflicts + " (точно) + " + kM.Possible + " (возможно)  [C] — показать только их";
            int changed = Keys.ChangedCount(kM);
            if (changed > 0) f += "  ·  не сохранено: " + changed;
            tone = kM.Conflicts > 0 ? CBad : (kM.Possible > 0 ? CWarn : COk);
            return f;
        }

        void DrawKeys(Page p)
        {
            Put(7, 23, "Действие", CMuted); Put(46, 23, "Моя", CMuted);
            if (kM.HasHost) Put(67, 23, "У хоста", CMuted);
            const int win = 6;
            if (kSel >= kView.Count) kSel = Math.Max(0, kView.Count - 1);
            if (kSel < kScroll) kScroll = kSel;
            if (kSel > 0 && kSel < kView.Count && kView[kSel - 1].Header && kScroll > kSel - 1) kScroll = kSel - 1;
            if (kSel >= kScroll + win) kScroll = kSel - win + 1;
            if (kScroll < 0) kScroll = 0;
            if (kView.Count == 0) Put(7, 25, kOnlyConf ? "Конфликтов нет ✓" : "Клавиш не нашёл", kOnlyConf ? COk : CWarn);
            for (int i = kScroll; i < kScroll + win && i < kView.Count; i++)
            {
                int y = 24 + (i - kScroll);
                KeyRow r = kView[i];
                if (r.Header) { Put(5, y, "── " + r.Name + " " + new string('─', Math.Max(0, 84 - r.Name.Length)), Tone[5]); continue; }
                bool sel = i == kSel;
                Put(5, y, sel ? "▸" : " ", Tone[5]);
                Put(7, y, Trunc(r.Name, 37), sel ? Tone[7] : CText);
                Put(46, y, Trunc(Keys.KeyText(r, false) + (r.Changed ? " *" : ""), 20), r.Changed ? COk : (sel ? Tone[7] : CText));
                if (kM.HasHost) Put(67, y, Trunc(Keys.KeyText(r, true), 20), !r.HostKnown ? CDim : (Keys.DiffersFromHost(r) ? CWarn : CDim));
                if (r.Flag == '!') Put(89, y, "!", CBad); else if (r.Flag == '?') Put(89, y, "?", CWarn);
            }
            if (kScroll > 0) Put(93, 24, "▲", CMuted);
            if (kScroll + win < kView.Count) Put(93, 24 + win - 1, "▼", CMuted);
            KeyRow s = KeysCur();
            if (s != null)
            {
                string d = s.Note.Length > 0 ? s.Note : (s.Mcm ? "MCM: " + s.Id : "Действие: " + s.Id + " · Shift+Enter или [2] — вторая клавиша");
                Put(5, 30, Trunc(d, 90), s.Flag == '!' ? CBad : (s.Flag == '?' ? CWarn : CMuted));
            }
            if (kCap == 1) Put(5, 31, "Отпусти все клавиши…", CWarn);
            else if (kCap != 0) Put(5, 31, "Нажми новую клавишу (мышь тоже можно). Esc — отмена, Del — снять клавишу", CWarn);
            else if (kMode == 1) Put(5, 31, "Сохранить? [S] да  [N] нет  Esc — остаться", CWarn);
            else if (kMode == 2) Put(5, 31, "Взять клавиши хоста для " + kAllCount + " строк? [Enter] да  [Esc] нет", CWarn);
            else
            {
                int fc;
                string f = KeysFooter(out fc);
                Put(5, 31, Trunc(f, 90), fc);
            }
            if (kCap != 0 && s != null && s.Mcm && s.ModCode != 0) Put(5, 32, "Модификатор: " + Keys.ModName(s.ModCode) + " — меняется в MCM", CWarn);
            else if (kNote.Length > 0) Put(5, 32, Trunc(kNote, 90), CWarn);
            else if (!kM.HasHost) Put(5, 32, "Клавиши хоста появятся, когда здесь будет файл сборки от хоста", CDim);
            else if (kM.HostFrom.Length > 0) Put(5, 32, Trunc("Клавиши хоста: " + kM.HostFrom, 90), CDim);
        }

        // ------------------------------------------------------------ [V] Графика
        GfxModel xM;
        int xSel, xScroll;
        int xMode;                     // 0 list, 1 "leave without saving?"
        string xNote = "";

        void StartGfx()
        {
            PickRoot(null, delegate (string r)
            {
                hRoot = r;
                RunJob("Читаю настройки графики и смотрю железо (файлы игры только читаются)…", delegate (Job j)
                {
                    if (simulate) { SimWork(j, "читаю user.ltx и меню настроек", 300); return Graphics.Demo(); }
                    string gamma = Path.Combine(r, "GAMMA");
                    string ml = Path.Combine(gamma, @"profiles\" + Coop.ActiveProfile(gamma) + @"\modlist.txt");
                    j.Label = "читаю настройки и смотрю железо…";
                    return Graphics.Load(r, ml);
                }, delegate (Job j)
                {
                    if (j.Err != null) { ErrorPage("Не получилось прочитать настройки графики", j.Err); return; }
                    ShowGfx((GfxModel)j.Res);
                });
            });
        }

        void ShowGfx(GfxModel m)
        {
            xM = m; xMode = 0; xNote = ""; xSel = 0; xScroll = 0;
            Page p = NewPage("ГРАФИКА");
            p.Kind = "gfx";
            p.OnKey = GfxKey; p.Draw = DrawGfx;
            pg = p;
        }

        bool GfxKey(ConsoleKeyInfo k)
        {
            if (xMode == 1)
            {
                if (k.Key == ConsoleKey.S) { GfxSave(); return true; }
                if (k.Key == ConsoleKey.Escape) { HubHome(); return true; }
                xMode = 0;
            }
            xNote = "";
            GfxRow r = xM.Rows[xSel];
            switch (k.Key)
            {
                case ConsoleKey.UpArrow: if (xSel > 0) xSel--; break;
                case ConsoleKey.DownArrow: if (xSel < xM.Rows.Count - 1) xSel++; break;
                case ConsoleKey.PageUp: xSel = Math.Max(0, xSel - 5); break;
                case ConsoleKey.PageDown: xSel = Math.Min(xM.Rows.Count - 1, xSel + 5); break;
                case ConsoleKey.Home: xSel = 0; break;
                case ConsoleKey.End: xSel = xM.Rows.Count - 1; break;
                case ConsoleKey.LeftArrow: Graphics.Step(r, -1); break;
                case ConsoleKey.RightArrow: Graphics.Step(r, 1); break;
                case ConsoleKey.D1: case ConsoleKey.NumPad1: GfxPreset(0); break;
                case ConsoleKey.D2: case ConsoleKey.NumPad2: GfxPreset(1); break;
                case ConsoleKey.D3: case ConsoleKey.NumPad3: GfxPreset(2); break;
                case ConsoleKey.D4: case ConsoleKey.NumPad4: GfxPreset(3); break;
                case ConsoleKey.A: GfxPreset(xM.Reco); break;
                case ConsoleKey.R: Graphics.Reset(xM); xNote = "Вернул значения из файлов"; break;
                case ConsoleKey.S: GfxSave(); break;
                case ConsoleKey.Escape:
                    if (Graphics.ChangedCount(xM) > 0) xMode = 1; else HubHome();
                    break;
            }
            return true;
        }

        void GfxPreset(int p)
        {
            Graphics.ApplyPreset(xM, p);
            xNote = "Пресет «" + Graphics.PresetNames[p] + "»: личные строки не тронуты, в файлы ничего не записано до [S]";
        }

        void GfxSave()
        {
            if (Graphics.ChangedCount(xM) == 0) { xNote = "Менять нечего — ничего не изменено"; xMode = 0; return; }
            Page before = pg;
            WhenClosed(delegate () { GfxWrite(); });
            if (pg != before && pg != null && pg.Title == "ЗАКРОЙ ИГРУ") pg.OnEsc = delegate () { pg = before; xMode = 0; };
        }

        void GfxWrite()
        {
            List<string> done = Graphics.Describe(xM);
            string backup = "(в симуляции ничего не пишется)";
            List<string> prob = new List<string>(), written = new List<string>();
            try
            {
                if (!simulate)
                {
                    backup = Path.Combine(hRoot, @"GAMMA Coop\graphics_backup\" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv));
                    Directory.CreateDirectory(backup);
                    bool hasU = File.Exists(xM.UserPath), hasM = xM.AxrPath.Length > 0 && File.Exists(xM.AxrPath);
                    if (hasU) File.Copy(xM.UserPath, Path.Combine(backup, "user.ltx"));
                    if (hasM) File.Copy(xM.AxrPath, Path.Combine(backup, "axr_options.ltx"));
                    string oldU = hasU ? Keys.ReadLatin(xM.UserPath) : "";
                    string newU = Graphics.ApplyUserLtx(oldU, xM);
                    string oldM = hasM ? Keys.ReadLatin(xM.AxrPath) : "";
                    string newM = hasM ? Graphics.ApplyAxr(oldM, xM, prob) : oldM;
                    // both new texts go to .tmp files first; the game files are replaced only when both are ready
                    List<string[]> jobs = new List<string[]>();   // {target, tmp}
                    try
                    {
                        if (newU != oldU) { Directory.CreateDirectory(Path.GetDirectoryName(xM.UserPath)); jobs.Add(new string[] { xM.UserPath, xM.UserPath + ".gc-tmp" }); File.WriteAllBytes(xM.UserPath + ".gc-tmp", Coop.Latin.GetBytes(newU)); }
                        if (newM != oldM) { jobs.Add(new string[] { xM.AxrPath, xM.AxrPath + ".gc-tmp" }); File.WriteAllBytes(xM.AxrPath + ".gc-tmp", Coop.Latin.GetBytes(newM)); }
                        foreach (string[] jb in jobs)
                        {
                            if (File.Exists(jb[0])) File.Replace(jb[1], jb[0], null); else File.Move(jb[1], jb[0]);
                            written.Add(Path.GetFileName(jb[0]));
                        }
                    }
                    finally { foreach (string[] jb in jobs) { try { if (File.Exists(jb[1])) File.Delete(jb[1]); } catch (Exception) { } } }
                }
                Graphics.MarkSaved(xM);
            }
            catch (Exception e)
            {
                Log("Графика не сохранена: " + e);
                string was = written.Count == 0 ? "Файлы игры не тронуты." : "Успел записать: " + string.Join(", ", written.ToArray()) + ". Остальное не записано.";
                string bk0 = backup.StartsWith("(") ? "" : " Прежние файлы лежат в: " + backup;
                InfoPage("НЕ ПОЛУЧИЛОСЬ СОХРАНИТЬ ГРАФИКУ", CBad, e.Message, "", was + bk0, "", "Закрой игру и MO2 и попробуй ещё раз.");
                return;
            }
            Log("Графика сохранена: " + done.Count + " изменений, копия " + backup);
            Page p = NewPage("ГРАФИКА СОХРАНЕНА");
            p.Kind = "info";
            L(p, "✓ Сохранено изменений: " + done.Count, COk);
            for (int i = 0; i < done.Count && i < 3; i++) L(p, "  " + done[i], CText);
            if (done.Count > 3) L(p, "  …и ещё " + (done.Count - 3), CMuted);
            if (prob.Count > 0) L(p, "Только в user.ltx (в меню игры этих пунктов нет): " + string.Join(", ", prob.ToArray()), CMuted);
            L(p, "Игра подхватит настройки при следующем запуске.", CText);
            L(p, "Прежние файлы лежат здесь:", CMuted);
            LW(p, backup, Tone[7]);
            p.Keys = "[Enter] В меню   [O] Открыть папку с копией";
            p.OnEnter = delegate (int i) { HubHome(); };
            string bk = backup;
            p.Hot[ConsoleKey.O] = delegate () { OpenInExplorer(bk); };
            pg = p;
        }

        void DrawGfx(Page p)
        {
            GfxModel m = xM;
            int changed = Graphics.ChangedCount(m);
            p.Keys = "[↑↓←→] Менять  [1-4] Пресет  [A] Реком.  [R] Сброс  [S] Сохранить  [Esc] Назад" + (changed > 0 ? "  · изменено: " + changed : "");
            Put(5, 23, Trunc(Graphics.HwLine1(m.Hw), 90), CMuted);
            Put(5, 24, Trunc(Graphics.HwLine2(m.Hw), 90), CMuted);
            int cp = Graphics.CurrentPreset(m);
            string now = "Сейчас: " + (cp >= 0 ? Graphics.PresetNames[cp] : "свои настройки");
            Put(5, 25, now, cp >= 0 ? COk : CText);
            string rec = (m.HwKnown ? "Рекомендуем: " : "Железо не определилось, рекомендуем: ") + Graphics.PresetNames[m.Reco] + " — [A] поставить";
            Put(5 + now.Length + 4, 25, Trunc(rec, 90 - now.Length - 4), Tone[7]);
            const int win = 5;
            int n = m.Rows.Count;
            if (xSel < xScroll) xScroll = xSel;
            if (xSel >= xScroll + win) xScroll = xSel - win + 1;
            for (int i = xScroll; i < xScroll + win && i < n; i++)
            {
                GfxRow r = m.Rows[i];
                int y = 26 + (i - xScroll);
                bool sel = i == xSel;
                Put(5, y, sel ? "▸" : " ", Tone[5]);
                Put(7, y, Trunc(r.Name, 33), sel ? Tone[7] : CText);
                Put(41, y, Trunc(r.Label(r.Cur) + (r.Changed ? " *" : ""), 26), r.Changed ? COk : (sel ? Tone[7] : CText));
                Put(70, y, "нагрузка: " + r.Load, r.Load == "высокая" ? CWarn : CDim);
            }
            if (xScroll > 0) Put(93, 26, "▲", CMuted);
            if (xScroll + win < n) Put(93, 26 + win - 1, "▼", CMuted);
            Put(5, 31, Trunc(GfxDetail(), 90), CMuted);
            string gn = GfxNote();
            if (xMode == 1) Put(5, 32, "Есть несохранённые изменения: S — сохранить, Esc — выйти без сохранения", CWarn);
            else if (gn.Length > 0) Put(5, 32, Trunc(gn, 90), CWarn);
            else Put(5, 32, "Пока не нажмёшь [S], в файлы игры ничего не пишется", CDim);
        }

        // the line about the selected setting (also in the window)
        string GfxDetail()
        {
            GfxRow s = xM.Rows[xSel];
            string d = s.Cmd + (s.Preset ? "" : " · личная настройка, пресеты её не меняют");
            if (s.Cmd == "r__detail_density") d += " · в файле: меньше число — больше травы";
            if (!s.Changed && s.InAxr && !Graphics.SameVal(s, Graphics.AxrAsUser(s), s.Cur)) d += " · в меню игры сейчас: " + s.Label(Graphics.AxrAsUser(s));
            return d;
        }

        // the warning line: what the last key did, else the "not native" note; "" = none
        string GfxNote()
        {
            if (xNote.Length > 0) return xNote;
            return Graphics.NonNativeNote(xM);
        }

        // ------------------------------------------------------------ repair file from the host ([2] / [4])
        // before the usual flow: is there a GAMMA_Coop_repair_*.zip that was not applied yet? cont() goes on with the usual flow
        void OfferRepairFile(string r, Action cont)
        {
            RunJob("Ищу файл починки от хоста…", delegate (Job j)
            {
                if (simulate)
                {
                    SimWork(j, "смотрю папки", 300);
                    List<RepairInfo> s = new List<RepairInfo>();
                    if (simRepairFile)
                    {
                        RepairInfo ri = new RepairInfo();
                        ri.Path = @"C:\Users\Player\Downloads\GAMMA_Coop_repair_20261126-1510.zip"; ri.Source = "HOST-PC"; ri.Where = "Загрузки"; ri.Size = 52428800;
                        ri.CreatedUtc = new DateTime(2026, 11, 26, 10, 10, 0, DateTimeKind.Utc);
                        ri.Mods.Add("312- Gunslinger Guns for Anomaly - Teivazcz & Gunslinger Team"); ri.Mods.Add("G.A.M.M.A. UI");
                        if (simRepairLight) { ri.Light = true; ri.FileCount = 5886; ri.RemoveCount = 1; }
                        s.Add(ri);
                    }
                    return s;
                }
                return Finder.FindRepairFiles(r, appDir);
            }, delegate (Job j)
            {
                List<RepairInfo> l = j.Res as List<RepairInfo>;
                if (l == null || l.Count == 0) { cont(); return; }
                RepairInfo ri = l[0];
                Page p = NewPage("ФАЙЛ ПОЧИНКИ ОТ ХОСТА");
                p.Kind = "repairOffer";
                L(p, "Нашёл файл починки: " + ri.When + " · с " + (ri.Source.Length > 0 ? ri.Source : "?") + " · " + ri.Where + " · " + Mb(ri.Size) + " МБ", CText);
                LW(p, ri.Path, CMuted);
                LW(p, "Моды (" + ri.Mods.Count + "): " + string.Join(", ", ri.Mods.ToArray()), Tone[7]);
                L(p, "", CText);
                if (ri.Light)
                    LW(p, "Заменю " + Fls(ri.FileCount) + " в " + ri.Mods.Count + " " + Plural(ri.Mods.Count, "моде", "модах", "модах") + " (остальные файлы модов не трогаю)" + (ri.RemoveCount > 0 ? ", уберу " + Cfgs(ri.RemoveCount) : "") + "; старые файлы — в GAMMA Coop\\backup, лишние — в GAMMA Coop\\removed_extras.", CMuted);
                else
                    LW(p, "Эти папки модов заменятся целиком, твои старые уйдут в резерв (GAMMA Coop\\backup).", CMuted);
                p.Keys = "[Enter] Применить файл починки   [S] Пропустить   [Esc] Назад";
                p.OnEnter = delegate (int i) { WhenClosed(delegate () { RepairZipNow(ri); }); };
                p.Hot[ConsoleKey.S] = delegate () { cont(); };
                pg = p;
            });
        }

        void RepairZipNow(RepairInfo ri)
        {
            root = hRoot; pathRelaxed = true;
            pg = null;
            if (!simulate) WriteLastRoot(root);
            BeginRepair(null, ri.Path);
            if (screen != 2) { pathRelaxed = false; screen = 3; }
        }

        // ------------------------------------------------------------ an update that never finished
        string pendRoot;               // game folder whose update_journal.json says "running"

        List<string> PendingRoots()
        {
            List<string> l = new List<string>();
            if (simulate) { if (simPendRoot != null) l.Add(simPendRoot); return l; }
            l.Add(root);
            try { string lr = Path.Combine(appDir, "last_root.txt"); if (File.Exists(lr)) l.Add(File.ReadAllText(lr, Encoding.UTF8).Trim().TrimEnd('\\')); } catch (Exception) { }
            if (loadRoot != null) l.Add(loadRoot);
            return l;
        }

        // power cut / kill during [U]: before anything else offer to put the mods back. true = the offer is on the screen
        bool CheckPendingUpdate()
        {
            foreach (string r in PendingRoots())
            {
                if (string.IsNullOrEmpty(r)) continue;
                try { if (!Directory.Exists(r) || !UpdateGuard.Pending(r)) continue; } catch (Exception) { continue; }
                pendRoot = r;
                Log("Найдено незаконченное обновление в " + r);
                ShowPending(r);
                return true;
            }
            return false;
        }

        void ShowPending(string r)
        {
            UpdateJournal j = UpdateGuard.Load(r);
            if (j == null || j.State != "running") { pendRoot = null; HubHome(); return; }
            Page p = NewPage("ОБНОВЛЕНИЕ НЕ ЗАКОНЧЕНО");
            p.Kind = "pending";
            LW(p, "Прошлое обновление G.A.M.M.A. оборвалось (" + j.Started.Replace('T', ' ') + "): часть модов может остаться наполовину заменённой — игра тогда вылетает с ошибкой вроде «Can't find include file».", CWarn);
            L(p, "", CText);
            if (j.Copied) LW(p, "Старые моды лежат в резерве (" + j.Backup + ") — верну их как были. Это безопасно.", CText);
            else LW(p, "Копия старых модов не успела записаться, а значит игра ещё не менялась — просто уберу недоделанную копию.", CText);
            string keys = "[Enter/R] Вернуть как было (рекомендую)   [Esc] В меню";
            if (j.Copied && j.BuildPath.Length > 0 && File.Exists(j.BuildPath))
            {
                L(p, "", CText);
                LW(p, "Или продолжить обновление с места (файл сборки " + Path.GetFileName(j.BuildPath) + "): [U] — откроется обычный экран загрузки сборки, там снова [U].", CMuted);
                string bp = j.BuildPath;
                p.Hot[ConsoleKey.U] = delegate () { StartLoad(bp, r); };
                keys = "[Enter/R] Вернуть как было (рекомендую)   [U] Продолжить   [Esc] В меню";
            }
            p.Keys = keys;
            p.OnEnter = delegate (int i) { RestorePending(r, j); };
            p.Hot[ConsoleKey.R] = delegate () { RestorePending(r, j); };
            pg = p; screen = 3;
        }

        void RestorePending(string r, UpdateJournal j)
        {
            WhenClosed(delegate ()
            {
                RunJob("Возвращаю моды как были…", delegate (Job w)
                {
                    if (simulate && !simPendReal) { SimWork(w, "возвращаю моды", 500); return 0; }
                    return UpdateGuard.Rollback(r, j, Log, delegate (double f, string lb) { w.Pct = f; w.Label = lb; });
                }, delegate (Job w)
                {
                    if (w.Err != null)
                    {
                        InfoPage("НЕ ПОЛУЧИЛОСЬ ВЕРНУТЬ МОДЫ", CBad, w.Err, "", "Резерв остался в GAMMA Coop\\backup — ничего не потеряно. Закрой игру и MO2 и попробуй ещё раз.");
                        return;
                    }
                    pendRoot = null;
                    InfoPage("ГОТОВО", COk, "Моды возвращены как были.", "", "Игру можно запускать. Обновить G.A.M.M.A. до версии друга можно снова: [2] Загрузить сборку → [U].");
                });
            });
        }

        // ------------------------------------------------------------ headless simulation of the hub flows (no disk writes)
        static ConsoleKeyInfo Key(ConsoleKey k, char c) { return new ConsoleKeyInfo(c, k, false, false, false); }

        void RunEngineSim()
        {
            for (int i = 0; i < 6000 && eng.Phase != Phase.Done && eng.Phase != Phase.Failed; i++)
                eng.Pump(eng.Phase == Phase.RateLimit ? 500 : 30);
        }

        string RunHubSim(Action<string> emit)
        {
            syncJobs = true;
            int frames = 0;
            Action<string> em = delegate (string s) { emit(s); frames++; };
            ConsoleKeyInfo enter = Key(ConsoleKey.Enter, '\r'), esc = Key(ConsoleKey.Escape, (char)27);
            screen = 3; pg = null;
            em("hub: menu");
            HubKey(Key(ConsoleKey.DownArrow, '\0')); em("hub: menu, [2] selected");

            // [3] save
            simLocalSend.Clear();
            HubEnter(2); em("hub: [3] choose profile");
            HubKey(Key(ConsoleKey.UpArrow, '\0')); em("hub: [3] profile G.A.M.M.A selected");
            HubKey(enter); em("hub: [3] build saved");
            bool simSaveOk = pg != null && pg.Title == "СБОРКА ГОТОВА";
            bool lsOk = simLocalSend.Count == 1 && simLocalSend[0] == @"C:\Users\Player\Downloads\GAMMA_Coop_build_20261126-1405.zip";   // auto-start right after the save
            HubKey(Key(ConsoleKey.R, 'r')); em("hub: [3] rename the source profile");
            HubKey(Key(ConsoleKey.End, '\0'));   // the old name comes selected; End keeps it and adds to it
            HubKey(Key(ConsoleKey.Spacebar, ' ')); HubKey(Key(ConsoleKey.D2, '2'));
            lastCharT = -1;   // typed by a person, not a paste burst
            HubKey(enter); em("hub: [3] profile renamed after saving");
            simSaveOk = simSaveOk && simProfiles != null && simProfiles.Contains("G.A.M.M.A 2") && pg != null && pg.Title == "СБОРКА ГОТОВА"
                && string.Join("\n", pg.Lines.ToArray()).Contains("GAMMA_Coop_build_G.A.M.M.A 2_20261126-1405.zip");
            simProfiles = null;
            // [R] does not re-send; [S] sends the renamed file
            lsOk = lsOk && simLocalSend.Count == 1;
            HubKey(Key(ConsoleKey.S, 's')); em("hub: [3] [S] LocalSend after the rename");
            lsOk = lsOk && simLocalSend.Count == 2 && simLocalSend[1] == @"C:\Users\Player\Downloads\GAMMA_Coop_build_G.A.M.M.A 2_20261126-1405.zip";
            HubKey(enter);

            // [2] load: the same build is already installed
            simSame = true; simGammaDiff = false;
            HubEnter(1); em("hub: [2] build list");
            HubKey(enter); em("hub: [2] diff, already up to date");
            HubKey(esc); HubKey(esc);

            // [2] load: GAMMA versions differ -> [U]
            simSame = true; simGammaDiff = true;   // build already applied, GAMMA base differs: [U] must still be offered
            HubEnter(1); HubKey(enter); em("hub: [2] diff, already applied but other GAMMA version");
            HubKey(Key(ConsoleKey.U, 'u'));
            string upd = "no engine";
            if (eng != null)
            {
                bool isUpdate = eng.Update;
                bool anomalyItem = false;
                HashSet<string> seenMods = new HashSet<string>();
                for (int i = 0; i < 6000 && eng.Phase != Phase.Done && eng.Phase != Phase.Failed; i++)
                {
                    eng.Pump(eng.Phase == Phase.RateLimit ? 500 : 0.5);
                    if (i == 40) { confirmStop = true; em("hub: [U] Esc asks to confirm"); confirmStop = false; }
                    // incremental: Anomaly must never be downloaded in update mode, and only the few differing mods
                    foreach (string k in new List<string>(eng.Items.Keys)) { if (k.IndexOf("Anomaly", StringComparison.OrdinalIgnoreCase) >= 0) anomalyItem = true; if (k.StartsWith("Updated_Mod_")) seenMods.Add(k); }
                }
                em("hub: [2] update + apply, " + eng.Phase);
                upd = isUpdate + "/" + eng.Phase + (!anomalyItem && seenMods.Count == 4 ? "" : "/NOT-INCREMENTAL");
                eng.Stop(); eng = null;
            }
            screen = 3; pg = null;

            // [2] load: other GAMMA version but no CLI list of installed mods -> no [U] offered
            simNoList = true;
            HubEnter(1); HubKey(enter); em("hub: [2] diff, other GAMMA version, no [U]");
            // no CLI list: [U] is the explicit full sync with a confirm page
            Action u0 = pg != null && pg.Hot.ContainsKey(ConsoleKey.U) ? pg.Hot[ConsoleKey.U] : null;
            if (u0 != null) u0();
            em("hub: [2] full sync confirm");
            string noU = (u0 != null && pg != null && pg.Title == "ПОЛНАЯ СИНХРОНИЗАЦИЯ БАЗЫ G.A.M.M.A.").ToString();
            simNoList = false;
            simSame = false;
            HubKey(esc); HubKey(esc);
            screen = 3; pg = null;

            // [2] load: plain apply
            simGammaDiff = false;
            HubEnter(1); HubKey(enter); em("hub: [2] diff, normal");
            HubKey(enter);
            string app = "no engine";
            if (eng != null)
            {
                for (int i = 0; i < 12 && eng.Phase != Phase.Done; i++) { eng.Pump(1); if (i == 3) em("hub: [2] applying"); }
                RunEngineSim();
                em("hub: [2] applied, " + eng.Phase);
                app = eng.Load + "/" + eng.Phase;
                eng.Stop(); eng = null;
            }
            screen = 3; pg = null;

            // [4] repair from the hub
            HubEnter(3); em("hub: [4] repair confirm");
            HubKey(enter);
            string rep = "no engine";
            if (eng != null)
            {
                RunEngineSim();
                rep = eng.Phase.ToString();
                eng.Stop(); eng = null;
            }
            screen = 3; pg = null;

            // [5] integrity: intact, then broken mods
            simIntegrityBad = false;
            HubEnter(4); em("hub: [5] integrity, all fine");
            string intOk = (pg != null && pg.Title == "ЦЕЛОСТНОСТЬ МОДОВ" && pg.Lines[0].StartsWith("✓")).ToString();
            HubKey(enter);
            simIntegrityBad = true;
            HubEnter(4); em("hub: [5] integrity, broken mods");
            string intBad = (pg != null && pg.Lines[0].StartsWith("✗")).ToString();
            HubKey(enter);
            simIntegrityBad = false;
            screen = 3; pg = null;

            // [H] the host builds a repair file from a friend's report
            HubKey(Key(ConsoleKey.H, 'h')); em("hub: [H] friend's reports");
            HubKey(enter); em("hub: [H] confirm");
            HubKey(enter); em("hub: [H] repair file saved");
            string hostOk = (pg != null && pg.Title == "ФАЙЛ ПОЧИНКИ ГОТОВ").ToString();
            HubKey(enter);
            screen = 3; pg = null;

            // [G] the host makes the base file for a friend
            HubKey(Key(ConsoleKey.G, 'g')); em("hub: [G] base file confirm");
            HubKey(enter); em("hub: [G] base file saved");
            string baseOk = (pg != null && pg.Title == "ФАЙЛ БАЗЫ ГОТОВ").ToString();
            HubKey(enter);
            screen = 3; pg = null;

            // [K] the key screen: open, move down, back to the menu
            HubKey(Key(ConsoleKey.K, 'k')); em("hub: [K] keys");
            string keysOk = (pg != null && pg.Title == "КЛАВИШИ" && kView.Count > 3).ToString();
            HubKey(Key(ConsoleKey.DownArrow, '\0')); em("hub: [K] keys, next row");
            HubKey(Key(ConsoleKey.C, 'c')); em("hub: [K] keys, conflicts only");
            keysOk += "/" + (kView.Count > 0).ToString();
            HubKey(Key(ConsoleKey.C, 'c'));
            HubKey(esc);
            keysOk += "/" + (pg == null).ToString();
            screen = 3; pg = null;

            // [V] the graphics screen: open, preset 3, save, back to the menu
            HubKey(Key(ConsoleKey.V, 'v')); em("hub: [V] graphics");
            string gfxOk = (pg != null && pg.Title == "ГРАФИКА" && xM.Rows.Count == 22).ToString();
            HubKey(Key(ConsoleKey.D3, '3')); em("hub: [V] graphics, preset 3");
            gfxOk += "/" + (Graphics.CurrentPreset(xM) == 2 && Graphics.ChangedCount(xM) > 0).ToString();
            HubKey(Key(ConsoleKey.S, 's')); em("hub: [V] graphics saved");
            gfxOk += "/" + (pg != null && pg.Title == "ГРАФИКА СОХРАНЕНА" && Graphics.ChangedCount(xM) == 0).ToString();
            HubKey(enter);
            gfxOk += "/" + (pg == null).ToString();
            screen = 3; pg = null;

            // [L] crash logs: a fake game folder with two dumps (an old one, a new one with a FATAL ERROR log); opening the hub saves them
            string crashOk = "no";
            string crashTmp = Path.Combine(Path.GetTempPath(), "gc_hubcrash_" + Guid.NewGuid().ToString("N"));
            try
            {
                MakeCrashRoot(crashTmp);
                simCrashRoot = crashTmp;
                crashChecked.Clear();
                CrashCheck();
                string cm = msg ?? "";
                em("hub: crash logs saved on open");
                HubKey(Key(ConsoleKey.L, 'l')); em("hub: [L] crashes");
                bool two = pg != null && pg.Title == "ВЫЛЕТЫ" && pg.Items != null && pg.Items.Count == 2;
                HubKey(Key(ConsoleKey.DownArrow, '\0')); em("hub: [L] crashes, next");
                HubKey(enter);
                bool sel = pg != null && pg.Sel == 1;
                HubKey(esc); em("hub: [L] back");
                crashOk = (cm.Contains("Сохранено вылетов: 2") && two && sel && pg == null).ToString();
            }
            catch (Exception ex) { crashOk = "ошибка " + ex.Message; }
            finally { simCrashRoot = null; crashChecked.Clear(); try { Directory.Delete(crashTmp, true); } catch (Exception) { } }
            screen = 3; pg = null; msg = null;

            // the pre-launch sync check on hub open: a friend whose mod differs, then a host who changed mods after saving
            string syncOk = "no";
            string syncTmp = Path.Combine(Path.GetTempPath(), "gc_hubsync_" + Guid.NewGuid().ToString("N"));
            try
            {
                MakeSyncRoot(syncTmp);
                WF(syncTmp, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=BBBB\r\n");
                simCrashRoot = syncTmp;
                crashChecked.Clear(); msg = null;
                CrashCheck();
                string fm = msg ?? "";
                em("hub: sync check, friend");
                SyncCheck.SetLastSaved(syncTmp, MakeSyncZip(Path.Combine(syncTmp, @"GAMMA Coop\saved\h.zip"), syncTmp, "bid9", "2026-11-28T10:00:00Z"));
                WF(syncTmp, @"GAMMA\mods\ModD\gamedata\d.ltx", "value=CCCC\r\n");
                crashChecked.Clear(); msg = null;
                CrashCheck();
                string hm = msg ?? "";
                em("hub: sync check, host");
                syncOk = (fm.Contains("Игра отличается от сборки хоста (1") && hm.Contains("Моды изменились после последней сборки (1")).ToString();
            }
            catch (Exception ex) { syncOk = "ошибка " + ex.Message; }
            finally { simCrashRoot = null; crashChecked.Clear(); try { Directory.Delete(syncTmp, true); } catch (Exception) { } }
            screen = 3; pg = null; msg = null;

            // the voice firewall rule on hub open: skipped without the exe, built correctly with it
            string fwOk = "no";
            string fwTmp = Path.Combine(Path.GetTempPath(), "gc_hubfw_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(fwTmp);
                simCrashRoot = fwTmp;
                Coop.SimFwCommands.Clear(); crashChecked.Clear();
                CrashCheck();
                bool skipped = Coop.SimFwCommands.Count == 0;
                string vexe = Coop.VoiceExe(fwTmp);
                Directory.CreateDirectory(Path.GetDirectoryName(vexe));
                File.WriteAllText(vexe, "x");
                crashChecked.Clear();
                CrashCheck();
                string want = "netsh advfirewall firewall add rule name=\"GAMMA Coop Voice\" dir=in action=allow program=\"" + vexe + "\" protocol=udp enable=yes profile=any";
                fwOk = (skipped && Coop.SimFwCommands.Count == 1 && Coop.SimFwCommands[0] == want).ToString();
            }
            catch (Exception ex) { fwOk = "ошибка " + ex.Message; }
            finally { simCrashRoot = null; crashChecked.Clear(); Coop.SimFwCommands.Clear(); try { Directory.Delete(fwTmp, true); } catch (Exception) { } }
            screen = 3; pg = null; msg = null;

            // [P] the play profile (picked, nothing written) and [F5] launch (recorded, no process started)
            simProfiles = null; simPlayChosen = null; simLaunch.Clear();
            string playOk, launchOk;
            try
            {
                HubKey(Key(ConsoleKey.P, 'p')); em("hub: [P] play profile page");
                bool p1 = pg != null && pg.Title == "ПРОФИЛЬ ДЛЯ ИГРЫ" && pg.Items != null && pg.Items.Count == 3 && pg.Sel == 1 && pg.Items[1].Contains("сейчас для игры") && pg.Keys.Contains("[Enter]");
                HubKey(Key(ConsoleKey.DownArrow, '\0')); HubKey(enter); em("hub: [P] play profile chosen");
                bool p2 = pg == null && simPlayChosen == "GAMMA COOP STABLE" && msg != null && msg.Contains("Профиль для игры: «GAMMA COOP STABLE»") && !File.Exists(Coop.PlayProfileFile(SimRoot));
                HubKey(Key(ConsoleKey.P, 'p'));
                bool p3 = pg != null && pg.Sel == 2 && pg.Items[2].Contains("сейчас для игры");
                HubKey(esc); em("hub: [P] play profile page closed");
                playOk = (p1 && p2 && p3 && pg == null).ToString();
                HubKey(Key(ConsoleKey.F5, '\0')); em("hub: [F5] launch");
                launchOk = (simLaunch.Count == 1 && simLaunch[0].EndsWith("GAMMA Coop.exe") && pg == null && !quit).ToString();
            }
            catch (Exception ex) { playOk = "ошибка " + ex.Message; launchOk = "ошибка"; }
            simProfiles = null; simPlayChosen = null; msg = null;
            screen = 3; pg = null;

            // [4] with a repair file from the host lying in Downloads
            simRepairFile = true;
            HubEnter(3); em("hub: [4] repair file from the host offered");
            string offer = (pg != null && pg.Title == "ФАЙЛ ПОЧИНКИ ОТ ХОСТА").ToString();
            HubKey(enter);
            string repZip = "no engine";
            if (eng != null)
            {
                RunEngineSim();
                em("hub: [4] repair file applied, " + eng.Phase);
                repZip = (eng.RepairZip != null && eng.Repair).ToString() + "/" + eng.Phase;
                eng.Stop(); eng = null;
            }
            simRepairFile = false;
            string mediaKeys = RunMediaSim() + ",\"hubChars\":\"" + RunCharsSim() + "\"," + RunSettingsSim() + "," + RunFuSim() + "," + RunAddModSim() + "," + RunTeamSim() + "," + RunA4Sim() + "," + RunA5Sim() + "," + RunUpdateSim() + "," + RunWindowGuardSim();   // their frames are not counted in hubFrames
            screen = 3; pg = null; syncJobs = false;
            return "\"hub\":\"ok\",\"hubFrames\":" + frames + ",\"hubSave\":\"" + simSaveOk + "\",\"hubUpdate\":\"" + upd + "\",\"hubNoU\":\"" + noU + "\",\"hubApply\":\"" + app + "\",\"hubRepair\":\"" + rep + "\",\"hubIntegrity\":\"" + intOk + "/" + intBad + "\",\"hubHostRepair\":\"" + hostOk + "\",\"hubBaseFile\":\"" + baseOk + "\",\"hubKeys\":\"" + keysOk + "\",\"hubGfx\":\"" + gfxOk + "\",\"hubCrash\":\"" + crashOk + "\",\"hubSync\":\"" + syncOk + "\",\"hubVoiceFw\":\"" + fwOk + "\",\"hubLocalSend\":\"" + lsOk + "\",\"hubPlay\":\"" + playOk + "\",\"hubLaunch\":\"" + launchOk + "\",\"hubRepairFile\":\"" + offer + "/" + repZip + "\"," + mediaKeys;
        }
    }
}
