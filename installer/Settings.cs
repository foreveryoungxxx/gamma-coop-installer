using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    // hub page [N] Настройки: the folders of the game, the nickname for the team, the move; the nickname lives in GAMMA Coop\launcher.json ("nick"), the launcher reads it
    public partial class App
    {
        static readonly JavaScriptSerializer NickJs = new JavaScriptSerializer();

        // ------------------------------------------------------------ the nickname
        static string NickFile(string r) { return Path.Combine(r, @"GAMMA Coop\launcher.json"); }

        // the same default as the launcher: the Windows user name
        static string DefaultNick()
        {
            string u = CleanNick(Environment.UserName);
            return u.Length > 0 ? (u.Length > 32 ? u.Substring(0, 32).Trim() : u) : "player";
        }

        static string CleanNick(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s) if (!char.IsControl(c)) sb.Append(c);
            return sb.ToString().Trim();
        }

        // null = fine, otherwise what is wrong
        static string NickProblem(string s, out string clean)
        {
            clean = (s ?? "").Trim();
            foreach (char c in clean) if (char.IsControl(c)) return "В нике не должно быть управляющих символов";
            if (clean.Length == 0) return "Ник не может быть пустым";
            if (clean.Length > 32) return "Ник длиннее 32 символов (сейчас " + clean.Length + ")";
            return null;
        }

        static string ReadNick(string r)
        {
            try
            {
                string f = NickFile(r);
                if (File.Exists(f))
                {
                    Dictionary<string, object> d = NickJs.DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
                    object o;
                    if (d != null && d.TryGetValue("nick", out o) && o != null)
                    {
                        string n = CleanNick(o.ToString());
                        if (n.Length > 0) return n.Length > 32 ? n.Substring(0, 32).Trim() : n;
                    }
                }
            }
            catch (Exception) { }
            return DefaultNick();
        }

        // null = saved; otherwise the reason it was not. Every other key of the file stays as it is; a file that is not a JSON object is never overwritten.
        static string WriteNick(string r, string nick) { return WriteLauncherKey(r, "nick", nick, "ник"); }

        // one text key of GAMMA Coop\launcher.json (nick, startMode, renderer); what = the word for the messages
        static string WriteLauncherKey(string r, string key, string value, string what) { return WriteLauncherValue(r, key, value, what); }

        // the same for any JSON value (a text or a number)
        static string WriteLauncherValue(string r, string key, object value, string what)
        {
            try
            {
                string f = NickFile(r);
                Dictionary<string, object> d = new Dictionary<string, object>();
                if (File.Exists(f))
                {
                    string txt = File.ReadAllText(f, Encoding.UTF8);
                    if (txt.Trim().Length > 0)
                    {
                        object o;
                        try { o = NickJs.DeserializeObject(txt); }
                        catch (Exception) { return "Файл launcher.json повреждён (это не JSON) — " + what + " не записан, чтобы ничего не испортить: " + f; }
                        d = o as Dictionary<string, object>;
                        if (d == null) return "В файле launcher.json не словарь настроек — " + what + " не записан, чтобы ничего не испортить: " + f;
                    }
                }
                d[key] = value;
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                string tmp = f + ".tmp";
                File.WriteAllText(tmp, NickJs.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(tmp, f, null);
                else File.Move(tmp, f);
                return null;
            }
            catch (Exception e) { return "Не получилось записать " + what + ": " + e.Message; }
        }

        // null = no such key / no file / a bad file
        static string ReadLauncherString(string r, string key)
        {
            try
            {
                string f = NickFile(r);
                if (!File.Exists(f)) return null;
                Dictionary<string, object> d = NickJs.DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
                object o;
                if (d != null && d.TryGetValue(key, out o) && o != null) return o.ToString();
            }
            catch (Exception) { }
            return null;
        }

        // ------------------------------------------------------------ the size of the window interface (WebView2 zoom), launcher.json "uiScale" = integer percent
        int uiScaleCur = 100;                  // what the window shows now
        bool uiScaleLoaded, uiScaleDirty, uiScalePending;   // read from the file / changed and not written yet / changed but no game folder to write to
        double uiScaleSaveAt, uiScaleNextCheck;

        // 80..150, a multiple of 10
        static int NormUiScale(int v) { int s = (int)Math.Round(v / 10.0, MidpointRounding.AwayFromZero) * 10; return Math.Max(80, Math.Min(150, s)); }

        // missing / not a number / no file -> 100
        static int ReadUiScale(string r)
        {
            string t = ReadLauncherString(r, "uiScale");
            int v;
            if (t == null || !int.TryParse(t.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out v)) return 100;
            return NormUiScale(v);
        }

        static string WriteUiScale(string r, int v) { return WriteLauncherValue(r, "uiScale", NormUiScale(v), "размер интерфейса"); }

        // the settings page shows the same numbers as the window
        void UiScaleMirror()
        {
            if (pg != null && pg.Kind == "settings" && pg.Data != null) { pg.Data["uiScale"] = uiScaleCur; pg.Data["uiScalePending"] = uiScalePending; }
        }

        // ------------------------------------------------------------ how the game starts (the launcher reads both keys)
        const string RendererAuto = "Авто (DX11-AVX, иначе DX11)";

        static string ReadStartMode(string r) { return ReadLauncherString(r, "startMode") == "mo2" ? "mo2" : "game"; }

        static string ReadRenderer(string r) { return (ReadLauncherString(r, "renderer") ?? "").Trim(); }

        // the MO2 launch entries of ANOMALY\bin (GAMMA\ModOrganizer.ini [customExecutables] N\title= with N\binary= inside ANOMALY/bin), in the order of the file
        static List<string> RendererTitles(string r)
        {
            List<string> res = new List<string>();
            try
            {
                string f = Path.Combine(r, @"GAMMA\ModOrganizer.ini");
                if (!File.Exists(f)) return res;
                string txt;
                using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8)) txt = sr.ReadToEnd();
                SortedDictionary<int, string[]> ex = new SortedDictionary<int, string[]>();
                bool inSec = false;
                foreach (string raw in txt.Replace("\r", "").Split('\n'))
                {
                    string l = raw.Trim();
                    if (l.StartsWith("[")) { inSec = l.Equals("[customExecutables]", StringComparison.OrdinalIgnoreCase); continue; }
                    if (!inSec) continue;
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(l, @"^(\d+)\\(title|binary)=(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    int n = int.Parse(m.Groups[1].Value);
                    string[] e;
                    if (!ex.TryGetValue(n, out e)) { e = new string[2]; ex[n] = e; }
                    e[m.Groups[2].Value.ToLowerInvariant() == "title" ? 0 : 1] = m.Groups[3].Value.Trim();
                }
                foreach (KeyValuePair<int, string[]> kv in ex)
                {
                    if (string.IsNullOrEmpty(kv.Value[0]) || string.IsNullOrEmpty(kv.Value[1])) continue;
                    string bin = kv.Value[1].Replace('\\', '/').ToLowerInvariant();
                    while (bin.Contains("//")) bin = bin.Replace("//", "/");   // QSettings writes a backslash path with doubled backslashes
                    if (bin.IndexOf("anomaly/bin/", StringComparison.Ordinal) < 0 || res.Contains(kv.Value[0])) continue;
                    res.Add(kv.Value[0]);
                }
            }
            catch (Exception) { }
            return res;
        }

        // ------------------------------------------------------------ the role of this PC: GAMMA Coop\role.txt = "host" or "friend" (Coop.RoleFile; the launcher writes it on Build / Load too, the last action wins)
        string simRole = "";           // -Simulate with a game folder that does not exist: the role is kept here, nothing is written

        // "host" / "friend"; anything else (missing, empty, unknown word) = "" (the launcher decides on its own)
        static string ReadRole(string r)
        {
            try
            {
                string f = Coop.RoleFile(r);
                if (File.Exists(f))
                {
                    string t = File.ReadAllText(f, Encoding.UTF8).Trim().ToLowerInvariant();
                    if (t == "host" || t == "friend") return t;
                }
            }
            catch (Exception) { }
            return "";
        }

        // null = saved (tmp + replace)
        static string WriteRole(string r, string role)
        {
            if (role != "host" && role != "friend") return "Роль может быть только «Хост» или «Друг»";
            try
            {
                string f = Coop.RoleFile(r);
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                string tmp = f + ".tmp";
                File.WriteAllText(tmp, role, new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(tmp, f, null);
                else File.Move(tmp, f);
                return null;
            }
            catch (Exception e) { return "Не получилось записать роль: " + e.Message; }
        }

        // [H] / [F] on the settings page
        void SetRole(string r, string role)
        {
            bool fake = simulate && !Directory.Exists(r);
            string err = fake ? null : WriteRole(r, role);
            if (err != null) { Log("Роль ПК: " + err); SetMsg(err, CBad, 9); return; }
            if (fake) simRole = role;
            Log("Роль ПК: " + role);
            SetMsg(role == "host" ? "Этот ПК — хост. Лаунчер переключится в течение 30 секунд" : "Этот ПК — друг. Лаунчер переключится в течение 30 секунд", COk, 6);
            int sel = pg != null && pg.Items != null ? pg.Sel : 0;
            ShowSettings(r);
            pg.Sel = Math.Max(0, Math.Min(sel, pg.Items.Count - 1));
        }

        // ------------------------------------------------------------ the page
        void StartSettings()
        {
            string r = MediaRoot();
            if (r != null) { ShowSettings(r); return; }
            PickRoot(null, delegate (string pr) { hRoot = pr; ShowSettings(pr); });
        }

        void ShowSettings(string r)
        {
            Page p = NewPage("НАСТРОЙКИ");
            p.Kind = "settings";
            string gamma = Path.Combine(r, "GAMMA"), anomaly = Path.Combine(r, "ANOMALY");
            string nick = ReadNick(r);
            LW(p, "Общие настройки: папки игры, ник для команды и переезд на другую папку или диск.", CMuted);
            bool roleFake = simulate && !Directory.Exists(r);
            string role = roleFake ? simRole : ReadRole(r);
            bool roleOk = roleFake || Directory.Exists(gamma);
            L(p, "Роль этого ПК: " + (!roleOk ? "Сначала установи игру" : role == "host" ? "Хост" : role == "friend" ? "Друг" : "не задана — определяется сама") + (roleOk ? "   ([H] хост, [F] друг)" : ""), CText);
            L(p, "", CText);
            p.Items = new List<string>();
            p.Items.Add("Папка игры: " + r);
            p.Items.Add("G.A.M.M.A. (Mod Organizer): " + gamma);
            p.Items.Add("Anomaly: " + anomaly);
            p.Items.Add("Ник для команды: " + nick);
            p.Items.Add("Переехать с G.A.M.M.A. в другую папку…");
            string mode = ReadStartMode(r), rend = ReadRenderer(r);
            List<string> titles = RendererTitles(r);
            bool friendU = IsFriend(r);
            if (friendU) HostProbeIfStale();
            int shownVer = hostVer;
            Dictionary<string, object> up = UpSettingsData(r);
            p.Items.Add(UpSettingsLine(up));
            p.Items.Add("Запуск игры: " + (mode == "mo2" ? "Открывать Mod Organizer" : "Сразу в игру"));
            p.Items.Add("Рендер при запуске: " + (rend.Length > 0 ? rend : RendererAuto));
            p.Data = Dict("root", r, "gamma", gamma, "anomaly", anomaly, "nick", nick, "installer", up, "startMode", mode, "uiScale", uiScaleCur, "uiScalePending", uiScalePending, "renderer", rend, "rendererLabel", rend.Length > 0 ? rend : RendererAuto, "renderers", titles.ToArray());
            p.Data["role"] = role; p.Data["roleOk"] = roleOk;
            p.Keys = "[↑↓] Выбор   [Enter] Выбрать   [E] Ник   [M] Переехать   [U] " + (friendU ? "Обновиться от хоста   [G] Обновить установщик с GitHub" : "Проверить обновления") + "   [S] Режим запуска   [R] Рендер   [H] Хост   [F] Друг   [Esc] Назад";
            string[] dirs = { r, gamma, anomaly };
            p.OnEnter = delegate (int i)
            {
                if (i >= 0 && i < 3)
                {
                    if (Directory.Exists(dirs[i]) || simulate) OpenForUser(dirs[i]);
                    else SetMsg("Такой папки нет: " + dirs[i], CWarn, 5);
                }
                else if (i == 3) EditNick(r);
                else if (i == 4) StartMove(r);
                else if (i == 5) UpdateKey();
                else if (i == 6) ToggleStartMode(r);
                else if (i == 7) ShowRendererPick(r);
            };
            p.Hot[ConsoleKey.E] = delegate () { EditNick(r); };
            p.Hot[ConsoleKey.M] = delegate () { StartMove(r); };
            p.Hot[ConsoleKey.U] = delegate () { UpdateKey(); };
            if (friendU)
            {
                p.Hot[ConsoleKey.G] = delegate () { GitHubKey(); };
                p.Tick = delegate ()   // the quiet look at the host finished: the row says what it found
                {
                    if (hostVer == shownVer) return;
                    shownVer = hostVer;
                    Dictionary<string, object> up2 = UpSettingsData(r);
                    p.Items[5] = UpSettingsLine(up2);
                    p.Data["installer"] = up2;
                };
            }
            p.Hot[ConsoleKey.S] = delegate () { ToggleStartMode(r); };
            p.Hot[ConsoleKey.R] = delegate () { ShowRendererPick(r); };
            p.Hot[ConsoleKey.H] = delegate () { if (roleOk) SetRole(r, "host"); else SetMsg("Сначала установи игру", CWarn, 5); };
            p.Hot[ConsoleKey.F] = delegate () { if (roleOk) SetRole(r, "friend"); else SetMsg("Сначала установи игру", CWarn, 5); };
            pg = p;
        }

        void EditNick(string r) { EditNick(r, null); }

        // saved: what to do after the nickname is written (null = back to the settings page); the new nickname is passed on
        void EditNick(string r, Action<string> saved)
        {
            OpenEdit("НИК ДЛЯ КОМАНДЫ", "Так тебя увидят друзья в команде. До 32 символов.", ReadNick(r), delegate (string t)
            {
                string clean;
                string bad = NickProblem(t, out clean);
                if (bad != null) { SetMsg(bad, CWarn, 5); return false; }
                string err = WriteNick(r, clean);
                if (err != null) { Log("Ник: " + err); SetMsg(err, CBad, 9); return true; }
                Log("Ник: " + clean);
                SetMsg("Ник сохранён: " + clean, COk, 5);
                if (saved != null) { saved(clean); return true; }
                int sel = pg != null && pg.Items != null ? pg.Sel : 3;
                ShowSettings(r);
                pg.Sel = Math.Max(0, Math.Min(sel, pg.Items.Count - 1));
                return true;
            }, "Ник: ", "");
        }

        // [S] on the settings page: the game starts straight away / Mod Organizer opens first (launcher.json "startMode")
        void ToggleStartMode(string r)
        {
            string now = ReadStartMode(r) == "mo2" ? "game" : "mo2";
            string err = WriteLauncherKey(r, "startMode", now, "режим запуска");
            if (err != null) { Log("Запуск игры: " + err); SetMsg(err, CBad, 9); return; }
            Log("Режим запуска: " + now);
            SetMsg(now == "mo2" ? "Теперь кнопка «Запустить» открывает Mod Organizer" : "Теперь кнопка «Запустить» сразу запускает игру", COk, 6);
            int sel = pg != null && pg.Items != null ? pg.Sel : 6;
            ShowSettings(r);
            pg.Sel = Math.Max(0, Math.Min(sel, pg.Items.Count - 1));
        }

        // [R]: which of the MO2 launch entries of ANOMALY\bin the launcher uses (launcher.json "renderer", empty = automatic)
        void ShowRendererPick(string r)
        {
            List<string> titles = RendererTitles(r);
            string cur = ReadRenderer(r);
            Page p = NewPage("РЕНДЕР ПРИ ЗАПУСКЕ");
            p.Kind = "rendererPick";
            LW(p, "Каким запуском Anomaly открывать игру. «Авто» — DX11-AVX, а если его нет, то DX11.", CMuted);
            if (titles.Count == 0) LW(p, "В Mod Organizer не нашёл запусков Anomaly (GAMMA\\ModOrganizer.ini) — пока работает только «Авто».", CWarn);
            p.Items = new List<string>();
            p.Items.Add(RendererAuto);
            foreach (string t in titles) p.Items.Add(t);
            p.Sel = 0;
            for (int i = 0; i < titles.Count; i++) if (string.Equals(titles[i], cur, StringComparison.OrdinalIgnoreCase)) p.Sel = i + 1;
            p.Data = Dict("current", cur, "auto", RendererAuto, "renderers", titles.ToArray());
            p.Keys = "[↑↓] Выбор   [Enter] Выбрать   [Esc] Назад";
            p.OnEnter = delegate (int i)
            {
                if (i < 0 || i > titles.Count) return;
                string v = i == 0 ? "" : titles[i - 1];
                string err = WriteLauncherKey(r, "renderer", v, "рендер");
                if (err != null) { Log("Рендер: " + err); SetMsg(err, CBad, 9); return; }
                Log("Рендер: " + (v.Length > 0 ? v : "авто"));
                SetMsg(v.Length > 0 ? "Игра будет запускаться через «" + v + "»" : "Рендер выбирается автоматически", COk, 6);
                ShowSettings(r);
                pg.Sel = 7;
            };
            p.OnEsc = delegate () { ShowSettings(r); pg.Sel = 7; };
            pg = p;
        }

        // selftest: the page, the nickname and the move through the keys (everything in a fake game folder in %TEMP%; nothing is copied or started)
        string RunSettingsSim()
        {
            string setOk = "no", nickOk = "no", moveOk = "no";
            string old = simMediaRoot;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_settings_" + Guid.NewGuid().ToString("N"));
            string game = Path.Combine(tmp, "game"), target = Path.Combine(tmp, "new_game"), desk = Path.Combine(tmp, "desk");
            Func<List<string>> oldDesktops = Mover.Desktops;
            try
            {
                MakeTree(game);
                Directory.CreateDirectory(desk);
                WF(game, @"GAMMA Coop\launcher.json", "{\"host\":\"10.0.0.5\",\"skipped\":[\"a\"]}");
                Mover.Desktops = delegate () { return new List<string>(new string[] { desk }); };
                simMediaRoot = game;
                simOpened.Clear(); simMoveSteps.Clear();
                screen = 3; pg = null; msg = null;
                HubKey(Key(ConsoleKey.N, 'n')); ViewCheck("hub: [N] settings");
                bool a = pg != null && pg.Kind == "settings" && pg.Items != null && pg.Items.Count == 8 && pg.Items[0].EndsWith(game) && pg.Items[2].EndsWith(@"ANOMALY") && pg.Items[3].StartsWith("Ник для команды: ");
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool b = simOpened.Count == 1 && simOpened[0] == game;
                setOk = (a && b && pg != null && pg.Data != null && (string)pg.Data["root"] == game).ToString();

                // [E]: the nickname dialog, a bad one first
                HubKey(Key(ConsoleKey.E, 'e'));
                bool d1 = hEdit && hEditTitle == "НИК ДЛЯ КОМАНДЫ";
                ed.Replace(new string('x', 40)); lastCharT = -1;
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool d2 = hEdit && msg != null && msg.Contains("32");
                ed.Replace("Сталкер Один"); lastCharT = -1;
                HubKey(Key(ConsoleKey.Enter, '\r'));
                ViewCheck("hub: [N] settings, nick saved");
                bool d3 = !hEdit && msg == "Ник сохранён: Сталкер Один" && ReadNick(game) == "Сталкер Один" && pg != null && pg.Kind == "settings" && pg.Items[3] == "Ник для команды: Сталкер Один";
                string lj = File.ReadAllText(NickFile(game), Encoding.UTF8);
                bool d4 = lj.Contains("\"host\":\"10.0.0.5\"") && lj.Contains("\"skipped\"");
                nickOk = (d1 && d2 && d3 && d4).ToString();

                // [M]: the move, a target in %TEMP% (the strict path rule is off in the simulation)
                HubKey(Key(ConsoleKey.M, 'm'));
                bool m1 = hEdit && hEditTitle == "НОВАЯ ПАПКА ДЛЯ ИГРЫ";
                ed.Replace(target); lastCharT = -1;
                HubKey(Key(ConsoleKey.Enter, '\r'));
                ViewCheck("hub: [M] check");
                bool m2 = pg != null && pg.Kind == "moveCheck" && pg.Data != null && (bool)pg.Data["canGo"] && ((List<object>)pg.Data["lines"]).Count >= 3 && pg.Keys.Contains("[Enter] Переехать");
                HubKey(Key(ConsoleKey.Enter, '\r'));
                ViewCheck("hub: [M] done");
                bool m3 = pg != null && pg.Kind == "moveDone" && simMoveSteps.Count == 2 && simMoveSteps[0] == "journal:planned:rename" && simMoveSteps[1] == "run" && Directory.Exists(game) && !Directory.Exists(target);
                HubKey(Key(ConsoleKey.D, 'd'));
                bool m4 = simMoveSteps.Count == 3 && simMoveSteps[2].StartsWith("defender:") && simMoveSteps[2].Contains("Remove-MpPreference");
                HubKey(Key(ConsoleKey.Escape, (char)27));
                moveOk = (m1 && m2 && m3 && m4 && pg == null).ToString();
            }
            catch (Exception ex) { setOk = nickOk = moveOk = "ошибка " + ex.Message; }
            finally
            {
                simMediaRoot = old;
                Mover.Desktops = oldDesktops;
                hEdit = false; hRoot = null;
                screen = 3; pg = null; msg = null;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
            return "\"hubSettings\":\"" + setOk + "\",\"hubNick\":\"" + nickOk + "\",\"hubMove\":\"" + moveOk + "\"";
        }
    }
}
