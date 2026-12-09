using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace GammaCoop
{
    // «Обновить лаунчер»: the host / solo player updates the app from GitHub (SelfUpdate); a friend updates from the host's build, so nothing is offered to him.
    // One quiet check per window start (background thread) -> hub banner, a chip in the sidebar, the [U] key; the settings page has its own check.
    public partial class App
    {
        volatile SelfUpdate.CheckResult upCheck;   // the last check (null = none yet)
        volatile bool upFriend;                    // the quiet check found that this PC updates from the host's build
        bool upStarted;
        volatile int upExplicit;                   // 0 = nothing, 1 = a check started by [U] is running, 2 = its result is ready
        readonly List<string> simUpdates = new List<string>();   // -Simulate: the games the update would have been applied to

        bool UpAvail() { SelfUpdate.CheckResult c = upCheck; return c != null && c.Newer && !upFriend; }

        // HubInit: once per window start
        void StartUpdateCheck()
        {
            if (upStarted) return;
            upStarted = true;
            if (simulate) { upCheck = new SelfUpdate.CheckResult { Current = "Alpha 3", Latest = "Alpha 4", Newer = true }; return; }
            Thread th = new Thread(delegate ()
            {
                try
                {
                    string r = KnownRoot();
                    if (r != null && SelfUpdate.ShouldUseHost(r)) { upFriend = true; return; }
                    SelfUpdate.CheckResult c = SelfUpdate.Check(appDir);
                    upCheck = c;
                    Log("Обновление установщика: " + c.Current + " → " + (c.Latest.Length > 0 ? c.Latest : "?") + (c.Newer ? " (есть новее)" : "") + (c.Error.Length > 0 ? ", ошибка: " + c.Error : ""));
                }
                catch (Exception e) { Log("Обновление установщика: " + e.Message); }
            });
            th.IsBackground = true;
            th.Start();
        }

        // the settings page: what the row «Установщик» shows (a friend gets the host's build instead)
        Dictionary<string, object> UpSettingsData(string r)
        {
            bool friend = !simulate && (upFriend || SelfUpdate.ShouldUseHost(r));
            SelfUpdate.CheckResult c = upCheck;
            return Dict("mode", friend ? "friend" : "solo", "current", c != null ? c.Current : Coop.CurrentVersion, "latest", c != null ? c.Latest : "", "newer", !friend && c != null && c.Newer, "error", c != null ? c.Error : "");
        }

        static string UpSettingsLine(Dictionary<string, object> up)
        {
            string cur = (string)up["current"];
            if ((string)up["mode"] == "friend") return "Установщик: " + cur + " (обновляется вместе со сборкой хоста — [2] Загрузить сборку)";
            if ((bool)up["newer"]) return "Установщик: " + cur + " → вышла " + (string)up["latest"] + " — [U] обновить";
            return "Установщик: " + cur + " — [U] проверить обновления";
        }

        // [U] on the hub / the settings page: update if a newer version is known, otherwise check now
        void UpdateKey()
        {
            string r = KnownRoot();
            if (!simulate && (upFriend || (r != null && SelfUpdate.ShouldUseHost(r))))
            {
                upFriend = true;
                SetMsg("Установщик обновляется вместе со сборкой хоста: [2] Загрузить сборку", CMuted, 6);
                return;
            }
            if (UpAvail()) { ShowSelfUpdateConfirm(); return; }
            if (simulate) { SetMsg("У тебя последняя версия", COk, 5); return; }
            if (upExplicit == 1) { SetMsg("Проверка ещё идёт…", CMuted, 3); return; }
            upExplicit = 1;
            SetMsg("Проверяю обновления…", CMuted, 10);
            Thread th = new Thread(delegate ()
            {
                try { upCheck = SelfUpdate.Check(appDir); }
                catch (Exception e) { upCheck = new SelfUpdate.CheckResult { Error = e.Message }; }
                upExplicit = 2;
            });
            th.IsBackground = true;
            th.Start();
        }

        // PumpHub: the result of the check [U] started
        void UpdatePump()
        {
            if (upExplicit != 2) return;
            upExplicit = 0;
            SelfUpdate.CheckResult c = upCheck;
            if (c == null) return;
            Log("Проверка обновлений: " + c.Current + " → " + (c.Latest.Length > 0 ? c.Latest : "?") + (c.Newer ? " (есть новее)" : "") + (c.Error.Length > 0 ? ", ошибка: " + c.Error : ""));
            if (c.Error.Length > 0) SetMsg("Не удалось проверить обновления: " + c.Error, CWarn, 8);
            else if (c.Newer && (pg == null || pg.Kind == "settings")) ShowSelfUpdateConfirm();
            else if (c.Newer) SetMsg("Вышла " + c.Latest + " — нажми [U] в меню", COk, 8);
            else SetMsg("У тебя последняя версия", COk, 5);
        }

        void ShowSelfUpdateConfirm()
        {
            SelfUpdate.CheckResult c = upCheck;
            if (c == null) return;
            string latest = c.Latest;
            Page p = NewPage("ОБНОВИТЬ УСТАНОВЩИК");
            p.Kind = "selfUpdate";
            LW(p, "Обновить установщик и лаунчер до " + latest + "? Окно закроется и откроется снова.", CText);
            L(p, "", CText);
            LW(p, "Сейчас у тебя " + c.Current + ". Файлы приложения скачаются с GitHub и заменятся; игра и моды не трогаются.", CMuted);
            p.Data = Dict("current", c.Current, "latest", latest);
            p.Keys = "[Enter] Обновить   [Esc] Не сейчас";
            p.OnEnter = delegate (int i) { RunSelfUpdate(latest); };
            pg = p;
        }

        void RunSelfUpdate(string latest)
        {
            string r = KnownRoot();
            if (r == null && !simulate)
            {
                ErrorPage("Не получилось обновить", "Не нашёл папку с игрой: обновление скачивается в её папку «GAMMA Coop». Сначала установи игру ([1]).");
                return;
            }
            string title = "Обновляю установщик до " + latest + "…";
            RunJob(title, delegate (Job j)
            {
                if (simulate)
                {
                    j.Label = "Скачиваю обновление"; j.Pct = 1;
                    simUpdates.Add(latest);
                    SelfUpdate.ApplyResult sr = new SelfUpdate.ApplyResult();
                    sr.Ok = true; sr.Message = "Обновлено до " + latest + " (симуляция)";
                    return sr;
                }
                return SelfUpdate.Apply(appDir, r, delegate (string label, double f) { j.Label = label; j.Pct = f; }, delegate () { return j.Cancel; });
            }, delegate (Job j)
            {
                if (j.Err != null) { ErrorPage("Не получилось обновить", j.Err); return; }
                SelfUpdate.ApplyResult a = j.Res as SelfUpdate.ApplyResult;
                if (a == null) { ErrorPage("Не получилось обновить", "Нет ответа от обновления"); return; }
                Log("Обновление установщика: " + (a.Ok ? "готово" : "не вышло") + " — " + a.Message);
                if (!a.Ok)
                {
                    if (a.Message == "Отменено") HubHome();
                    else ErrorPage("Не получилось обновить", a.Message);
                    return;
                }
                if (simulate)
                {
                    upCheck = new SelfUpdate.CheckResult { Current = latest, Latest = latest, Newer = false };
                    simUpdates.Add("restart");
                    InfoPage("ОБНОВЛЕНО", COk, a.Message);
                    return;
                }
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + a.RestartBat + "\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WindowStyle = ProcessWindowStyle.Hidden;
                    Process.Start(psi);
                    Log("Перезапуск установщика: " + a.RestartBat);
                    quit = true;
                }
                catch (Exception e) { ErrorPage("Обновлено, но не перезапустилось", a.Message + " Закрой окно и открой установщик сам. (" + e.Message + ")"); }
            });
        }

        Dictionary<string, object> UpdateSnap()
        {
            SelfUpdate.CheckResult c = upCheck;
            return UpAvail() ? Dict("latest", c.Latest, "current", c.Current) : null;
        }

        // selftest: the banner data, [U] -> the confirm page -> the update is recorded; afterwards «последняя версия»
        string RunUpdateSim()
        {
            string ok = "no";
            string old = simMediaRoot;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_update_" + Guid.NewGuid().ToString("N"));
            try
            {
                MakeTree(Path.Combine(tmp, "game"));
                simMediaRoot = Path.Combine(tmp, "game");
                simUpdates.Clear();
                upCheck = new SelfUpdate.CheckResult { Current = "Alpha 3", Latest = "Alpha 4", Newer = true };
                screen = 3; pg = null; msg = null;
                Dictionary<string, object> sn = BuildSnapshot();
                Dictionary<string, object> bn = sn["banner"] as Dictionary<string, object>;
                Dictionary<string, object> up = (sn["app"] as Dictionary<string, object>)["update"] as Dictionary<string, object>;
                bool a = bn != null && (string)bn["key"] == "U" && ((string)bn["text"]).Contains("Alpha 4") && up != null && (string)up["latest"] == "Alpha 4";
                HubKey(Key(ConsoleKey.U, 'u')); ViewCheck("hub: [Up] confirm");
                bool b = pg != null && pg.Kind == "selfUpdate" && pg.Data != null && (string)pg.Data["latest"] == "Alpha 4" && pg.Keys.Contains("[Enter] Обновить") && pg.Keys.Contains("[Esc] Не сейчас");
                HubKey(Key(ConsoleKey.Enter, '\r')); ViewCheck("hub: [Up] done");
                bool c = simUpdates.Count == 2 && simUpdates[0] == "Alpha 4" && simUpdates[1] == "restart" && pg != null && pg.Kind == "info" && !UpAvail();
                HubKey(Key(ConsoleKey.Enter, '\r'));
                // the settings row: no newer version any more, the check says so
                HubKey(Key(ConsoleKey.N, 'n'));
                bool d = pg != null && pg.Kind == "settings" && pg.Items.Count == 8 && pg.Items[5].StartsWith("Установщик: Alpha 4") && pg.Keys.Contains("[U] Проверить обновления");
                HubKey(Key(ConsoleKey.U, 'u'));
                bool e = msg == "У тебя последняя версия" && pg != null && pg.Kind == "settings" && BuildSnapshot()["banner"] == null;
                upCheck = new SelfUpdate.CheckResult { Current = "Alpha 3", Latest = "Alpha 4", Newer = true };   // the settings row opens the confirm too
                HubKey(Key(ConsoleKey.Escape, (char)27));
                HubKey(Key(ConsoleKey.N, 'n')); pg.Sel = 5; HubKey(Key(ConsoleKey.Enter, '\r'));
                bool f = pg != null && pg.Kind == "selfUpdate";
                HubKey(Key(ConsoleKey.Escape, (char)27));
                ok = (a && b && c && d && e && f && pg == null).ToString();
            }
            catch (Exception ex) { ok = "ошибка " + ex.Message; }
            finally
            {
                simMediaRoot = old;
                upCheck = new SelfUpdate.CheckResult { Current = "Alpha 3", Latest = "Alpha 4", Newer = true };
                screen = 3; pg = null; msg = null;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
            return "\"hubSelfUpdate\":\"" + ok + "\"";
        }
    }
}
