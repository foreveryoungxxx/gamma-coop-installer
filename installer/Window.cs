using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using SWF = System.Windows.Forms;

namespace GammaCoop
{
    // the window UI: a WinForms form with a WebView2 that shows installer\ui (app.js renders the snapshots of View.cs);
    // every click / key of the page comes back as an action and goes through the same key handlers as the console UI.
    // Compiled only when installer\webview2 is there (gamma_coop.ps1); otherwise WindowStub.cs says "no window".
    public partial class App
    {
        static string WinTitle { get { return "G.A.M.M.A. Coop — установщик " + Coop.CurrentVersion; } }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

        // true = the window ran (code = exit code); false = it could not start, why says what (the caller falls back to the console UI)
        bool RunWindow(out int code, out string why)
        {
            code = 0; why = "";
            string wvDir = Path.Combine(appDir, "webview2"), uiDir = Path.Combine(appDir, "ui");
            if (!File.Exists(Path.Combine(uiDir, "index.html"))) { why = "нет папки ui\\index.html"; return false; }
            bool first = lockDone ? lockFirst : TakeInstanceLock();
            if (!first)
            {
                Log("Второй запуск: установщик уже запущен");
                IntPtr other = FindWindow(null, WinTitle);
                if (other != IntPtr.Zero)
                {
                    ShowWindow(other, IsIconic(other) ? 9 : 5);   // restore / show (also a window that came up hidden)
                    SetForegroundWindow(other);
                }
                else SWF.MessageBox.Show("Установщик уже запущен в другом окне", "G.A.M.M.A. Coop", SWF.MessageBoxButtons.OK, SWF.MessageBoxIcon.Information);
                return true;
            }
            try
            {
                try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }
                catch (Exception) { try { SetProcessDPIAware(); } catch (Exception) { } }
                string win = null;
                Exception fatal = null;
                Thread th = new Thread(delegate ()
                {
                    try { win = WindowMain(wvDir, uiDir); }
                    catch (Exception e) { fatal = e; }
                });
                th.SetApartmentState(ApartmentState.STA);
                th.Start();
                th.Join();
                if (fatal != null) throw new Exception("окно: " + fatal.Message, fatal);
                if (win != null) { why = win; try { singleInstance.ReleaseMutex(); singleInstance.Dispose(); } catch (Exception) { } lockDone = false; return false; }
                return true;
            }
            finally { try { if (singleInstance != null) singleInstance.ReleaseMutex(); } catch (Exception) { } }
        }

        // snapshot sending state shared by the handlers below
        class WinState
        {
            public WebView2 View;
            public bool Ready, Busy, Closing, Dev, Shown;
            public string LastJson;
            public double LastPost, LastPump;
            public readonly List<Dictionary<string, object>> Actions = new List<Dictionary<string, object>>();
            public List<string> Smoke;
            public double SmokeWait, SmokeStart;
            public bool ShotBusy;
            public string ShotsDir;   // folder the screenshots host name (shots.gammacoop.example) serves now
            public string Fail;
            public Exception Fatal;
        }

