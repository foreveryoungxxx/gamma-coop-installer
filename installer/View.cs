using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    // window UI: turns the state of the App (the same state the console draws) into one JSON snapshot; see ui\mock.js for the shapes.
    // Cheap on purpose: no disk reads here (the hub status is cached when the hub is entered).
    public partial class App
    {
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // ------------------------------------------------------------ hub status cache (refreshed on HubInit / HubHome / ShowSync)
        string[] hubSync;                          // {tone, text} of the pre-launch sync check, null = unknown
        string hubBuildId = "", hubBuildWhen = "", hubBuildSource = "";
        string hubPlayProfile = "", hubPlayWhy = "", hubRootShown;
        bool hubPlayCan, hubNoGame;                // hubNoGame: no game folder known (or no GAMMA\ModOrganizer.exe in it): the window puts the install card first
        static readonly string[] DemoSync = { "warn", "Игра отличается от сборки хоста (3 модов) — смотри [5]" };

        void RefreshHubCache()
        {
            try
            {
                string r = KnownRoot();
                hubRootShown = r ?? (simulate ? SimRoot : null);
                hubNoGame = !simulate && (r == null || !File.Exists(Path.Combine(r, @"GAMMA\ModOrganizer.exe")));
                hubBuildId = ""; hubBuildWhen = ""; hubBuildSource = "";
                if (simulate)
                {
                    hubBuildId = "3fa91c07be42"; hubBuildWhen = "26.11.2026 14:05"; hubBuildSource = "HOST-PC";
                    hubPlayProfile = simPlayChosen ?? Coop.CoopProfile; hubPlayCan = true; hubPlayWhy = "";
                    return;
                }
                if (r == null) { hubPlayProfile = ""; hubPlayCan = false; hubPlayWhy = "игра не найдена — сначала установи её ([1])"; return; }
                InstalledInfo ii = Coop.ReadInstalled(r);
                if (ii != null && ii.BuildId.Length > 0)
                {
                    hubBuildId = ii.BuildId; hubBuildSource = ii.Source;
                    DateTime t;
                    if (DateTime.TryParse(ii.Created, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) hubBuildWhen = t.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Inv);
                    else if (ii.AppliedAt != DateTime.MinValue) hubBuildWhen = ii.AppliedAt.ToString("dd.MM.yyyy HH:mm", Inv);
                }
                string gamma = Path.Combine(r, "GAMMA");
                List<string> profs = Coop.Profiles(gamma);
                string mo2 = Coop.ActiveProfile(gamma);
                hubPlayProfile = profs.Count > 0 ? PlayProfileOf(r, profs, mo2) : mo2;
                hubPlayCan = File.Exists(Path.Combine(r, "GAMMA Coop.exe"));
                hubPlayWhy = hubPlayCan ? "" : "нет GAMMA Coop.exe — сначала установи игру ([1]) или почини кооп ([4])";
            }
            catch (Exception e) { Log("Состояние хаба: " + e.Message); }
        }

        // ------------------------------------------------------------ small helpers
        static string Tn(int c)
        {
            if (c == CMuted) return "muted";
            if (c == CDim) return "dim";
            if (c == COk) return "ok";
            if (c == CWarn) return "warn";
            if (c == CBad) return "bad";
            if (c == Tone[7] || c == Tone[5]) return "accent";
            return "text";
        }

        static double Fin(double d) { return double.IsNaN(d) || double.IsInfinity(d) ? 0 : d; }

        static Dictionary<string, object> Ln2(string text, string tone) { return Dict("t", text, "c", tone); }

        static Dictionary<string, object> KeyBtn(string k, string label, bool primary, bool danger)
        {
            Dictionary<string, object> d = Dict("k", k, "label", label);
            if (primary) d["primary"] = true;
            if (danger) d["danger"] = true;
            return d;
        }

        // "[Enter] Применить   [U] Обновить   [↑↓] Выбор" -> buttons; navigation hints are skipped, "Enter/O" = Enter
        static List<object> ParseKeys(string text, string primaryKey)
        {
            List<string[]> ks = new List<string[]>();
            foreach (Match m in Regex.Matches(text ?? "", @"\[([^\]]+)\]\s*([^\[]*)"))
            {
                string k = m.Groups[1].Value.Trim(), label = m.Groups[2].Value.Trim();
                int sl = k.IndexOf('/');
                if (sl > 0) k = k.Substring(0, sl).Trim();
                if (k.Length == 0 || label.Length == 0) continue;
                if (k.IndexOf('↑') >= 0 || k.IndexOf('↓') >= 0 || Regex.IsMatch(k, @"^\d-\d$") || k.StartsWith("Ctrl+") || k.StartsWith("люб")) continue;
                ks.Add(new string[] { k, label });
            }
            if (primaryKey == null)
            {
                foreach (string[] k in ks) if (k[0] == "Enter") primaryKey = "Enter";
                if (primaryKey == null) foreach (string[] k in ks) if (k[0] != "Esc") { primaryKey = k[0]; break; }
            }
            List<object> r = new List<object>();
            foreach (string[] k in ks)
            {
                bool danger = k[0] == "Del" || k[1].StartsWith("Распустить") || k[1].StartsWith("Удалить");
                r.Add(KeyBtn(k[0], k[1], k[0] == primaryKey && !danger, danger));   // a destructive button is red, never the green main one
            }
            return r;
        }

        static readonly Dictionary<string, string> PageSub = new Dictionary<string, string> {
            { "buildList", "Что загрузить" }, { "rootList", "Нашёл несколько" }, { "askRoot", "Нужен путь" }, { "diff", "Сборка ещё не применена — проверь список" },
            { "same", "Изменений нет" }, { "fullSync", "Долго и тяжело — подтверди" }, { "closeGame", "Игра и Mod Organizer мешают" },
            { "profilePick", "Профиль MO2, моды которого получат друзья" }, { "saved", "Можно отправлять друзьям" }, { "repairConfirm", "Моды кооп из последней сборки" },
            { "repairOffer", "Хост прислал файл с модами" }, { "pending", "Прошлый запуск оборвался" }, { "crashes", "Логи сохраняются сами" }, { "shots", "Скриншоты игры (клавиша F12)" }, { "chars", "Сейвы из папки игры" }, { "logs", "Журналы установщика, лаунчера и игры" },
            { "settings", "Папки игры, ник для команды, переезд" }, { "moveCheck", "Проверь, что я сделаю, — ничего ещё не тронуто" }, { "moveDone", "Игра на новом месте" }, { "movePending", "Прошлый переезд не закончился" },
            { "keys", "Управление игры и MCM" }, { "gfx", "Пока не нажмёшь «Сохранить», в файлы игры ничего не пишется" }, { "playProfile", "С каким профилем Mod Organizer открывается игра" },
            { "addModPick", "Архив мода: из «Загрузок» или свой файл" }, { "addModChoose", "В архиве несколько вариантов" }, { "addModConfirm", "Проверь, что поставлю" }, { "addModExists", "Такой мод уже стоит" },
            { "addModFomod", "Мод ставится через Mod Organizer" }, { "addModDone", "Мод лежит первым в списке профиля" },
            { "repairHelper", "Для хоста: файл починки по отчёту друга" }, { "repairBuildConfirm", "Проверь список модов" }, { "extrasConfirm", "Лишние файлы настроек" }, { "repairDone", "Можно отправлять другу" },
            { "team", "Друзья, их моды и конфликты" }, { "achievements", "Прогресс, как в Steam" }, { "confirm", "Подтверди" }, { "selfUpdate", "Новая версия установщика и лаунчера" }, { "hostUpdate", "Скачаю только отличающиеся файлы" }, { "hostOffline", "Хост не ответил" }, { "rendererPick", "Каким запуском открывать игру" },
            { "basePlan", "Для хоста: база G.A.M.M.A. одним файлом" }, { "baseDone", "Можно отправлять другу" }, { "info", "Готово" }, { "error", "Ничего не поменялось" } };

        const string InstallPathHint = @"Введи полный путь к папке, например D:\GAMES\STALKER_GAMMA (без пробелов и русских букв)";

        static string Pretty(string s) { return Regex.Replace(s ?? "", @"\bGAMMA\b", "G.A.M.M.A."); }

        // ------------------------------------------------------------ the snapshot
        string SnapshotJson()
        {
            return "{\"t\":\"state\",\"s\":" + Js.Serialize(BuildSnapshot()) + "}";
        }

        Dictionary<string, object> BuildSnapshot()
        {
            double now = clock.Elapsed.TotalSeconds;
            string scr = screen == 3 ? "hub" : (screen == 2 && eng != null ? "progress" : "install");
            Dictionary<string, object> s = new Dictionary<string, object>();
            s["app"] = Dict("version", Coop.CurrentVersion, "gamma", Coop.GammaVer, "xr", Coop.XrrazomVer, "sim", simulate, "official", Official.Where,
                "root", hubRootShown, "build", hubBuildId.Length > 0 ? Dict("id", hubBuildId) : null,
                "play", Dict("profile", hubPlayProfile, "can", hubPlayCan, "why", hubPlayWhy), "radmin", RadminSnap(), "update", UpdateSnap());
            s["team"] = TeamSnap();
            s["screen"] = scr;
            s["locked"] = job != null || scr != "hub";
            bool editOpen = (screen == 3 && hEdit) || (screen == 0 && editing);
            s["toast"] = msg != null && now < msgUntil && !editOpen ? Dict("text", msg, "tone", Tn(msgColor)) : null;
            s["banner"] = null; s["hub"] = null; s["job"] = null; s["page"] = null; s["edit"] = null; s["install"] = null; s["progress"] = null;

            if (scr == "hub")
            {
                if (job != null)
                {
                    Job j = job;
                    s["job"] = Dict("title", jobTitle, "pct", Fin(j.Pct) < 0 || j.Pct < 0 ? -1.0 : Fin(j.Pct), "label", j.Label ?? "");
                }
                else if (pg != null) s["page"] = PageSnap(pg);
                else
                {
                    string[] sy = hubSync ?? (simulate ? DemoSync : null);
                    s["hub"] = Dict("sel", hubSel, "status", Dict("build", hubBuildId.Length > 0 ? Dict("id", hubBuildId, "when", hubBuildWhen, "source", hubBuildSource) : null,
                        "sync", sy != null ? Dict("tone", sy[0], "text", sy[1]) : null, "noGame", hubNoGame));
                    string rl = ResumeLine();
                    if (pendRoot != null) s["banner"] = Dict("text", "Обновление не закончено — [R] вернуть моды как были", "tone", "bad", "key", "R", "label", "Вернуть как было");
                    else if (rl != null) s["banner"] = Dict("text", rl, "tone", fprog.Finished ? "ok" : "warn", "key", null, "label", fprog.Finished ? "К установке" : "Продолжить", "menu", 0);
                    else if (UpAvail()) s["banner"] = Dict("text", "Вышла " + upCheck.Latest + " — обновить?", "tone", "accent", "key", "U", "label", "Обновить");
                    else if (HostNewerBanner()) s["banner"] = Dict("text", "Хост обновил сборку — [U] обновиться", "tone", "accent", "key", "U", "label", "Обновиться");
                }
                if (hEdit) s["edit"] = Dict("title", hEditTitle, "hint", hEditHint, "label", hEditLabel.Trim(), "text", ed.Text, "seq", editSeq,
                    "browse", hEditBrowse.Length > 0 ? hEditBrowse : null, "msg", EditMsg(now));
            }
            else if (scr == "install")
            {
                s["install"] = InstallSnap();
                string rl = ResumeLine();
                if (screen == 0 && rl != null)
                    s["banner"] = Dict("text", rl, "tone", fprog.Finished ? "ok" : "warn", "key", fprog.Finished ? "K" : "Enter", "label", fprog.Finished ? "Починить кооп" : "Продолжить");
                if (screen == 0 && editing) s["edit"] = Dict("title", "ПАПКА", "hint", InstallPathHint, "label", "Папка:", "text", ed.Text, "seq", editSeq, "browse", "folder", "msg", EditMsg(now));
            }
            else s["progress"] = ProgressSnap(now);
            return s;
        }

        Dictionary<string, object> EditMsg(double now)
        {
            return msg != null && now < msgUntil ? Dict("text", msg, "tone", Tn(msgColor)) : null;
        }

        // ---- a hub page
        Dictionary<string, object> PageSnap(Page p)
        {
            List<object> lines = new List<object>();
            for (int i = 0; i < p.WText.Count; i++) lines.Add(Ln2(p.WText[i], Tn(p.WCols[i])));
            List<object> detail = new List<object>();
            object items = null;
            if (p.Items != null)
            {
                items = p.Items.ToArray();
                if (p.Detail != null && p.Items.Count > 0 && p.Sel >= 0 && p.Sel < p.Items.Count) foreach (string d in p.Detail(p.Sel)) detail.Add(d);
            }
            object data = p.Data;
            List<object> keys;
            int sel = p.Sel;
            string sub;
            if (!PageSub.TryGetValue(p.Kind, out sub)) sub = "";
            if (p.Kind == "keys" && kM != null)
            {
                data = KeysData(); sel = kSel;
                if (kCap != 0) keys = new List<object>();   // a mouse click on a button would be taken as the new key
                else if (kMode == 1) keys = new List<object> { KeyBtn("N", "Нет", false, false), KeyBtn("Esc", "Остаться", false, false), KeyBtn("S", "Да, сохранить", true, false) };
                else if (kMode == 2) keys = new List<object> { KeyBtn("Esc", "Нет", false, false), KeyBtn("Enter", "Да", true, false) };
                else keys = new List<object> { KeyBtn("Esc", "Назад", false, false), KeyBtn("Del", "Снять", false, true), KeyBtn("T", "Как у хоста", false, false), KeyBtn("A", "Все как у хоста", false, false), KeyBtn("S", "Сохранить", false, false), KeyBtn("Enter", "Сменить", true, false) };
            }
            else if (p.Kind == "gfx" && xM != null)
            {
                data = GfxData(); sel = xSel;
                keys = xMode == 1 ? new List<object> { KeyBtn("Esc", "Выйти без сохранения", false, false), KeyBtn("S", "Сохранить", true, false) }
                    : new List<object> { KeyBtn("Esc", "Назад", false, false), KeyBtn("R", "Сброс", false, false), KeyBtn("S", "Сохранить", true, false) };
            }
            else keys = ParseKeys(p.Keys, p.Kind == "saved" ? "S" : ((p.Kind == "team" || p.Kind == "integrity" || p.Kind == "hostOffline") && p.Data != null && p.Data.ContainsKey("primary") ? (string)p.Data["primary"] : null));
            if (p.Kind == "integrity" && p.Data != null) sub = (bool)p.Data["ok"] ? "Всё на месте" : "Есть что чинить";
            Dictionary<string, object> r = Dict("kind", p.Kind, "title", p.Title, "sub", sub, "lines", lines, "items", items, "sel", sel, "detail", detail, "keys", keys, "data", data);
            return r;
        }

        Dictionary<string, object> KeysData()
        {
            List<object> rows = new List<object>();
            foreach (KeyRow r in kView)
            {
                if (r.Header) { rows.Add(Dict("header", true, "name", r.Name)); continue; }
                rows.Add(Dict("name", r.Name, "id", r.Id, "mine", Keys.KeyText(r, false), "host", kM.HasHost ? Keys.KeyText(r, true) : "", "changed", r.Changed,
                    "hostDiff", kM.HasHost && r.HostKnown && Keys.DiffersFromHost(r), "flag", r.Flag.ToString(), "note", r.Note, "mcm", r.Mcm));
            }
            int fc;
            KeysFooter(out fc);
            return Dict("hasHost", kM.HasHost, "hostFrom", kM.HasHost ? kM.HostFrom : "", "rows", rows, "sel", kSel, "onlyConf", kOnlyConf, "showAll", kShowAll,
                "conflicts", kM.Conflicts, "possible", kM.Possible, "changed", Keys.ChangedCount(kM), "capture", kCap, "mode", kMode, "allCount", kAllCount, "note", kNote);
        }

        Dictionary<string, object> GfxData()
        {
            List<object> rows = new List<object>();
            foreach (GfxRow r in xM.Rows) rows.Add(Dict("name", r.Name, "value", r.Label(r.Cur), "changed", r.Changed, "load", r.Load));
            int cp = Graphics.CurrentPreset(xM);
            return Dict("hw1", Graphics.HwLine1(xM.Hw), "hw2", Graphics.HwLine2(xM.Hw), "current", cp >= 0 ? Graphics.PresetNames[cp] : "свои настройки",
                "reco", Graphics.PresetNames[xM.Reco], "hwKnown", xM.HwKnown, "presets", Graphics.PresetNames, "presetActive", cp, "sel", xSel, "mode", xMode,
                "changed", Graphics.ChangedCount(xM), "note", GfxNote(), "detail", GfxDetail(), "rows", rows);
        }

        // ---- install step 1 / consent
        Dictionary<string, object> InstallSnap()
        {
            lock (lk)
            {
                int vc, fc, dc;
                string vt = VpnText("…", out vc), ft = FolderText(out fc), dt = DiskText("…", out dc);
                List<object> modl = new List<object>();
                for (int i = 0; i < 4; i++) modl.Add(Dict("name", ModNames[i], "on", mods[i]));
                List<object> chk = new List<object>();
                foreach (Check c in checks) chk.Add(Dict("id", c.Id, "label", c.Label, "status", c.Status, "text", c.Text));
                List<object> keys;
                if (screen == 1) keys = new List<object> { KeyBtn("Esc", "Назад", false, false), KeyBtn("Enter", "Согласен и начать", true, false) };
                else
                {
                    keys = new List<object>();
                    foreach (Dictionary<string, object> k in ParseKeys(InstallKeysText(), "Enter"))
                    {
                        string kk = (string)k["k"];
                        if (kk != "P" && kk != "Q") keys.Add(k);
                    }
                }
                return Dict("vpn", Dict("text", vt, "tone", Tn(vc)), "root", root, "folderLine", Dict("text", ft, "tone", Tn(fc)), "diskLine", Dict("text", dt, "tone", Tn(dc)),
                    "mods", modl, "checks", chk, "repairAvail", repairAvail, "consent", screen == 1, "editing", editing, "keys", keys);
            }
        }

        // ---- progress
        Dictionary<string, object> ProgressSnap(double now)
        {
            List<object> stages = new List<object>(), items = new List<object>(), stats = new List<object>();
            Phase ph;
            string head, count, wl = "", err = "";
            double overall, wfrac = 0;
            int more = 0;
            lock (eng.L)
            {
                ph = eng.Phase;
                int hc;
                head = ProgHead(ph, "", out hc);
                for (int i = 0; i < Engine.StageNames.Length; i++)
                {
                    string label = Engine.StageNames[i];
                    if (i == 4 && eng.StTot[4] > 0) label = "Моды (" + eng.StCmp[4] + " / " + eng.StTot[4] + ")";
                    stages.Add(Dict("name", label, "state", eng.StageState(i, now)));
                }
                List<Item> list = new List<Item>(eng.Items.Values);
                list.Sort(delegate (Item a, Item b) { return a.Id.CompareTo(b.Id); });
                for (int k = 0; k < list.Count && k < 6; k++)
                {
                    Item it = list[k];
                    items.Add(Dict("name", it.Name, "op", OpRu(it.Op), "pct", Fin(it.Pct) < 0 ? -1.0 : it.Pct, "mb", Mb(it.Bytes), "speed", it.Speed > 0 && it.Op == "Download" ? Mb(it.Speed) : ""));
                }
                more = Math.Max(0, list.Count - 6);
                overall = Fin(eng.Overall());
                count = ProgCount();
                List<string[]> st = new List<string[]>();
                ProgStats(ph, now, st);
                foreach (string[] x in st) stats.Add(Dict("l", x[0], "v", x[1]));
                if (ph == Phase.Failed) err = FriendlyError(eng.Error);
                if (ph == Phase.RateLimit) wl = HourglassTime(now, out wfrac);
            }
            string overlay = null;
            if (showLog) overlay = "log";
            else if (stopping) overlay = "rollback";
            else if (confirmStop) overlay = "confirmStop";
            else if (ph == Phase.RateLimit) overlay = "ratelimit";
            else if (ph == Phase.Failed) overlay = "failed";
            else if (ph == Phase.Done) overlay = "done";

            Dictionary<string, object> done = null;
            if (ph == Phase.Done)
            {
                List<string> dl = new List<string>(); List<int> dc = new List<int>();
                DoneLines(dl, dc);
                List<object> dls = new List<object>();
                for (int i = 3; i < dl.Count; i++) dls.Add(Ln2(dl[i], Tn(dc[i])));
                done = Dict("title", dl[1], "lines", dls);
            }
            List<object> logLines = new List<object>();
            if (overlay == "log") foreach (string x in eng.Recent(15)) logLines.Add(x);

            List<object> keys;
            if (overlay == "rollback") keys = new List<object>();
            else if (overlay == "log") keys = new List<object> { KeyBtn("L", "Закрыть", false, false) };
            else if (overlay == "confirmStop") keys = new List<object> { KeyBtn("Esc", "Нет", false, false), KeyBtn("Enter", "Да", true, false) };
            else keys = ParseKeys(ProgKeysText(ph), ph == Phase.Paused ? "P" : "Enter");

            string mode = eng.Load ? "ЗАГРУЗКА СБОРКИ" : (eng.Repair ? "ПОЧИНКА КООПА" : "УСТАНОВКА");
            string title = mode + (pass != null ? " · " + Pretty(pass.Name) + " · " + pass.Channel : "");
            return Dict("title", title, "phase", ph == Phase.Running ? "running" : (ph == Phase.Paused ? "paused" : (ph == Phase.RateLimit ? "ratelimit" : (ph == Phase.Failed ? "failed" : "done"))),
                "head", head, "stages", stages, "items", items, "more", more, "overall", overall, "count", count, "stats", stats,
                "net", "сеть: напрямую · сон ПК запрещён", "log", "лог: " + Path.GetFileName(logPath), "overlay", overlay, "confirmText", ConfirmStopText(),
                "wait", Dict("left", wl, "frac", Fin(wfrac)), "error", err, "done", done, "logLines", logLines, "keys", keys);
        }

        // ------------------------------------------------------------ selftest (-Headless -Simulate): every state the simulation shows must give a snapshot that parses back
        readonly StringBuilder viewFail = new StringBuilder();
        int viewChecked;

        static readonly string[][] ViewExpects = {
            new string[] { "start", "install/" }, new string[] { "consent", "install/" },
            new string[] { "extra:", "progress/" },
            new string[] { "hub: menu", "hub/" },
            new string[] { "hub: [3] choose profile", "hub/profilePick" }, new string[] { "hub: [3] profile G.A.M.M.A selected", "hub/profilePick" },
            new string[] { "hub: [3]", "hub/saved" },
            new string[] { "hub: [2] build list", "hub/buildList" },
            new string[] { "hub: [2] diff, already", "hub/same" }, new string[] { "hub: [2] diff, other GAMMA version, no", "hub/same" },
            new string[] { "hub: [U]", "progress/" }, new string[] { "hub: [2] update", "progress/" }, new string[] { "hub: [2] appl", "progress/" },
            new string[] { "hub: [2] diff", "hub/diff" },
            new string[] { "hub: [2] full sync", "hub/fullSync" },
            new string[] { "hub: [4] repair confirm", "hub/repairConfirm" },
            new string[] { "hub: [4] repair file from the host", "hub/repairOffer" }, new string[] { "hub: [4] light repair file", "hub/repairOffer" }, new string[] { "hub: [4] repair file applied", "progress/" },
            new string[] { "hub: [5] [X] confirm", "hub/extrasConfirm" },
            new string[] { "hub: [5]", "hub/integrity" },
            new string[] { "hub: [H] friend", "hub/repairHelper" }, new string[] { "hub: [H] confirm", "hub/repairBuildConfirm" }, new string[] { "hub: [H] repair file saved", "hub/repairDone" },
            new string[] { "hub: [H] light confirm", "hub/repairBuildConfirm" }, new string[] { "hub: [H] light done", "hub/repairDone" },
            new string[] { "hub: [G] base file confirm", "hub/basePlan" }, new string[] { "hub: [G] base file saved", "hub/baseDone" },
            new string[] { "hub: [K]", "hub/keys" },
            new string[] { "hub: [V] graphics saved", "hub/info" }, new string[] { "hub: [V]", "hub/gfx" },
            new string[] { "hub: [C] characters", "hub/chars" }, new string[] { "hub: [C] confirm", "hub/confirm" }, new string[] { "hub: [S]", "hub/shots" }, new string[] { "hub: [J]", "hub/logs" },
            new string[] { "hub: [T] confirm", "hub/confirm" }, new string[] { "hub: [T] page", "hub/team" }, new string[] { "hub: [A] confirm", "hub/confirm" }, new string[] { "hub: [A] page", "hub/achievements" }, new string[] { "hub: [Up] confirm", "hub/selfUpdate" },
            new string[] { "hub: [addmod] pick", "hub/addModPick" }, new string[] { "hub: [addmod] confirm", "hub/addModConfirm" }, new string[] { "hub: [addmod] done", "hub/addModDone" },
            new string[] { "hub: [a6] host update", "hub/hostUpdate" }, new string[] { "hub: [a6] host same", "hub/info" }, new string[] { "hub: [a6] host offline", "hub/hostOffline" }, new string[] { "hub: [a6] host noaddr", "hub/hostOffline" },
            new string[] { "hub: [a6] host error", "hub/error" }, new string[] { "hub: [a6] github confirm", "hub/selfUpdate" }, new string[] { "hub: [a6] settings friend", "hub/settings" },
            new string[] { "hub: [N]", "hub/settings" }, new string[] { "hub: [M] check", "hub/moveCheck" }, new string[] { "hub: [M] done", "hub/moveDone" },
            new string[] { "hub: [L] crashes", "hub/crashes" }, new string[] { "hub: [L] back", "hub/" },
            new string[] { "hub: crash", "hub/" }, new string[] { "hub: sync", "hub/" },
            new string[] { "hub: [P] play profile page closed", "hub/" }, new string[] { "hub: [P] play profile chosen", "hub/" }, new string[] { "hub: [P]", "hub/playProfile" },
            new string[] { "hub: [F5]", "hub/" } };

        void ViewFail(string label, string what) { viewFail.Append(viewFail.Length > 0 ? "; " : "").Append(label).Append(": ").Append(what); }

        static int Cnt(object o) { System.Collections.ICollection c = o as System.Collections.ICollection; return c == null ? 0 : c.Count; }

        void ViewCheck(string label)
        {
            try
            {
                Dictionary<string, object> o = Js.DeserializeObject(SnapshotJson()) as Dictionary<string, object>;
                Dictionary<string, object> sn = o == null || !o.ContainsKey("s") ? null : o["s"] as Dictionary<string, object>;
                if (sn == null || !sn.ContainsKey("screen") || !sn.ContainsKey("app")) { ViewFail(label, "нет screen/app"); return; }
                viewChecked++;
                string scr = (string)sn["screen"];
                Dictionary<string, object> pd = sn["page"] as Dictionary<string, object>;
                string kind = pd != null ? (string)pd["kind"] : "";
                foreach (string[] ex in ViewExpects)
                {
                    if (!label.StartsWith(ex[0], StringComparison.Ordinal)) continue;
                    if (ex[1] != scr + "/" + kind) ViewFail(label, "ждали " + ex[1] + ", получили " + scr + "/" + kind);
                    break;
                }
                if (pd != null)
                {
                    if (Cnt(pd["keys"]) == 0) ViewFail(label, "у страницы " + kind + " нет кнопок");
                    Dictionary<string, object> pdata = pd["data"] as Dictionary<string, object>;
                    if ((kind == "keys" || kind == "gfx") && (pdata == null || Cnt(pdata["rows"]) == 0)) ViewFail(label, kind + ": нет строк");
                    if (kind == "integrity" && pdata != null && (bool)pdata["ok"] != (label.IndexOf("all fine", StringComparison.Ordinal) >= 0 || label.IndexOf("after X", StringComparison.Ordinal) >= 0)) ViewFail(label, "integrity ok не тот");
                    if (kind == "integrity" && pdata != null && label.IndexOf("extra configs", StringComparison.Ordinal) >= 0 && (Cnt(pdata["extraList"]) == 0 || (string)pdata["primary"] != "X")) ViewFail(label, "integrity: нет лишних файлов настроек");
                    if (kind == "extrasConfirm" && (pdata == null || Cnt(pdata["list"]) == 0)) ViewFail(label, "extrasConfirm: нет списка");
                    if (kind == "shots" && (pdata == null || Cnt(pdata["files"]) != 4)) ViewFail(label, "shots: файлов " + (pdata == null ? -1 : Cnt(pdata["files"])));
                    if (kind == "chars" && (pdata == null || ((string)pdata["state"]).Length == 0 || ((string)pdata["state"] == "list") != (Cnt(pdata["chars"]) > 0))) ViewFail(label, "chars: нет данных");
                    if (kind == "logs")
                    {
                        Dictionary<string, object> lv = pdata == null ? null : pdata["view"] as Dictionary<string, object>;
                        if (lv == null || ((string)lv["text"]).Length == 0) ViewFail(label, "logs: пустой просмотр");
                    }
                    if (kind.StartsWith("addMod", StringComparison.Ordinal) && (pdata == null || ((string)pdata["profile"]).Length == 0)) ViewFail(label, kind + ": нет профиля");
                    if (kind == "addModPick" && (pdata == null || Cnt(pdata["archives"]) != 1)) ViewFail(label, "addModPick: архивов " + (pdata == null ? -1 : Cnt(pdata["archives"])));
                    if ((kind == "addModConfirm" || kind == "addModDone") && (pdata == null || ((string)pdata["name"]).Length == 0 || ((string)pdata["target"]).Length == 0)) ViewFail(label, kind + ": нет имени или папки");
                    if (kind == "settings" && (pdata == null || ((string)pdata["root"]).Length == 0 || ((string)pdata["nick"]).Length == 0)) ViewFail(label, "settings: нет данных");
                    if (kind == "team" && (pdata == null || ((string)pdata["mode"]).Length == 0 || (sn["team"] == null && label.IndexOf("offline", StringComparison.Ordinal) < 0))) ViewFail(label, "team: нет данных");
                    if (kind == "team" && pdata != null && (string)pdata["mode"] == "host" && label.StartsWith("hub: [T] page host", StringComparison.Ordinal) && Cnt(pdata["members"]) != 3) ViewFail(label, "team: участников " + Cnt(pdata["members"]));
                    if (kind == "achievements" && (pdata == null || (label.IndexOf("offline", StringComparison.Ordinal) < 0 && (Cnt(pdata["groups"]) != AchDefCount("groupsShown") || Cnt(pdata["items"]) != AchDefCount("items"))))) ViewFail(label, "achievements: " + (pdata == null ? "нет данных" : Cnt(pdata["groups"]) + " групп, " + Cnt(pdata["items"]) + " достижений"));
                    if (kind == "hostUpdate" && (pdata == null || ((string)pdata["host"]).Length == 0)) ViewFail(label, "hostUpdate: нет id хоста");
                    if (kind == "hostOffline" && (pdata == null || (string)pdata["primary"] != "R")) ViewFail(label, "hostOffline: нет главной кнопки");
                    if (kind == "selfUpdate" && (pdata == null || ((string)pdata["latest"]).Length == 0)) ViewFail(label, "selfUpdate: нет версии");
                    if (kind == "moveCheck" &&(pdata == null || Cnt(pdata["lines"]) == 0)) ViewFail(label, "moveCheck: нет строк");
                    if (kind == "moveDone" && (pdata == null || ((string)pdata["to"]).Length == 0)) ViewFail(label, "moveDone: нет путей");
                    if (kind == "playProfile" && (pdata == null || Cnt(pdata["profiles"]) != 3)) ViewFail(label, "playProfile: профили");
                    if (kind == "saved" && (pdata == null || ((string)pdata["path"]).Length == 0)) ViewFail(label, "saved: нет пути");
                    if ((kind == "diff" || kind == "same") && (pdata == null || !pdata.ContainsKey("gamma"))) ViewFail(label, kind + ": нет данных");
                }
                Dictionary<string, object> pr = sn["progress"] as Dictionary<string, object>;
                if (scr == "progress" && pr == null) ViewFail(label, "нет progress");
                if (pr != null)
                {
                    string ov = pr["overlay"] as string;
                    if (label == "extra: confirm stop" && ov != "confirmStop") ViewFail(label, "overlay " + ov);
                    if (label == "extra: log overlay" && ov != "log") ViewFail(label, "overlay " + ov);
                    if (label == "extra: FAILED" && (ov != "failed" || ((string)pr["error"]).Length == 0)) ViewFail(label, "overlay " + ov);
                    if (label == "Done" && (ov != "done" || pr["done"] == null)) ViewFail(label, "overlay " + ov);
                    if (Cnt(pr["stages"]) != Engine.StageNames.Length) ViewFail(label, "этапов " + Cnt(pr["stages"]));
                }
                if (label.StartsWith("consent", StringComparison.Ordinal))
                {
                    Dictionary<string, object> ins = sn["install"] as Dictionary<string, object>;
                    if (ins == null || !(bool)ins["consent"]) ViewFail(label, "нет consent");
                }
                if (label == "start")
                {
                    Dictionary<string, object> ins = sn["install"] as Dictionary<string, object>;
                    if (ins == null || Cnt(ins["checks"]) != 8 || Cnt(ins["mods"]) != 4 || Cnt(ins["keys"]) == 0) ViewFail(label, "install: форма");
                }
                if (screen == 3 && pg == null && job == null && sn["hub"] == null) ViewFail(label, "нет hub");
            }
            catch (Exception e) { ViewFail(label, "исключение " + e.Message); }
        }

        // short text of the state, for the log of the smoke test
        string BriefState()
        {
            string scr = screen == 3 ? "hub" : (screen == 2 && eng != null ? "progress" : "install");
            string s = "screen=" + scr;
            if (scr == "hub") s += " job=" + (job != null ? jobTitle : "-") + " page=" + (pg != null ? pg.Kind + "(" + pg.Title + ")" : "-") + " edit=" + (hEdit ? "1" : "0");
            else if (scr == "install") s += " consent=" + (screen == 1 ? "1" : "0") + " edit=" + (editing ? "1" : "0");
            else s += " phase=" + eng.Phase + " overlay=" + (showLog ? "log" : (stopping ? "rollback" : (confirmStop ? "confirmStop" : "-")));
            if (msg != null && clock.Elapsed.TotalSeconds < msgUntil) s += " toast=" + msg;
            return s;
        }
    }
}
