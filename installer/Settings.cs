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
        static string WriteLauncherKey(string r, string key, string value, string what)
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
            L(p, "", CText);
            p.Items = new List<string>();
            p.Items.Add("Папка игры: " + r);
            p.Items.Add("G.A.M.M.A. (Mod Organizer): " + gamma);
            p.Items.Add("Anomaly: " + anomaly);
            p.Items.Add("Ник для команды: " + nick);
            p.Items.Add("Переехать с G.A.M.M.A. в другую папку…");
            string mode = ReadStartMode(r), rend = ReadRenderer(r);
            List<string> titles = RendererTitles(r);
            Dictionary<string, object> up = UpSettingsData(r);
            p.Items.Add(UpSettingsLine(up));
            p.Items.Add("Запуск игры: " + (mode == "mo2" ? "Открывать Mod Organizer" : "Сразу в игру"));
            p.Items.Add("Рендер при запуске: " + (rend.Length > 0 ? rend : RendererAuto));
            p.Data = Dict("root", r, "gamma", gamma, "anomaly", anomaly, "nick", nick, "installer", up, "startMode", mode, "renderer", rend, "rendererLabel", rend.Length > 0 ? rend : RendererAuto, "renderers", titles.ToArray());
            p.Keys = "[↑↓] Выбор   [Enter] Выбрать   [E] Ник   [M] Переехать   [U] Проверить обновления   [S] Режим запуска   [R] Рендер   [Esc] Назад";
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
            p.Hot[ConsoleKey.S] = delegate () { ToggleStartMode(r); };
            p.Hot[ConsoleKey.R] = delegate () { ShowRendererPick(r); };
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