        // null = the window ran and was closed; a text = it could not start (fallback)
        string WindowMain(string wvDir, string uiDir)
        {
            try { SWF.Application.EnableVisualStyles(); SWF.Application.SetCompatibleTextRenderingDefault(false); } catch (Exception) { }
            WinState st = new WinState();
            st.Dev = Environment.GetEnvironmentVariable("GAMMA_COOP_DEV") == "1";
            string sm = Environment.GetEnvironmentVariable(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GC_MOVE")) ? "GC_SMOKE" : "GC_SMOKE_MOVE");   // a window that runs a move has its own script
            if (!string.IsNullOrEmpty(sm)) st.Smoke = new List<string>(sm.Split(';'));
            string smokeDir = Environment.GetEnvironmentVariable("GC_SMOKE_DIR");
            try
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(wvDir);
                string ver = CoreWebView2Environment.GetAvailableBrowserVersionString();
                Log("WebView2: " + ver);
            }
            catch (Exception e) { return "WebView2 недоступен: " + e.Message; }

            ed.Limit = 520;
            current = this;
            ctrlHandler = new CtrlDelegate(OnCtrl);
            SetConsoleCtrlHandler(ctrlHandler, true);
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
            SWF.Form f = new SWF.Form();
            try
            {
                f.Text = WinTitle;
                f.ClientSize = new Size(1180, 760);
                f.MinimumSize = new Size(960, 640);
                f.StartPosition = SWF.FormStartPosition.CenterScreen;
                f.BackColor = Color.FromArgb(10, 12, 9);
                try { f.Icon = MakeIcon(); } catch (Exception) { }
                WebView2 w = new WebView2();
                st.View = w;
                w.Dock = SWF.DockStyle.Fill;
                w.DefaultBackgroundColor = Color.FromArgb(10, 12, 9);
                CoreWebView2CreationProperties cp = new CoreWebView2CreationProperties();
                cp.UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GAMMA Coop\WebView2");
                w.CreationProperties = cp;
                f.Controls.Add(w);

                w.CoreWebView2InitializationCompleted += delegate (object s0, CoreWebView2InitializationCompletedEventArgs e0)
                {
                    if (!e0.IsSuccess) { st.Fail = "WebView2 не запустился: " + (e0.InitializationException != null ? e0.InitializationException.Message : "?"); f.Close(); return; }
                    CoreWebView2 core = w.CoreWebView2;
                    core.SetVirtualHostNameToFolderMapping("gammacoop.example", uiDir, CoreWebView2HostResourceAccessKind.Allow);
                    CoreWebView2Settings se = core.Settings;
                    se.AreDevToolsEnabled = st.Dev;
                    se.AreDefaultContextMenusEnabled = st.Dev;
                    se.AreBrowserAcceleratorKeysEnabled = st.Dev;
                    se.IsStatusBarEnabled = false;
                    // the pictures of the screenshots page: https://shots.gammacoop.example/<file name> is answered from the current screenshots folder
                    // (a folder mapping set after the page is up did not take effect, so the requests are answered here)
                    core.AddWebResourceRequestedFilter("https://shots.gammacoop.example/*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate (object s5, CoreWebView2WebResourceRequestedEventArgs e5) { ShotRequest(core, st, e5); };
                    // the thumbnails of the characters page: https://saves.gammacoop.example/<40 hex>.png from the thumbnail cache
                    core.AddWebResourceRequestedFilter("https://saves.gammacoop.example/*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate (object s6, CoreWebView2WebResourceRequestedEventArgs e6) { SaveThumbRequest(core, e6); };
                    core.NewWindowRequested += delegate (object s1, CoreWebView2NewWindowRequestedEventArgs e1) { e1.Handled = true; };
                    // the interface scale: the zoom of the page; Ctrl + wheel is folded back into the same value (clamped, snapped, saved)
                    ApplyZoom(st);
                    core.NavigationCompleted += delegate { ApplyZoom(st); };
                    w.ZoomFactorChanged += delegate
                    {
                        try
                        {
                            int v = NormUiScale((int)Math.Round(w.ZoomFactor * 100));
                            if (v != uiScaleCur) SetUiScale(st, v, 1.0);
                            else ApplyZoom(st);
                        }
                        catch (Exception) { }
                    };
                    core.NavigationStarting += delegate (object s2, CoreWebView2NavigationStartingEventArgs e2) { if (!e2.Uri.StartsWith("https://gammacoop.example/")) e2.Cancel = true; };
                    core.WebMessageReceived += delegate (object s3, CoreWebView2WebMessageReceivedEventArgs e3)
                    {
                        try
                        {
                            Dictionary<string, object> d = Js.DeserializeObject(e3.WebMessageAsJson) as Dictionary<string, object>;
                            if (d != null) st.Actions.Add(d);
                        }
                        catch (Exception) { }
                    };
                    core.Navigate("https://gammacoop.example/index.html");
                    // startup flow of the console UI (only now: if the page cannot start, the console UI does it itself)
                    StartAll();
                    HubInit();
                    if (MoveStartup()) { }   // a move handed over to this process / an unfinished one
                    else if (CheckPendingUpdate()) { if (loadFile != null) Log("Сборка из лаунчера отложена: сначала незаконченное обновление"); }
                    else if (loadFile != null) { Log("Сборка из лаунчера: " + loadFile); StartLoad(loadFile, loadRoot); }
                    Log("Сон ПК запрещён, окно запущено");
                };
                f.Load += delegate { try { w.EnsureCoreWebView2Async(null); } catch (Exception e) { st.Fail = "WebView2: " + e.Message; f.Close(); } };

                f.FormClosing += delegate (object s4, SWF.FormClosingEventArgs e4)
                {
                    if (st.Closing || st.Fail != null || quit) return;
                    if (movingNow && SWF.MessageBox.Show(f, "Переезд игры ещё идёт. Если закрыть окно сейчас, он остановится; при следующем запуске установщик предложит его закончить. Закрыть?", "G.A.M.M.A. Coop", SWF.MessageBoxButtons.YesNo, SWF.MessageBoxIcon.Question) != SWF.DialogResult.Yes) { e4.Cancel = true; return; }
                    Engine g = eng;
                    if (g != null && (g.Phase == Phase.Running || g.Phase == Phase.Paused || g.Phase == Phase.RateLimit))
                    {
                        string q = g.Update ? "Обновление G.A.M.M.A. ещё идёт. Если закрыть сейчас, при следующем запуске установщик предложит вернуть моды как были." : "Установка ещё идёт. Закрыть окно? Потом можно продолжить с места.";
                        if (SWF.MessageBox.Show(f, q, "G.A.M.M.A. Coop", SWF.MessageBoxButtons.YesNo, SWF.MessageBoxIcon.Question) != SWF.DialogResult.Yes) { e4.Cancel = true; return; }
                    }
                    st.Closing = true;
                };

                SWF.Timer tm = new SWF.Timer();
                tm.Interval = 40;
                tm.Tick += delegate
                {
                    // the .bat starts PowerShell hidden and Windows applies that "hidden" to the first window of the process: show it again
                    if (!st.Shown && f.IsHandleCreated && f.Visible)
                    {
                        st.Shown = true;
                        if (!IsWindowVisible(f.Handle)) { ShowWindow(f.Handle, 1); Log("Окно было скрыто при запуске — показано"); }
                        SetForegroundWindow(f.Handle);
                    }
                    if (st.Busy) return;   // a native dialog runs its own message loop inside an action
                    st.Busy = true;
                    try { WindowTick(st, f, smokeDir); }
                    catch (Exception e)
                    {
                        Log("ОШИБКА в окне: " + e);
                        st.Fatal = e; st.Closing = true; tm.Stop(); f.Close();
                    }
                    finally { st.Busy = false; }
                };
                tm.Start();
                st.LastPump = clock.Elapsed.TotalSeconds;
                SWF.Application.Run(f);
                tm.Stop();
            }
            finally
            {
                try { if (eng != null) eng.Shutdown(); } catch (Exception) { }
                Mover.Abort();
                SetThreadExecutionState(ES_CONTINUOUS);
                try { f.Dispose(); } catch (Exception) { }
                if (st.Fail == null) Log("Выход, сон ПК снова разрешён");
            }
            if (st.Fatal != null) throw new Exception(st.Fatal.Message, st.Fatal);
            return st.Fail;
        }

        // every 40 ms: queued actions -> the same pumps as the console loop -> a snapshot if it changed
        void WindowTick(WinState st, SWF.Form f, string smokeDir)
        {
            double now = clock.Elapsed.TotalSeconds;
            bool acted = false;
            if (st.Smoke != null && st.Ready) SmokeStep(st, f, now, smokeDir);
            UiScaleTick(st, now);
            while (st.Actions.Count > 0)
            {
                Dictionary<string, object> a = st.Actions[0];
                st.Actions.RemoveAt(0);
                DoAction(st, f, a);
                acted = true;
                if (quit) break;
            }
            if (quit) { st.Closing = true; f.Close(); return; }
            PumpHub();
            double nowT = clock.Elapsed.TotalSeconds;
            if (eng != null && simulate) eng.Pump((nowT - st.LastPump) * 30);
            st.LastPump = nowT;
            if (screen == 2 && eng != null) TickInstall();
            if (quit) { st.Closing = true; f.Close(); return; }
            if (!st.Ready || st.View == null || st.View.CoreWebView2 == null) return;
            if (pg != null && pg.Kind == "shots" && pg.Data != null) st.ShotsDir = pg.Data["dir"] as string;   // the folder the screenshots host name serves (see ShotRequest)
            else if (movingNow) st.ShotsDir = null;                                                           // nothing of ours may keep a file of the moving folder open
            string json = SnapshotJson();
            if (json != st.LastJson && (acted || nowT - st.LastPost >= 0.1))
            {
                st.View.CoreWebView2.PostWebMessageAsJson(json);
                st.LastJson = json; st.LastPost = nowT;
            }
        }

        void ShotRequest(CoreWebView2 core, WinState st, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                if (!e.Request.Uri.StartsWith("https://shots.gammacoop.example/", StringComparison.Ordinal)) return;   // the saves thumbnails have their own handler
                string name = Uri.UnescapeDataString(new Uri(e.Request.Uri).AbsolutePath.TrimStart('/'));
                string ext = Path.GetExtension(name).ToLowerInvariant();
                string mime = ext == ".png" ? "image/png" : (ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : (ext == ".bmp" ? "image/bmp" : null));
                string file = name.Length > 0 && name.IndexOfAny(new char[] { '\\', '/', ':' }) < 0 && st.ShotsDir != null ? Path.Combine(st.ShotsDir, name) : null;
                if (mime == null || file == null || !File.Exists(file)) { e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
                e.Response = core.Environment.CreateWebResourceResponse(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), 200, "OK", "Content-Type: " + mime);
            }
            catch (Exception ex)
            {
                Log("Скриншоты: картинка не открылась: " + ex.Message);
                try { e.Response = core.Environment.CreateWebResourceResponse(null, 500, "Error", ""); } catch (Exception) { }
            }
        }

        void SaveThumbRequest(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                if (!e.Request.Uri.StartsWith(SavesBase, StringComparison.Ordinal)) return;   // the screenshots handler answers its own host
                string file = Chars.ThumbPath(ThumbDir(), Uri.UnescapeDataString(new Uri(e.Request.Uri).AbsolutePath.TrimStart('/')));
                if (file == null) { e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
                e.Response = core.Environment.CreateWebResourceResponse(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), 200, "OK", "Content-Type: image/png");
            }
            catch (Exception ex)
            {
                Log("Сейвы: картинка не открылась: " + ex.Message);
                try { e.Response = core.Environment.CreateWebResourceResponse(null, 500, "Error", ""); } catch (Exception) { }
            }
        }

