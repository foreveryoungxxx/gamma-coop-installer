using System;
using System.Collections.Generic;
using System.Diagnostics;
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
                if (!TakeOver()) return true;   // the first one showed its window / the user said no / it could not be closed; true = it was gone and we took over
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
                if (win != null) { why = win; uiPhase = 3; try { singleInstance.ReleaseMutex(); singleInstance.Dispose(); } catch (Exception) { } lockDone = false; return false; }
                return true;
            }
            finally
            {
                if (uiPhase != 3) StopGuard();
                try { if (singleInstance != null) singleInstance.ReleaseMutex(); } catch (Exception) { }
            }
        }

        // snapshot sending state shared by the handlers below
        class WinState
        {
            public WebView2 View;
            public bool Ready, Busy, Closing, Dev, Shown;
            public bool Started;       // the startup flow (StartAll / HubInit / ...) ran once: a re-created WebView2 must not run it again
            public string LastJson;
            public double LastPost, LastPump;
            public readonly List<Dictionary<string, object>> Actions = new List<Dictionary<string, object>>();
            public List<string> Smoke;
            public double SmokeWait, SmokeStart;
            public bool ShotBusy;
            public string ShotsDir;   // folder the screenshots host name (shots.gammacoop.example) serves now
            public string Fail;
            public Exception Fatal;
            // the guard of the page (a lost renderer / browser must not leave a blank window)
            public PingCall Ping;
            public double LastPing, LastReload = -1000, LastRestore, LastOk, GuardTickAt;
            public double LastFailReload = -100;   // the last reload caused by a dead renderer
            public int Streak;         // reloads in a row that did not bring the page back
            public bool WasMin;
            public bool HangClose;   // test hook
            public string UiDir;
        }

        // one question to the page: "does the app root have content?"
        class PingCall
        {
            public volatile int Answer = -1;   // -1 = no answer yet; else see PingDecision
            public double Sent;
        }

        const string IndexUrl = "https://gammacoop.example/index.html";

        // null = the window ran and was closed; a text = it could not start (fallback)
        string WindowMain(string wvDir, string uiDir)
        {
            try { SWF.Application.EnableVisualStyles(); SWF.Application.SetCompatibleTextRenderingDefault(false); } catch (Exception) { }
            WinState st = new WinState();
            st.UiDir = uiDir;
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
                MakeView(st, f, uiDir);
                st.LastRestore = clock.Elapsed.TotalSeconds;   // the start counts as a restore: the guard of the page waits 20 s
                uiPhase = 1;
                // a second instance asked for the window (see InstanceGuard): to the front, also from the tray / minimized
                showHook = delegate ()
                {
                    try
                    {
                        if (f.IsDisposed || !f.IsHandleCreated) return;
                        f.BeginInvoke(new Action(delegate ()
                        {
                            try
                            {
                                if (f.IsDisposed) return;
                                if (!f.Visible) f.Visible = true;
                                ShowWindow(f.Handle, IsIconic(f.Handle) ? 9 : 5);
                                f.Activate();
                                SetForegroundWindow(f.Handle);
                            }
                            catch (Exception) { }
                        }));
                    }
                    catch (Exception) { }
                };
                f.Load += delegate { try { st.View.EnsureCoreWebView2Async(null); } catch (Exception e) { st.Fail = "WebView2: " + e.Message; f.Close(); } };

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
                // the window is gone: the process must be gone soon too. If something hangs (a step of the cleanup, a thread that is not a background one),
                // the watchdog ends it, so that the next start is not locked out by a process without a window.
                f.FormClosed += delegate
                {
                    uiPhase = st.Fail == null ? 2 : 3;
                    if (st.Fail == null && st.Fatal == null) StartExitWatchdog(12000, 0, "Окно закрыто, но процесс не завершился за 12 с — завершаю");   // longer than the cleanup below (3 s + 2 s + the window)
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
                // every step is guarded: one that hangs must not stop the others; what it is doing now goes to the line of the exit watchdog
                if (st.Fail == null) Log("Окно закрыто");
                showHook = null;
                exitStep = "остановка установки";
                Guarded("остановка установки", 3000, delegate () { Engine g = eng; if (g != null) g.Shutdown(); });
                exitStep = "остановка переезда";
                Guarded("остановка переезда", 2000, delegate () { Mover.Abort(); });
                try { SetThreadExecutionState(ES_CONTINUOUS); } catch (Exception) { }
                exitStep = "закрытие окна";
                if (st.HangClose) Thread.Sleep(Timeout.Infinite);   // test hook: the cleanup hangs
                try { f.Dispose(); } catch (Exception) { }
                exitStep = "";
                if (st.Fail == null) Log("Выход, сон ПК снова разрешён");
            }
            if (st.Fatal != null) throw new Exception(st.Fatal.Message, st.Fatal);
            return st.Fail;
        }

        // a step of the cleanup on its own thread: gives up waiting after ms
        void Guarded(string what, int ms, Action a)
        {
            Thread t = new Thread(delegate () { try { a(); } catch (Exception) { } });
            t.IsBackground = true;
            t.Start();
            if (!t.Join(ms)) Log("Закрытие: «" + what + "» не ответило за " + ms + " мс — иду дальше");
        }

        // a WebView2 control for the form (the first one, and one made again after the browser process died)
        WebView2 MakeView(WinState st, SWF.Form f, string uiDir)
        {
            WebView2 w = new WebView2();
            st.View = w;
            w.Dock = SWF.DockStyle.Fill;
            w.DefaultBackgroundColor = Color.FromArgb(10, 12, 9);
            CoreWebView2CreationProperties cp = new CoreWebView2CreationProperties();
            cp.UserDataFolder = Environment.GetEnvironmentVariable("GC_WV_DATA");   // test hook: a window of its own (windows with one data folder share one browser process)
            if (string.IsNullOrEmpty(cp.UserDataFolder)) cp.UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GAMMA Coop\WebView2");
            w.CreationProperties = cp;
            f.Controls.Add(w);
            // the interface scale: the zoom of the page; Ctrl + wheel is folded back into the same value (clamped, snapped, saved)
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
            w.CoreWebView2InitializationCompleted += delegate (object s0, CoreWebView2InitializationCompletedEventArgs e0)
            {
                if (w != st.View) return;   // an old control
                if (!e0.IsSuccess)
                {
                    string why = "WebView2 не запустился: " + (e0.InitializationException != null ? e0.InitializationException.Message : "?");
                    if (!st.Started) { st.Fail = why; f.Close(); }
                    else Log("Окно: " + why);   // a re-created one: the guard of the page tries again
                    return;
                }
                WireCore(st, f, w, uiDir);
                if (st.Started) return;
                st.Started = true;
                st.LastRestore = clock.Elapsed.TotalSeconds;   // the core is up only now (WebView2 may take long on a slow PC)
                // startup flow of the console UI (only now: if the page cannot start, the console UI does it itself)
                StartAll();
                HubInit();
                if (MoveStartup()) { }   // a move handed over to this process / an unfinished one
                else if (CheckPendingUpdate()) { if (loadFile != null) Log("Сборка из лаунчера отложена: сначала незаконченное обновление"); }
                else if (loadFile != null) { Log("Сборка из лаунчера: " + loadFile); StartLoad(loadFile, loadRoot); }
                Log("Сон ПК запрещён, окно запущено");
            };
            return w;
        }

        // the handlers of a started WebView2 core, and the page
        void WireCore(WinState st, SWF.Form f, WebView2 w, string uiDir)
        {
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
            ApplyZoom(st);
            core.NavigationCompleted += delegate { ApplyZoom(st); st.LastRestore = clock.Elapsed.TotalSeconds; };   // the page is (re)loaded: the guard of the page waits 20 s from here (a slow PC)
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
            core.ProcessFailed += delegate (object s7, CoreWebView2ProcessFailedEventArgs e7)
            {
                try { ViewFailed(st, f, w, uiDir, e7); }
                catch (Exception ex) { Log("Окно: ProcessFailed: " + ex.Message); }
            };
            core.Navigate(IndexUrl);
        }

        // a process of WebView2 died: a lost renderer -> reload the page; a lost browser -> a new control
        void ViewFailed(WinState st, SWF.Form f, WebView2 w, string uiDir, CoreWebView2ProcessFailedEventArgs e)
        {
            string what = e.ProcessFailedKind + ", причина " + e.Reason + ", код " + e.ExitCode;
            Log("WebView2: упал процесс (" + what + ")");
            if (w != st.View || st.Closing || f.IsDisposed || !f.IsHandleCreated) return;
            CoreWebView2ProcessFailedKind k = e.ProcessFailedKind;
            if (k == CoreWebView2ProcessFailedKind.RenderProcessExited || k == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive || k == CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
            {
                double nowF = clock.Elapsed.TotalSeconds;
                if (nowF - st.LastFailReload < 5) return;   // it keeps crashing: the guard of the page goes on from here, slowly
                st.LastFailReload = nowF;
                f.BeginInvoke(new Action(delegate () { if (!f.IsDisposed && w == st.View) ReloadView(st, what); }));
            }
            else if (k == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                f.BeginInvoke(new Action(delegate () { if (!f.IsDisposed && w == st.View) RecreateView(st, f, uiDir, what); }));
            // GpuProcessExited and the rest: the browser restarts them itself; a page that stays blank is found by the ping
        }

        void ReloadView(WinState st, string why)
        {
            Log("Окно: страница пропала (" + why + ") — перезагружаю");
            st.Ready = false; st.LastJson = null; st.Ping = null;
            st.LastReload = clock.Elapsed.TotalSeconds;
            st.Streak++;
            try { st.View.CoreWebView2.Reload(); }
            catch (Exception e)
            {
                Log("Окно: Reload не вышел: " + e.Message);
                try { st.View.CoreWebView2.Navigate(IndexUrl); } catch (Exception) { }
            }
        }

        void RecreateView(WinState st, SWF.Form f, string uiDir, string why)
        {
            Log("Окно: WebView2 перезапущен (" + why + ")");
            WebView2 old = st.View;
            st.Ready = false; st.LastJson = null; st.Ping = null;
            st.LastReload = clock.Elapsed.TotalSeconds;
            st.Streak = 0;
            WebView2 nw = MakeView(st, f, uiDir);   // st.View is the new one from here: events of the old control (also while it is disposed) are ignored
            try { f.Controls.Remove(old); } catch (Exception) { }
            try { old.Dispose(); } catch (Exception e) { Log("Окно: старый WebView2 не закрылся: " + e.Message); }
            try { nw.EnsureCoreWebView2Async(null); }
            catch (Exception e) { Log("Окно: новый WebView2 не запустился: " + e.Message); }
        }

        // every 40 ms: queued actions -> the same pumps as the console loop -> a snapshot if it changed
        void WindowTick(WinState st, SWF.Form f, string smokeDir)
        {
            double now = clock.Elapsed.TotalSeconds;
            bool acted = false;
            if (st.Smoke != null && st.Ready) SmokeStep(st, f, now, smokeDir);
            UiScaleTick(st, now);
            GuardTick(st, f, now);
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
            else if (op == "killrender") { Log("SMOKE killrender: убито " + KillViewChildren(st, "--type=renderer")); }   // test hook: the renderer of the page dies
            else if (op == "killbrowser") { Log("SMOKE killbrowser: " + KillBrowser(st)); }                            // test hook: the browser process of WebView2 dies
            else if (op == "fgthread") { Thread ft = new Thread(delegate () { Thread.Sleep(Timeout.Infinite); }); ft.Start(); Log("SMOKE fgthread: запущен поток, который не кончается"); }   // test hook: a foreground thread that keeps the process alive
            else if (op == "deaf") { InstanceGuard g = guard; if (g != null) g.State = delegate () { return -1; }; ShowWindow(f.Handle, 0); Log("SMOKE deaf: окно скрыто, второй запуск не услышан"); }   // test hook: a live process without a window that ignores a second instance
            else if (op == "hangclose") { st.HangClose = true; Log("SMOKE hangclose: закрытие зависнет"); }   // test hook: the cleanup after the window hangs (the exit watchdog must end the process)
            else if (op == "pingnow") { st.View.CoreWebView2.ExecuteScriptAsync(PingScript).ContinueWith(delegate (System.Threading.Tasks.Task<string> t) { Log("SMOKE ping: " + (t.IsFaulted ? "ошибка" : t.Result)); }); }
            else if (op == "clearapp") { st.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('app').innerHTML=''"); }   // test hook: a blank page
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

        // ------------------------------------------------------------ the guard of the page (a blank window heals itself)
        const int PingNone = 0, PingReload = 1, PingRecreate = 2;
        const string PingScript = "(function(){var a=document.getElementById('app');return !!(a&&a.children.length>0)})()";

        // answer: 0 = the app root has content, 1 = it is empty, 2 = the script failed, 3 = no answer in 10 s. A page nobody looks at is left alone;
        // 20 s of quiet after a reload / a restore from minimized; one reload per 60 s; after 3 reloads that did not help (streak) -> a new control
        internal static int PingDecision(bool visible, bool minimized, bool busy, double now, double lastReload, double lastRestore, int streak, int answer)
        {
            if (answer == 0) return PingNone;
            if (!visible || minimized || busy) return PingNone;
            if (now - Math.Max(lastReload, lastRestore) < 20) return PingNone;
            if (streak >= 3) return PingRecreate;
            if (now - lastReload < 60) return PingNone;
            return PingReload;
        }

        // time for the next question: every 15 s while the window is seen, not in a dialog, not right after a reload / restore
        internal static bool PingDue(bool visible, bool minimized, bool busy, double now, double lastPing, double lastReload, double lastRestore)
        {
            return visible && !minimized && !busy && now - lastPing >= 15 && now - Math.Max(lastReload, lastRestore) >= 20;
        }

        void GuardTick(WinState st, SWF.Form f, double now)
        {
            // the ticks stopped for seconds (a dialog, the PC slept): the old question is worthless, give the page time
            if (st.GuardTickAt > 0 && now - st.GuardTickAt > 3) { st.Ping = null; st.LastRestore = now; st.LastPing = now; }
            st.GuardTickAt = now;
            bool min = f.WindowState == SWF.FormWindowState.Minimized;
            if (st.WasMin && !min) st.LastRestore = now;
            st.WasMin = min;
            if (!st.Started || st.View == null) return;
            bool visible = f.Visible && f.IsHandleCreated && IsWindowVisible(f.Handle);
            PingCall pc = st.Ping;
            if (pc != null)
            {
                int ans = pc.Answer;
                if (ans < 0 && now - pc.Sent >= 10) ans = 3;
                if (ans < 0) return;
                st.Ping = null;
                if (ans == 0) { st.LastOk = now; st.Streak = 0; return; }
                int act = PingDecision(visible, min, false, now, st.LastReload, st.LastRestore, st.Streak, ans);
                string why = ans == 1 ? "пустая" : (ans == 2 ? "ошибка скрипта" : "нет ответа 10 с");
                if (act == PingReload) ReloadView(st, why);
                else if (act == PingRecreate) RecreateView(st, f, st.UiDir, "страница не вернулась после " + st.Streak + " перезагрузок (" + why + ")");
                return;
            }
            if (!PingDue(visible, min, false, now, st.LastPing, st.LastReload, st.LastRestore)) return;
            pc = new PingCall();
            pc.Sent = now;
            st.Ping = pc; st.LastPing = now;
            try
            {
                CoreWebView2 core = st.View.CoreWebView2;
                if (core == null) pc.Answer = 2;
                else core.ExecuteScriptAsync(PingScript).ContinueWith(delegate (System.Threading.Tasks.Task<string> t)
                {
                    pc.Answer = t.IsFaulted || t.IsCanceled ? 2 : (t.Result == "true" ? 0 : 1);
                });
            }
            catch (Exception) { pc.Answer = 2; }
        }

        // test hooks: children of the WebView2 browser process whose command line has the text (the renderer: --type=renderer)
        int KillViewChildren(WinState st, string text)
        {
            int n = 0;
            try
            {
                int bp = (int)st.View.CoreWebView2.BrowserProcessId;
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE ParentProcessId=" + bp))
                    foreach (System.Management.ManagementObject o in s.Get())
                    {
                        string cl = o["CommandLine"] as string;
                        if (cl == null || cl.IndexOf(text, StringComparison.Ordinal) < 0) continue;
                        try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); n++; } catch (Exception) { }
                    }
            }
            catch (Exception e) { Log("SMOKE: " + e.Message); }
            return n;
        }

        string KillBrowser(WinState st)
        {
            try { int bp = (int)st.View.CoreWebView2.BrowserProcessId; Process.GetProcessById(bp).Kill(); return "убит " + bp; }
            catch (Exception e) { return e.Message; }
        }

        // ------------------------------------------------------------ selftest: "a6Window":"OK" or "FAIL: why"
        string RunWindowGuardSim()
        {
            string r = InstanceGuard.Sim();
            if (r == "OK") r = PingSim();
            return "\"a6Window\":\"" + Esc(r) + "\"";
        }

        static string PingSim()
        {
            // visible, minimized, busy, now, lastReload, lastRestore, streak, answer -> expected
            object[][] t = new object[][]
            {
                new object[] { true, false, false, 100.0, 0.0, 0.0, 0, 0, PingNone },        // healthy
                new object[] { true, false, false, 100.0, 0.0, 0.0, 0, 1, PingReload },      // empty page
                new object[] { true, false, false, 100.0, 0.0, 0.0, 0, 3, PingReload },      // no answer
                new object[] { true, false, false, 100.0, 0.0, 0.0, 0, 2, PingReload },      // script error
                new object[] { false, false, false, 100.0, 0.0, 0.0, 0, 1, PingNone },      // hidden window
                new object[] { true, true, false, 100.0, 0.0, 0.0, 0, 1, PingNone },        // minimized
                new object[] { true, false, true, 100.0, 0.0, 0.0, 0, 1, PingNone },        // a dialog runs
                new object[] { true, false, false, 100.0, 85.0, 0.0, 0, 1, PingNone },      // 15 s after a reload
                new object[] { true, false, false, 100.0, 0.0, 85.0, 0, 1, PingNone },      // 15 s after a restore
                new object[] { true, false, false, 100.0, 70.0, 0.0, 1, 1, PingNone },      // 30 s after a reload: one per 60 s
                new object[] { true, false, false, 130.0, 70.0, 0.0, 1, 1, PingReload },    // 60 s after
                new object[] { true, false, false, 100.0, 0.0, 0.0, 3, 1, PingRecreate },   // 3 reloads did not help
                new object[] { true, false, false, 100.0, 0.0, 0.0, 3, 0, PingNone },       // ... but it is fine now
                new object[] { true, false, false, 100.0, 85.0, 0.0, 3, 1, PingNone },      // a new control: quiet first
            };
            for (int i = 0; i < t.Length; i++)
            {
                object[] c = t[i];
                int got = PingDecision((bool)c[0], (bool)c[1], (bool)c[2], (double)c[3], (double)c[4], (double)c[5], (int)c[6], (int)c[7]);
                if (got != (int)c[8]) return "FAIL: ping, строка " + i + ": " + got + " вместо " + c[8];
            }
            // when to ask: seen, not minimized, no dialog, 15 s since the last question, 20 s of quiet
            if (!PingDue(true, false, false, 100, 80, 0, 0)) return "FAIL: ping due";
            if (PingDue(true, false, false, 100, 90, 0, 0)) return "FAIL: ping due (рано)";
            if (PingDue(true, false, false, 100, 0, 90, 0)) return "FAIL: ping due (после reload)";
            if (PingDue(true, false, false, 100, 0, 0, 90)) return "FAIL: ping due (после restore)";
            if (PingDue(true, true, false, 100, 0, 0, 0) || PingDue(false, false, false, 100, 0, 0, 0) || PingDue(true, false, true, 100, 0, 0, 0)) return "FAIL: ping due (скрыто)";
            return "OK";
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