        // the page zoom = uiScaleCur (nothing happens while the page is not up yet; it is called again when it is)
        void ApplyZoom(WinState st)
        {
            try
            {
                if (st.View == null || st.View.CoreWebView2 == null) return;
                double z = uiScaleCur / 100.0;
                if (Math.Abs(st.View.ZoomFactor - z) > 0.001) st.View.ZoomFactor = z;
            }
            catch (Exception e) { Log("Масштаб: " + e.Message); }
        }

        // a new scale from the slider (delay 0: written at once) or Ctrl + wheel (delay 1 s: the wheel makes many steps)
        void SetUiScale(WinState st, int v, double delay)
        {
            uiScaleCur = NormUiScale(v);
            uiScaleDirty = true;
            uiScaleSaveAt = clock.Elapsed.TotalSeconds + delay;
            uiScaleNextCheck = 0;
            ApplyZoom(st);
            UiScaleMirror();
        }

        // first: read the saved value as soon as the game folder is known; then: write a changed value (no folder -> only for this session)
        void UiScaleTick(WinState st, double now)
        {
            if (uiScaleLoaded && !uiScaleDirty) return;
            if (now < uiScaleNextCheck) return;
            uiScaleNextCheck = now + 0.5;
            string r = KnownRoot();
            if (r == null)
            {
                if (uiScaleDirty && !uiScalePending)
                {
                    uiScalePending = true;
                    Log("Масштаб " + uiScaleCur + " %: папки игры пока нет, только на этот запуск");
                    SetMsg("Сохранится, когда будет папка игры", CMuted, 6);
                    UiScaleMirror();
                }
                return;
            }
            if (!uiScaleLoaded)
            {
                uiScaleLoaded = true;
                if (!uiScaleDirty)
                {
                    uiScaleCur = ReadUiScale(r);
                    Log("Масштаб интерфейса: " + uiScaleCur + " %");
                    ApplyZoom(st); UiScaleMirror();
                    return;
                }
            }
            if (uiScaleDirty && now >= uiScaleSaveAt)
            {
                string err = WriteUiScale(r, uiScaleCur);
                uiScaleDirty = false; uiScalePending = false;
                if (err != null) { Log("Масштаб: " + err); SetMsg(err, CBad, 9); }
                else Log("Масштаб интерфейса сохранён: " + uiScaleCur + " %");
                UiScaleMirror();
            }
        }

        static string AStr(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? o.ToString() : ""; }
        static bool ABool(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o is bool && (bool)o; }
        static int AInt(Dictionary<string, object> d, string k) { object o; int v; return d.TryGetValue(k, out o) && o != null && int.TryParse(o.ToString(), out v) ? v : -1; }

        static ConsoleKeyInfo WinKey(string k, bool shift)
        {
            ConsoleKey ck; char ch = '\0';
            switch (k)
            {
                case "Enter": ck = ConsoleKey.Enter; ch = '\r'; break;
                case "Esc": ck = ConsoleKey.Escape; ch = (char)27; break;
                case "Up": ck = ConsoleKey.UpArrow; break;
                case "Down": ck = ConsoleKey.DownArrow; break;
                case "Left": ck = ConsoleKey.LeftArrow; break;
                case "Right": ck = ConsoleKey.RightArrow; break;
                case "PageUp": ck = ConsoleKey.PageUp; break;
                case "PageDown": ck = ConsoleKey.PageDown; break;
                case "Home": ck = ConsoleKey.Home; break;
                case "End": ck = ConsoleKey.End; break;
                case "Del": ck = ConsoleKey.Delete; break;
                case "Tab": ck = ConsoleKey.Tab; ch = '\t'; break;
                case "F5": ck = ConsoleKey.F5; break;
                default:
                    if (k.Length == 1 && k[0] >= 'A' && k[0] <= 'Z') { ck = (ConsoleKey)k[0]; ch = shift ? k[0] : char.ToLowerInvariant(k[0]); }
                    else if (k.Length == 1 && k[0] >= '0' && k[0] <= '9') { ck = (ConsoleKey)k[0]; ch = k[0]; }
                    else return new ConsoleKeyInfo('\0', ConsoleKey.NoName, false, false, false);
                    break;
            }
            return new ConsoleKeyInfo(ch, ck, shift, false, false);
        }

        bool EditOpen() { return (screen == 3 && hEdit) || (screen == 0 && editing); }

        // the keys / graphics screen has unsaved changes: the sidebar must not drop them
        bool UnsavedPage(out bool askable)
        {
            askable = false;
            if (screen != 3 || pg == null) return false;
            if (pg.OnKey == KeysKey && Keys.ChangedCount(kM) > 0) { askable = kMode == 0 && kCap == 0; return true; }
            if (pg.OnKey == GfxKey && Graphics.ChangedCount(xM) > 0) { askable = xMode == 0; return true; }
            return false;
        }

        // sidebar: leave the current screen for the hub home (null = not now). Returns false if the click must be ignored.
        bool NavHome()
        {
            if (job != null || screen == 2) return false;
            bool ask;
            if (UnsavedPage(out ask)) { if (ask) HandleKey(WinKey("Esc", false)); return false; }   // their own "save?" prompt
            HubHome();
            return true;
        }

        void DoAction(WinState st, SWF.Form f, Dictionary<string, object> d)
        {
            string a = AStr(d, "a");
            if (a == "ready") { st.Ready = true; st.LastJson = null; ApplyZoom(st); return; }
            if (a == "uiScale") { int v = AInt(d, "v"); if (v >= 0) SetUiScale(st, v, 0); return; }
            if (a == "key")
            {
                string k = AStr(d, "k");
                bool shift = ABool(d, "shift");
                if (k == "F5") { if (screen == 3 && !EditOpen()) LaunchGame(); return; }
                if (ABool(d, "nav"))
                {
                    if (k == "Esc") { NavHome(); return; }
                    if (!NavHome()) return;
                }
                ConsoleKeyInfo ki = WinKey(k, shift);
                if (ki.Key == ConsoleKey.NoName) return;
                HandleKey(ki);
            }
            else if (a == "menu") { int i = AInt(d, "i"); if (i >= 0 && i < HubItems.Length && NavHome()) HubEnter(i); }
            else if (a == "select") DoSelect(AInt(d, "i"));
            else if (a == "edit")
            {
                if (!EditOpen()) return;
                ed.Replace(AStr(d, "text")); lastCharT = -1;
                HandleKey(WinKey("Enter", false));
            }
            else if (a == "editCancel") { if (EditOpen()) HandleKey(WinKey("Esc", false)); }
            else if (a == "paste") { if (EditOpen()) HandleKey(new ConsoleKeyInfo('\u0016', ConsoleKey.V, false, false, true)); }
            else if (a == "browse") { if (EditOpen()) DoBrowse(st, f); }
        }

        void DoSelect(int i)
        {
            if (i < 0 || screen != 3 || job != null || hEdit) return;
            if (pg == null) { if (i < HubItems.Length) hubSel = i; return; }
            if (pg.OnKey == KeysKey) { if (kCap == 0 && kMode == 0 && i < kView.Count && !kView[i].Header) kSel = i; }
            else if (pg.OnKey == GfxKey) { if (xMode == 0 && xM != null && i < xM.Rows.Count) xSel = i; }
            else if (pg.Items != null && i < pg.Items.Count) pg.Sel = i;
        }

        void DoBrowse(WinState st, SWF.Form f)
        {
            string kind = hEdit ? hEditBrowse : (editing ? "folder" : "");
            string path = null;
            if (kind == "folder")
            {
                using (SWF.FolderBrowserDialog dlg = new SWF.FolderBrowserDialog())
                {
                    dlg.Description = "Выбери папку";
                    try { if (Directory.Exists(ed.Text)) dlg.SelectedPath = ed.Text; } catch (Exception) { }
                    if (dlg.ShowDialog(f) == SWF.DialogResult.OK) path = dlg.SelectedPath.TrimEnd('\\');
                }
            }
            else if (kind == "zip" || kind == "txt" || kind == "archive")
            {
                using (SWF.OpenFileDialog dlg = new SWF.OpenFileDialog())
                {
                    dlg.Filter = kind == "zip" ? "Сборка G.A.M.M.A. Coop|GAMMA_Coop_*.zip;*.zip|Все файлы|*.*" : (kind == "archive" ? "Архив мода|*.zip;*.7z;*.rar|Все файлы|*.*" : "Отчёт друга|GAMMA_Coop_report_*.txt;*.txt|Все файлы|*.*");
                    dlg.CheckFileExists = true;
                    if (dlg.ShowDialog(f) == SWF.DialogResult.OK) path = dlg.FileName;
                }
            }
            if (path != null && st.View != null && st.View.CoreWebView2 != null)
                st.View.CoreWebView2.PostWebMessageAsJson(Js.Serialize(Dict("t", "browse", "path", path)));
        }

        // ------------------------------------------------------------ smoke test (GC_SMOKE="wait:1500;menu:1;shot:a;key:Enter;expect:diff;quit", GC_SMOKE_DIR for screenshots)
        void SmokeStep(WinState st, SWF.Form f, double now, string dir)
        {
            if (st.SmokeStart == 0) st.SmokeStart = now;
            if (now - st.SmokeStart > 180) { Log("SMOKE: таймаут"); st.Closing = true; f.Close(); return; }
            if (st.ShotBusy || now < st.SmokeWait || st.Actions.Count > 0) return;
            if (st.Smoke.Count == 0) { Log("SMOKE: конец сценария"); st.Closing = true; f.Close(); return; }
            string step = st.Smoke[0];
            st.Smoke.RemoveAt(0);
            int c = step.IndexOf(':');
            string op = c < 0 ? step : step.Substring(0, c), arg = c < 0 ? "" : step.Substring(c + 1);
            if (op == "wait") { st.SmokeWait = now + int.Parse(arg) / 1000.0; return; }
            if (op == "key" || op == "navkey") { Dictionary<string, object> d = Dict("a", "key", "k", arg, "shift", false); if (op == "navkey") d["nav"] = true; st.Actions.Add(d); }
            else if (op == "menu" || op == "select") st.Actions.Add(Dict("a", op, "i", int.Parse(arg)));
            else if (op == "size") { string[] wh = arg.Split(','); f.ClientSize = new Size(int.Parse(wh[0]), int.Parse(wh[1])); }   // test hook: the window size (not below the minimum)
            else if (op == "uiscale") st.Actions.Add(Dict("a", "uiScale", "v", int.Parse(arg)));   // the scale slider
            else if (op == "scroll") { st.View.CoreWebView2.ExecuteScriptAsync("var c=document.getElementById('content');if(c)c.scrollTop=" + int.Parse(arg)); }   // scroll the page area (px)
            else if (op == "edit") st.Actions.Add(Dict("a", "edit", "text", arg));
            else if (op == "editCancel" || op == "paste") st.Actions.Add(Dict("a", op));
            else if (op == "checksok")   // the checks of a real machine (no admin rights here): all green, like the headless simulation
            {
                lock (lk) { foreach (Check ck in checks) { if (ck.Id == "moddb") continue; ck.Status = "ok"; ck.Text = ck.Label; } }
                freeGb = 812; diskType = "SSD"; ghSpeed = 21.4; mirSpeed = 18.9;
            }
            else if (op == "until")   // wait for a state (a text of BriefState), up to a minute and a half
            {
                if (BriefState().Contains(arg) || now - st.SmokeStart > 100) { Log("SMOKE until " + arg + ": " + (BriefState().Contains(arg) ? "OK" : "таймаут") + "  [" + BriefState() + "]"); return; }
                st.Smoke.Insert(0, step);
                st.SmokeWait = now + 0.3;
                return;
            }
            else if (op == "dump") { Log("SMOKE state: " + BriefState()); st.SmokeWait = now + 0.1; return; }
            else if (op == "expect") { string b = BriefState(); Log("SMOKE expect " + arg + ": " + (b.Contains(arg) ? "OK" : "FAIL") + "  [" + b + "]"); return; }
            else if (op == "shot")
            {
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, arg + ".png");
                st.ShotBusy = true;
                FileStream fs = new FileStream(file, FileMode.Create);
                st.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs).ContinueWith(delegate (System.Threading.Tasks.Task t)
                {
                    try { fs.Dispose(); } catch (Exception) { }
                    Log("SMOKE shot " + file + (t.IsFaulted ? " ОШИБКА " + t.Exception.Message : " ok"));
                    st.ShotBusy = false;
                });
                return;
            }
            else if (op == "quit") { Log("SMOKE: quit"); st.Closing = true; f.Close(); return; }
            Log("SMOKE " + step + " ...");
            st.SmokeWait = now + 0.35;
        }

        // the trefoil (like the logo of the page) as the window icon
        static Icon MakeIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(134, 224, 108)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float cx = 16, cy = 16, R = 15;
                    foreach (float ang in new float[] { -90, 30, 150 })
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddArc(cx - R, cy - R, 2 * R, 2 * R, ang - 30, 60);
                            float r2 = R * 0.3f;
                            gp.AddArc(cx - r2, cy - r2, 2 * r2, 2 * r2, ang + 30, -60);
                            gp.CloseFigure();
                            g.FillPath(br, gp);
                        }
                    }
                    g.FillEllipse(br, cx - R * 0.2f, cy - R * 0.2f, R * 0.4f, R * 0.4f);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
