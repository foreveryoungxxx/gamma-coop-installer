using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    // the window talks to the network daemon of the launcher (GAMMA Coop.exe --net) over 127.0.0.1: GET/POST /gc/local/team and /gc/local/achievements.
    // Only from C#: the daemon wants the header X-GC-Local: 1 and no Origin (a web page could not send that and would not be let in anyway).
    class DaemonClient
    {
        public int Port = 27070;                   // tests use another port
        public string Root;                        // the game folder with GAMMA Coop.exe (null = no game)
        public Func<string, bool> Starter;         // starts "<root>\GAMMA Coop.exe --net"; tests replace it
        public int Starts;
        DateTime lastStart = DateTime.MinValue;

        public static Action<string> Log = delegate (string s) { };
        readonly object startLk = new object();

        // <root>\GAMMA Coop\net_daemon.lnk -> "<root>\GAMMA Coop.exe" --net, minimized; rewritten only when target / arguments / folder differ. null = could not be made
        public static string EnsureLnk(string root)
        {
            try
            {
                string exe = Path.Combine(root, "GAMMA Coop.exe");
                string lnk = Path.Combine(root, @"GAMMA Coop\net_daemon.lnk");
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                Type st = sc.GetType();
                Func<string, string> get = delegate (string n) { return (string)st.InvokeMember(n, System.Reflection.BindingFlags.GetProperty, null, sc, null) ?? ""; };
                if (File.Exists(lnk) && string.Equals(get("TargetPath"), exe, StringComparison.OrdinalIgnoreCase) && get("Arguments") == "--net" && string.Equals(get("WorkingDirectory").TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return lnk;
                st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exe });
                st.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "--net" });
                st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { root.TrimEnd('\\') });
                st.InvokeMember("WindowStyle", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { 7 });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                return lnk;
            }
            catch (Exception e) { Log("Ярлык сетевого помощника не создан: " + e.Message); return null; }
        }

        // the daemon must not run elevated like this window: explorer.exe opens the shortcut with the normal user rights (it can pass --net)
        public static bool DefaultStart(string root)
        {
            string lnk = EnsureLnk(root);
            if (lnk != null)
            {
                try { Process.Start("explorer.exe", "\"" + lnk + "\""); Log("Сетевой помощник лаунчера запущен через проводник"); return true; }
                catch (Exception e) { Log("Проводник не запустил ярлык: " + e.Message); }
            }
            Log("Запускаю сетевой помощник напрямую (возможно, с правами администратора)");
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(root, "GAMMA Coop.exe"), "--net");
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = root;
            Process.Start(psi);
            return true;
        }

        // one request, 3 s; the body of the answer (an error status throws)
        public string Http(string method, string path, string body)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Port + path);
            rq.Proxy = null; rq.Method = method;
            rq.Timeout = 3000; rq.ReadWriteTimeout = 3000;
            rq.KeepAlive = false; rq.AllowAutoRedirect = false;
            rq.ServicePoint.Expect100Continue = false;
            rq.Headers.Add("X-GC-Local", "1");
            if (body != null)
            {
                byte[] b = new UTF8Encoding(false).GetBytes(body);
                rq.ContentType = "application/json; charset=utf-8";
                rq.ContentLength = b.Length;
                using (Stream s = rq.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (HttpWebResponse rs = (HttpWebResponse)rq.GetResponse())
            using (StreamReader sr = new StreamReader(rs.GetResponseStream(), new UTF8Encoding(false)))
                return sr.ReadToEnd();
        }

        static bool Refused(Exception e)
        {
            WebException w = e as WebException;
            return w != null && w.Status == WebExceptionStatus.ConnectFailure;
        }

        static string Why(Exception e)
        {
            WebException w = e as WebException;
            if (w != null)
            {
                if (w.Status == WebExceptionStatus.ConnectFailure) return "нет соединения с лаунчером";
                if (w.Status == WebExceptionStatus.Timeout) return "нет ответа за 3 секунды";
                HttpWebResponse r = w.Response as HttpWebResponse;
                if (r != null) return "ответ " + (int)r.StatusCode + " " + r.StatusDescription;
            }
            return e.Message;
        }

        // the raw JSON of the answer; throws an Exception whose Message is the text for the user.
        // The daemon is not running -> it is started (at most once in 30 s) and the call is repeated after 1.5 s.
        public string Call(string method, string path, string body)
        {
            if (string.IsNullOrEmpty(Root) || !File.Exists(Path.Combine(Root, "GAMMA Coop.exe"))) throw new Exception("Сначала установи игру");
            try { return Http(method, path, body); }
            catch (Exception e)
            {
                if (!Refused(e)) throw new Exception("Лаунчер не отвечает — " + Why(e));
                bool started = false, doStart = false;
                lock (startLk)
                {
                    if (Starter != null && (DateTime.UtcNow - lastStart).TotalSeconds >= 30) { lastStart = DateTime.UtcNow; Starts++; doStart = true; }
                }
                if (doStart)
                {
                    try { started = Starter(Root); }
                    catch (Exception se) { throw new Exception("Лаунчер не отвечает — не получилось его запустить: " + se.Message); }
                }
                if (!started) throw new Exception("Лаунчер не отвечает — " + Why(e));
                Thread.Sleep(1500);
                try { return Http(method, path, body); }
                catch (Exception e2) { throw new Exception("Лаунчер не отвечает — " + Why(e2)); }
            }
        }
    }

    // -Simulate: the daemon in memory. A host with a member online and one waiting, or a friend; the actions change it.
    class FakeDaemon
    {
        static readonly JavaScriptSerializer J = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public string Role = "host", Nick = "Сталкер Один", TeamName = "Инвиктус", MeState = "none", MeHost = "";
        public string UState = "none", UText = "", UZip = "";
        public double UFrac;
        public bool Checking, HasReport, AchGameRunning, AchWasReset;
        public readonly List<string> Posts = new List<string>();
        public string AppDir = "";
        int updReads;
        readonly List<Dictionary<string, object>> members = new List<Dictionary<string, object>>();
        List<object> achDefsGroups, achDefsItems;

        public FakeDaemon(string role)
        {
            Role = role;
            members.Add(Mem("m1", "Бродяга", "member", true, "game", "Alpha 3", "3fa91c07be42", new object[] {
                Cf(1, "Gunslinger Guns", "файлы отличаются", 12, "gamedata/scripts/gunslinger_main.script", "update"),
                Cf(1, "Dynamic Weather Plus", "лишний мод", 5, "gamedata/configs/weathers/w_clear.ltx", "disable"),
                Cf(2, "Weapon Animations Pack", "файлы отличаются", 40, "gamedata/anims/weapons/ak74.anm", "update"),
                Cf(3, "Russian Voice Pack", "нет мода", 80, "gamedata/sounds/npc/rus/voice1.ogg", "update"),
                Cf(4, "HD Textures Mix", "мод выключен", 300, "gamedata/textures/wpn/wpn_ak74.dds", "update") }));
            members.Add(Mem("m2", "Новичок", "pending", false, "", "Alpha 3", "", new object[0]));
        }

        public static Dictionary<string, object> Cf(int sev, string mod, string kind, int files, string example, string fix)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["sev"] = sev; d["mod"] = mod; d["kind"] = kind; d["files"] = files; d["example"] = example; d["fix"] = fix;
            return d;
        }

        static int[] Counts(object[] cs)
        {
            int[] c = new int[4];
            foreach (object o in cs) { int s = (int)((Dictionary<string, object>)o)["sev"]; if (s >= 1 && s <= 4) c[s - 1]++; }
            return c;
        }

        static Dictionary<string, object> Mem(string id, string nick, string state, bool online, string status, string app, string build, object[] conflicts)
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["id"] = id; m["nick"] = nick; m["state"] = state; m["online"] = online; m["status"] = status; m["app"] = app; m["buildId"] = build;
            if (id == "host") m["detail"] = Det("l01_escape", "Кордон", "actor_dolg", 0.76, true);   // host: everything; Бродяга: a part
            else if (id == "m1") m["detail"] = Det("", "Затон", "freedom", 24, false);
            m["checked"] = state == "member" ? "2026-12-09T18:40:00Z" : ""; m["counts"] = Counts(conflicts); m["conflicts"] = conflicts;
            return m;
        }

        Dictionary<string, object> Report()
        {
            object[] cs = new object[] {
                Cf(1, "xrRazom Co-op", "файлы отличаются", 3, "gamedata/scripts/xrrazom_coop.script", "update"),
                Cf(3, "Russian Voice Pack", "нет мода", 80, "gamedata/sounds/npc/rus/voice1.ogg", "update"),
                Cf(4, "HD Textures Mix", "лишний мод", 300, "gamedata/textures/wpn/wpn_ak74.dds", "disable") };
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["checked"] = "2026-12-09T18:40:00Z"; r["hostBuildId"] = "3fa91c07be42"; r["conflicts"] = cs; r["error"] = "";
            return r;
        }

        static Dictionary<string, object> Det(string level, string levelName, string faction, double hp, bool inv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            if (level.Length > 0) d["level"] = level;
            if (levelName.Length > 0) d["levelName"] = levelName;
            if (faction.Length > 0) d["faction"] = faction;
            d["hp"] = hp; d["invictus"] = inv;
            return d;
        }

        static Dictionary<string, object> Roster(string nick, string status, bool online, int[] counts)
        {
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["nick"] = nick; r["status"] = status; r["online"] = online; r["app"] = "Alpha 3"; r["counts"] = counts;
            return r;
        }

        // GET /gc/local/team (a read moves the friend's story on: searching -> pending -> member -> checked; an update runs 2 reads)
        public string Team() { Advance(); return Build(); }

        void Advance()
        {
            if (Role == "friend")
            {
                if (MeState == "searching") MeState = "pending";
                else if (MeState == "pending") { MeState = "member"; Checking = true; HasReport = false; }
                else if (MeState == "member" && Checking) { Checking = false; HasReport = true; }
                if (UState == "running" && ++updReads >= 2) { UState = "done"; UText = "Готово"; UFrac = 1; UZip = Path.Combine(Path.GetTempPath(), "GAMMA_Coop_light_sim.zip"); }
            }
        }

        string Build()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            bool host = Role == "host";
            d["role"] = Role; d["nick"] = Nick; d["app"] = "Alpha 3"; d["nickSource"] = host ? "xrrazom" : "windows";
            d["team"] = host ? TeamName : (MeState == "member" ? "Инвиктус" : "");
            d["inviteCodes"] = host ? new object[] { "26.10.20.30", "192.168.1.5" } : new object[0];
            List<object> ms = new List<object>();
            if (host && TeamName.Length > 0)
            {
                object[] hc = new object[] { Cf(1, "GAMMA Coop - Silent Inspect Voice", "файлы отличаются", 2, "gamedata/scripts/gc_voice.script", "rebuild") };
                ms.Add(Mem("host", Nick, "member", true, "idle", "Alpha 3", "3fa91c07be42", hc));
                foreach (Dictionary<string, object> m in members) ms.Add(m);
            }
            d["members"] = ms;
            Dictionary<string, object> me = new Dictionary<string, object>();
            me["state"] = host ? "none" : MeState; me["host"] = MeHost; me["team"] = !host && MeState == "member" ? "Инвиктус" : ""; me["hostNick"] = !host && MeState == "member" ? "Хост Игорь" : "";
            List<object> roster = new List<object>();
            if (!host && MeState == "member")
            {
                Dictionary<string, object> rh = Roster("Хост Игорь", "idle", true, new int[4]);
                rh["detail"] = Det("l02_garbage", "Свалка", "stalker", 100, true);
                roster.Add(rh);
                Dictionary<string, object> rm = Roster(Nick, "idle", true, new int[] { 1, 0, 1, 1 });
                rm["detail"] = Det("l05_bar", "", "", 0.5, false);   // partial: only the place id and hp
                roster.Add(rm);
            }
            me["roster"] = roster; me["report"] = !host && MeState == "member" && HasReport ? Report() : null; me["checking"] = Checking;
            d["me"] = me;
            Dictionary<string, object> u = new Dictionary<string, object>();
            u["state"] = UState; u["text"] = UText; u["frac"] = UFrac; u["zip"] = UZip;
            d["update"] = u;
            return J.Serialize(d);
        }

        // POST /gc/local/team
        public string Post(Dictionary<string, object> a)
        {
            string act = a.ContainsKey("action") ? (string)a["action"] : "";
            string id = a.ContainsKey("id") ? (string)a["id"] : "";
            Posts.Add(act + (id.Length > 0 ? ":" + id : "") + (a.ContainsKey("name") ? ":" + a["name"] : "") + (a.ContainsKey("host") ? ":" + a["host"] : "") + (a.ContainsKey("nick") ? ":" + a["nick"] : ""));
            if (act == "nick") Nick = (string)a["nick"];
            else if (Role == "host")
            {
                if (act == "create") { TeamName = (string)a["name"]; members.Clear(); }
                else if (act == "rename") TeamName = (string)a["name"];
                else if (act == "disband") { TeamName = ""; members.Clear(); }
                else foreach (Dictionary<string, object> m in members)
                {
                    if ((string)m["id"] != id) continue;
                    if (act == "accept") m["state"] = "member";
                    else if (act == "reject" || act == "kick") m["state"] = "rejected";
                }
            }
            else
            {
                if (act == "join") { MeHost = (string)a["host"]; MeState = "searching"; }
                else if (act == "leave") { MeState = "none"; MeHost = ""; }
                else if (act == "check") { Checking = true; }
                else if (act == "update") { UState = "running"; UText = "Скачиваю с хоста…"; UFrac = 0.3; UZip = ""; updReads = 0; }
            }
            return Build();
        }

        static List<object> ListOf(object o)
        {
            List<object> l = new List<object>();
            foreach (object x in (System.Collections.IEnumerable)o) l.Add(x);
            return l;
        }

        void LoadDefs()
        {
            if (achDefsItems != null) return;
            string f = Path.Combine(AppDir, "achievements.json");
            Dictionary<string, object> d = J.DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
            achDefsGroups = ListOf(d["groups"]);
            achDefsItems = ListOf(d["items"]);
        }

        // GET /gc/local/achievements: the real definitions, a made-up progress (every 6th opened, the others part way)
        public string Ach()
        {
            LoadDefs();
            List<object> items = new List<object>();
            Dictionary<string, int> done = new Dictionary<string, int>(), total = new Dictionary<string, int>();
            int n = 0;
            foreach (object o in achDefsItems)
            {
                Dictionary<string, object> it = (Dictionary<string, object>)o;
                string grp = (string)it["group"];
                double goal = Convert.ToDouble(it["goal"], CultureInfo.InvariantCulture);
                bool secret = it.ContainsKey("secret") && it["secret"] is bool && (bool)it["secret"];
                bool un = !AchWasReset && n % 6 == 0;
                double val = AchWasReset ? 0 : (un ? goal : Math.Min(goal, (n * 3) % Math.Max(1, (int)goal)));
                bool hide = secret && !un;
                Dictionary<string, object> r = new Dictionary<string, object>();
                r["id"] = it["id"]; r["group"] = grp;
                r["title"] = hide ? "???" : it["title"]; r["desc"] = hide ? "Секретное достижение" : it["desc"];
                r["secret"] = secret; r["unlocked"] = un; r["when"] = un ? "2026-12-0" + (1 + n % 8) + "T21:00:00Z" : "";
                r["icon"] = hide ? "" : (File.Exists(Path.Combine(AppDir, "ui", "ach", it["id"] + ".png")) ? "ach/" + it["id"] + ".png" : "");
                r["value"] = hide ? 0 : val; r["goal"] = goal;
                items.Add(r);
                int c;
                total[grp] = (total.TryGetValue(grp, out c) ? c : 0) + 1;
                if (un) done[grp] = (done.TryGetValue(grp, out c) ? c : 0) + 1;
                n++;
            }
            List<object> groups = new List<object>();
            foreach (object o in achDefsGroups)
            {
                Dictionary<string, object> g = (Dictionary<string, object>)o;
                string id = (string)g["id"];
                int d, t;
                Dictionary<string, object> r = new Dictionary<string, object>();
                r["id"] = id; r["title"] = g["title"]; r["done"] = done.TryGetValue(id, out d) ? d : 0; r["total"] = total.TryGetValue(id, out t) ? t : 0;
                groups.Add(r);
            }
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["groups"] = groups; res["items"] = items;
            return J.Serialize(res);
        }

        // POST /gc/local/achievements {"action":"reset"}
        public string AchReset()
        {
            Posts.Add("ach-reset");
            if (AchGameRunning) return J.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", "Сначала закрой игру" } });
            AchWasReset = true;
            Dictionary<string, object> d = (Dictionary<string, object>)J.DeserializeObject(Ach());
            d["ok"] = true; d["backup"] = @"D:\GAMES\STALKER_GAMMA\GAMMA Coop\achievements_backup\20261209-211500";
            return J.Serialize(d);
        }
    }

    // what the last call to the daemon brought (immutable: the polling thread swaps it, the window reads it)
    class DaemonState
    {
        public string Raw = "", Why = "";
        public Dictionary<string, object> Data;    // null = offline (Why says why)
        public Dictionary<string, object> Lite;    // for the snapshot: the state without the long conflict lists, + offline, why
        public int Ver;
    }

    // the pages «Команда» [T] and «Достижения» [A]
    public partial class App
    {
        DaemonClient dcl;
        FakeDaemon fakeD;
        volatile DaemonState teamSt, achSt;
        int teamVer, achVer;
        volatile int teamSeen, achSeen;            // Environment.TickCount of the last frame the page was open
        volatile bool teamKick, achKick, teamWatch;
        readonly AutoResetEvent teamWake = new AutoResetEvent(false);
        readonly List<string> simTeamLoads = new List<string>();   // -Simulate: the builds the load flow would have been started with
        bool simNoPoll;                            // the selftest drives the fake daemon by hand: the 2 s poll of the page must not move it on
        string teamLoadedZip = "";

        // ------------------------------------------------------------ small readers of the daemon JSON
        static Dictionary<string, object> TObj(object o) { return o as Dictionary<string, object>; }
        static object TGet(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) ? o : null; }
        static string TStr(Dictionary<string, object> d, string k) { object o = TGet(d, k); return o == null ? "" : o.ToString(); }
        static bool TBool(Dictionary<string, object> d, string k) { object o = TGet(d, k); return o is bool && (bool)o; }
        static double TDbl(Dictionary<string, object> d, string k)
        {
            object o = TGet(d, k);
            try { return o == null ? 0 : Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
        }
        static int TInt(Dictionary<string, object> d, string k) { return (int)TDbl(d, k); }
        static List<object> TArr(object o)
        {
            List<object> l = new List<object>();
            System.Collections.IEnumerable e = o as System.Collections.IEnumerable;
            if (e == null || o is string) return l;
            foreach (object x in e) l.Add(x);
            return l;
        }

        static string StatusText(string s, bool online)
        {
            if (!online) return "не в сети";
            if (s == "mo2") return "в Mod Organizer";
            if (s == "game") return "в игре";
            return "в меню";
        }

        static string FixText(string fix)
        {
            if (fix == "update") return "исправит сборка хоста";
            if (fix == "disable") return "выключи мод";
            if (fix == "rebuild") return "пересохрани сборку";
            return "";
        }

        static string WhenText(string w)
        {
            DateTime t;
            if (!string.IsNullOrEmpty(w) && DateTime.TryParse(w, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return w ?? "";
        }

        static bool IsIPv4(string s)
        {
            string[] p = (s ?? "").Split('.');
            if (p.Length != 4) return false;
            foreach (string x in p)
            {
                int v;
                if (x.Length == 0 || x.Length > 3 || !int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out v) || v > 255) return false;
            }
            return true;
        }

        // ------------------------------------------------------------ the state of the daemon
        static Dictionary<string, object> TeamLite(Dictionary<string, object> d)
        {
            Dictionary<string, object> l = new Dictionary<string, object>(d);
            List<object> ms = new List<object>();
            foreach (object o in TArr(TGet(d, "members")))
            {
                Dictionary<string, object> m = TObj(o);
                if (m == null) continue;
                Dictionary<string, object> c = new Dictionary<string, object>(m);
                c.Remove("conflicts");
                ms.Add(c);
            }
            l["members"] = ms;
            Dictionary<string, object> me = TObj(TGet(d, "me"));
            if (me != null)
            {
                Dictionary<string, object> mc = new Dictionary<string, object>(me);
                Dictionary<string, object> rep = TObj(TGet(me, "report"));
                if (rep != null)
                {
                    Dictionary<string, object> rc = new Dictionary<string, object>(rep);
                    rc.Remove("conflicts");
                    rc["count"] = TArr(TGet(rep, "conflicts")).Count;
                    mc["report"] = rc;
                }
                l["me"] = mc;
            }
            l["offline"] = false; l["why"] = "";
            return l;
        }

        void SetTeamRaw(string raw)
        {
            DaemonState o = teamSt;
            if (o != null && o.Data != null && o.Raw == raw) return;
            Dictionary<string, object> d = null;
            try { d = Js.DeserializeObject(raw) as Dictionary<string, object>; } catch (Exception) { }
            if (d == null) { SetTeamWhy("Лаунчер ответил непонятно"); return; }
            DaemonState s = new DaemonState();
            s.Raw = raw; s.Data = d; s.Lite = TeamLite(d); s.Ver = Interlocked.Increment(ref teamVer);
            teamSt = s;
        }

        void SetTeamWhy(string why)
        {
            DaemonState o = teamSt;
            if (o != null && o.Data == null && o.Why == why) return;
            DaemonState s = new DaemonState();
            s.Why = why; s.Lite = Dict("offline", true, "why", why); s.Ver = Interlocked.Increment(ref teamVer);
            teamSt = s;
        }

        void SetAchRaw(string raw)
        {
            DaemonState o = achSt;
            if (o != null && o.Data != null && o.Raw == raw) return;
            Dictionary<string, object> d = null;
            try { d = Js.DeserializeObject(raw) as Dictionary<string, object>; } catch (Exception) { }
            if (d == null || TGet(d, "items") == null) { SetAchWhy("Лаунчер ответил непонятно"); return; }
            DaemonState s = new DaemonState();
            s.Raw = raw; s.Data = d; s.Ver = Interlocked.Increment(ref achVer);
            achSt = s;
        }

        void SetAchWhy(string why)
        {
            DaemonState o = achSt;
            if (o != null && o.Data == null && o.Why == why) return;
            DaemonState s = new DaemonState();
            s.Why = why; s.Ver = Interlocked.Increment(ref achVer);
            achSt = s;
        }

        // the snapshot: the daemon state as is (+ offline, why), null = nothing asked yet
        Dictionary<string, object> TeamSnap() { DaemonState s = teamSt; return s == null ? null : s.Lite; }

        void TeamPollOnce()
        {
            if (simulate) { SetTeamRaw(FakeD().Team()); return; }
            try { dcl.Root = KnownRoot(); SetTeamRaw(dcl.Call("GET", "/gc/local/team", null)); }
            catch (Exception e) { SetTeamWhy(e.Message); }
        }

        void AchPollOnce()
        {
            if (simulate) { SetAchRaw(FakeD().Ach()); return; }
            try { dcl.Root = KnownRoot(); SetAchRaw(dcl.Call("GET", "/gc/local/achievements", null)); }
            catch (Exception e) { SetAchWhy(e.Message); }
        }

        FakeDaemon FakeD()
        {
            if (fakeD == null)
            {
                fakeD = new FakeDaemon(Environment.GetEnvironmentVariable("GC_SIM_TEAM") == "friend" ? "friend" : "host");
                fakeD.AppDir = appDir;
            }
            return fakeD;
        }

        // HubInit: the polling thread (every 2 s while the team or achievements page is open, every 20 s otherwise for the badge on the home screen)
        void StartTeamWatch()
        {
            if (simulate) { TeamPollOnce(); return; }
            if (teamWatch) return;
            teamWatch = true;
            dcl = new DaemonClient();
            dcl.Starter = DaemonClient.DefaultStart;
            DaemonClient.Log = Log;
            Thread th = new Thread(delegate ()
            {
                DateTime lastTeam = DateTime.MinValue, lastAch = DateTime.MinValue;
                while (true)
                {
                    try
                    {
                        int now = Environment.TickCount;
                        bool tOpen = unchecked(now - teamSeen) < 3000, aOpen = unchecked(now - achSeen) < 3000;
                        double ts = (DateTime.UtcNow - lastTeam).TotalSeconds, asec = (DateTime.UtcNow - lastAch).TotalSeconds;
                        if (teamKick || ts >= (tOpen ? 2 : 20)) { teamKick = false; lastTeam = DateTime.UtcNow; TeamPollOnce(); }
                        if (achKick || (aOpen && asec >= 2)) { achKick = false; lastAch = DateTime.UtcNow; AchPollOnce(); }
                    }
                    catch (Exception e) { Log("Лаунчер (сеть): " + e.Message); }
                    teamWake.WaitOne(400);
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void TeamPollNow() { teamKick = true; teamWake.Set(); }
        void AchKick() { achKick = true; teamWake.Set(); }

        // an action of the team page: the answer is the new state
        void TeamPost(Dictionary<string, object> body, bool quiet)
        {
            if (simulate) { SetTeamRaw(FakeD().Post(body)); return; }
            string js = Js.Serialize(body);
            Thread th = new Thread(delegate ()
            {
                try { dcl.Root = KnownRoot(); SetTeamRaw(dcl.Call("POST", "/gc/local/team", js)); }
                catch (Exception e)
                {
                    Log("Команда: " + e.Message);
                    if (!quiet) SetMsg(e.Message, CBad, 8);
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        // ------------------------------------------------------------ [T] the team page
        List<Dictionary<string, object>> teamRows = new List<Dictionary<string, object>>();   // the list on the page (the members, or the roster of a friend)
        List<List<object>> teamConf = new List<List<object>>();                              // the conflicts of each row
        string teamSelId = "", teamMode = "loading", teamNick = "", teamName = "";
        int teamBuilt = -1, teamBuiltSel = -1;

        void StartTeam() { ShowTeam(); }

        void ShowTeam()
        {
            Page p = NewPage("КОМАНДА");
            p.Kind = "team";
            p.Hot[ConsoleKey.Y] = delegate () { TeamRowAct("accept", "Принял в команду: "); };
            p.Hot[ConsoleKey.N] = delegate () { TeamRowAct("reject", "Отклонил заявку: "); };
            p.Hot[ConsoleKey.Delete] = delegate () { TeamKickMember(); };
            p.Hot[ConsoleKey.R] = delegate () { TeamNameDialog(true); };
            p.Hot[ConsoleKey.X] = delegate () { TeamDisband(); };
            p.Hot[ConsoleKey.D3] = delegate () { TeamRebuild(); };
            p.Hot[ConsoleKey.NumPad3] = delegate () { TeamRebuild(); };
            p.Hot[ConsoleKey.E] = delegate () { TeamNick(); };
            p.Hot[ConsoleKey.W] = delegate () { if (teamMode == "friendLost") RadminKey(); };
            p.Hot[ConsoleKey.U] = delegate () { TeamUpdate(); };
            p.Hot[ConsoleKey.C] = delegate () { if (teamMode == "friendMember") { TeamPost(Dict("action", "check"), false); SetMsg("Проверяю моды заново…", CMuted, 4); TeamPollNow(); } };
            p.Hot[ConsoleKey.L] = delegate () { TeamLeave(); };
            p.OnEnter = delegate (int i)
            {
                if (teamMode == "hostNoTeam") TeamNameDialog(false);
                else if (teamMode == "friendNone") TeamJoinDialog();
            };
            p.Poll = delegate () { if (simulate && !simNoPoll) TeamPollOnce(); };
            p.NextPoll = clock.Elapsed.TotalSeconds + 2;
            p.Tick = delegate ()
            {
                teamSeen = Environment.TickCount;
                DaemonState st = teamSt;
                if (st == null || st.Ver != teamBuilt || p.Sel != teamBuiltSel) BuildTeamPage(p);
                TeamAutoLoad();
            };
            teamBuilt = -1; teamBuiltSel = -1;
            teamRows = new List<Dictionary<string, object>>();   // a new page starts on the member that was selected last (teamSelId)
            BuildTeamPage(p);
            pg = p;
            teamSeen = Environment.TickCount;
            TeamPollNow();
        }

        // (re)fills the page from the daemon state; the selected member stays selected (by id)
        void BuildTeamPage(Page p)
        {
            DaemonState st = teamSt;
            Dictionary<string, object> d = st == null ? null : st.Data;
            string keepId = p.Sel >= 0 && p.Sel < teamRows.Count ? (string)teamRows[p.Sel]["key"] : teamSelId;
            p.Lines.Clear(); p.Cols.Clear(); p.WText.Clear(); p.WCols.Clear();
            p.Items = null; p.Detail = null;
            teamRows = new List<Dictionary<string, object>>(); teamConf = new List<List<object>>();
            string mode = "loading", why = "", role = "", team = "", nick = "", app = "", me_state = "", nickSrc = "";
            List<object> codes = new List<object>();
            Dictionary<string, object> me = null;
            List<object> myConf = new List<object>();
            if (st != null && d == null) { mode = "offline"; why = st.Why; }
            else if (d != null)
            {
                role = TStr(d, "role"); nick = TStr(d, "nick"); app = TStr(d, "app"); team = TStr(d, "team");
                nickSrc = TStr(d, "nickSource"); if (nickSrc != "manual" && nickSrc != "xrrazom" && nickSrc != "windows") nickSrc = "";
                me = TObj(TGet(d, "me")) ?? new Dictionary<string, object>();
                me_state = TStr(me, "state");
                foreach (object c in TArr(TGet(d, "inviteCodes"))) codes.Add(c.ToString());
                if (role == "host")
                {
                    mode = team.Length == 0 ? "hostNoTeam" : "host";
                    if (mode == "host")
                    {
                        List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>(), pend = new List<Dictionary<string, object>>();
                        List<List<object>> cs = new List<List<object>>(), pcs = new List<List<object>>();
                        foreach (object o in TArr(TGet(d, "members")))
                        {
                            Dictionary<string, object> m = TObj(o);
                            string ms = TStr(m, "state");
                            if (m == null || ms == "rejected") continue;
                            bool pending = ms == "pending", online = TBool(m, "online");
                            Dictionary<string, object> r = Dict("key", TStr(m, "id"), "id", TStr(m, "id"), "nick", TStr(m, "nick"), "pending", pending, "isHost", TStr(m, "id") == "host", "online", online,
                                "status", TStr(m, "status"), "statusText", pending ? "ждёт ответа" : StatusText(TStr(m, "status"), online), "app", TStr(m, "app"), "build", Short(TStr(m, "buildId")), "counts", Counts4(TGet(m, "counts")), "detail", TeamDetail(TGet(m, "detail")));
                            List<object> conf = TArr(TGet(m, "conflicts"));
                            if (pending) { pend.Add(r); pcs.Add(conf); } else { rows.Add(r); cs.Add(conf); }
                        }
                        teamRows.AddRange(pend); teamRows.AddRange(rows); teamConf.AddRange(pcs); teamConf.AddRange(cs);
                    }
                }
                else
                {
                    if (me_state == "member") mode = "friendMember";
                    else if (me_state == "searching" || me_state == "pending") mode = "friendWait";
                    else if (me_state == "unreachable" || me_state == "full") mode = "friendLost";
                    else mode = "friendNone";
                    if (mode == "friendMember")
                    {
                        team = TStr(me, "team").Length > 0 ? TStr(me, "team") : team;
                        int k = 0;
                        foreach (object o in TArr(TGet(me, "roster")))
                        {
                            Dictionary<string, object> m = TObj(o);
                            if (m == null) continue;
                            bool online = TBool(m, "online");
                            teamRows.Add(Dict("key", "r" + (k++) + TStr(m, "nick"), "id", "", "nick", TStr(m, "nick"), "pending", false, "isHost", k == 1, "online", online,
                                "status", TStr(m, "status"), "statusText", StatusText(TStr(m, "status"), online), "app", TStr(m, "app"), "build", "", "counts", Counts4(TGet(m, "counts")), "detail", TeamDetail(TGet(m, "detail"))));
                            teamConf.Add(new List<object>());
                        }
                        Dictionary<string, object> rep = TObj(TGet(me, "report"));
                        if (rep != null) myConf = TArr(TGet(rep, "conflicts"));
                    }
                }
            }
            int sel = 0;
            for (int i = 0; i < teamRows.Count; i++) if ((string)teamRows[i]["key"] == keepId) sel = i;
            if (teamRows.Count > 0) { p.Sel = Math.Max(0, Math.Min(sel, teamRows.Count - 1)); teamSelId = (string)teamRows[p.Sel]["key"]; }
            else p.Sel = 0;
            teamMode = mode; teamNick = nick; teamName = team;
            teamBuilt = st == null ? -1 : st.Ver; teamBuiltSel = p.Sel;
            Dictionary<string, object> selRow = teamRows.Count > 0 ? teamRows[p.Sel] : null;

            // the conflicts shown: the selected member's (host) or my own (friend)
            List<object> shown = mode == "friendMember" ? myConf : (mode == "host" && selRow != null && !(bool)selRow["pending"] ? teamConf[p.Sel] : new List<object>());
            List<object> confUi = new List<object>();
            foreach (object o in shown)
            {
                Dictionary<string, object> c = TObj(o);
                if (c == null) continue;
                if (confUi.Count >= 300) break;
                confUi.Add(Dict("sev", Math.Max(1, Math.Min(4, TInt(c, "sev"))), "mod", TStr(c, "mod"), "kind", TStr(c, "kind"), "files", TInt(c, "files"), "example", TStr(c, "example"), "fix", TStr(c, "fix"), "fixText", FixText(TStr(c, "fix"))));
            }
            bool selHost = selRow != null && (bool)selRow["isHost"] && mode == "host";
            bool selPend = selRow != null && (bool)selRow["pending"];
            bool selMember = mode == "host" && selRow != null && !selHost && !selPend;
            Dictionary<string, object> upd = TObj(d == null ? null : TGet(d, "update")) ?? new Dictionary<string, object>();
            bool checking = me != null && TBool(me, "checking");
            string primary = "";
            string keys;
            switch (mode)
            {
                case "hostNoTeam": primary = "Enter"; keys = "[Enter] Создать команду   [E] Изменить ник   [Esc] Назад"; break;
                case "host":
                    keys = "[↑↓] Выбор   " + (selPend ? "[Y] Принять   [N] Отклонить   " : "") + (selMember ? "[Del] Исключить   " : "") + (selHost ? "[3] Пересохранить сборку   " : "") + "[R] Переименовать   [X] Распустить   [E] Изменить ник   [Esc] Назад";
                    if (selPend) primary = "Y"; else if (selHost) primary = "3";
                    break;
                case "friendNone": primary = "Enter"; keys = "[Enter] Вступить в команду   [E] Изменить ник   [Esc] Назад"; break;
                case "friendWait": keys = "[L] Выйти   [E] Изменить ник   [Esc] Назад"; break;
                case "friendLost": keys = "[W] Radmin VPN   [L] Выйти   [E] Изменить ник   [Esc] Назад"; break;
                case "friendMember": primary = "U"; keys = "[↑↓] Выбор   [U] Обновиться с хоста   [C] Проверить снова   [L] Выйти из команды   [E] Изменить ник   [Esc] Назад"; break;
                default: keys = "[Esc] Назад"; break;
            }
            p.Keys = keys;

            // the lines and the list (the console shows them; the window draws its own page from Data)
            string rej = me_state == "rejected" ? "Хост отклонил заявку" : (me_state == "noteam" ? "У хоста нет команды — попроси его создать" : "Ты пока не в команде. Введи код приглашения — Radmin-адрес хоста.");
            if (mode == "loading") LW(p, "Подключаюсь к лаунчеру…", CMuted);
            else if (mode == "offline") LW(p, why, CWarn);
            else if (mode == "hostNoTeam") { LW(p, "Команды пока нет", CText); LW(p, "Создай команду — друзья смогут вступить по коду приглашения.", CMuted); }
            else if (mode == "host") { LW(p, "Команда «" + team + "» · код приглашения: " + (codes.Count > 0 ? codes[0].ToString() : "—"), CText); LW(p, "Друзья вводят этот код у себя в «Команде». Нужен Radmin VPN.", CMuted); }
            else if (mode == "friendNone") LW(p, rej, me_state == "rejected" ? CWarn : CText);
            else if (mode == "friendWait") LW(p, "Ждём, пока хост примет заявку…", CWarn);
            else if (mode == "friendLost") LW(p, "Хост недоступен — проверь, что у обоих запущен Radmin VPN.", CWarn);
            else
            {
                LW(p, "Команда «" + team + "»" + (TStr(me, "hostNick").Length > 0 ? " · хост " + TStr(me, "hostNick") : ""), CText);
                if (TStr(upd, "state") == "running") LW(p, "Обновляюсь с хоста: " + TStr(upd, "text") + " " + (int)(TDbl(upd, "frac") * 100) + "%", CWarn);
                else if (TStr(upd, "state") == "error") LW(p, "Обновление не вышло: " + TStr(upd, "text"), CBad);
                else if (checking) LW(p, "Проверяю моды…", CMuted);
                else if (TGet(me, "report") == null) LW(p, "Моды ещё не проверены", CMuted);
                else LW(p, myConf.Count == 0 ? "Твои моды совпадают со сборкой хоста ✓" : "Отличий от сборки хоста: " + myConf.Count, myConf.Count == 0 ? COk : CWarn);
            }
            if (mode != "loading" && mode != "offline") L(p, "Твой ник: " + nick + "   [E] изменить", CMuted);
            if (teamRows.Count > 0)
            {
                p.Items = new List<string>();
                foreach (Dictionary<string, object> r in teamRows)
                {
                    int[] c = (int[])r["counts"];
                    int tot = c[0] + c[1] + c[2] + c[3];
                    string tail = tot > 0 ? " · конфликтов " + tot + (c[0] > 0 ? " (критичных " + c[0] + ")" : "") : ((bool)r["online"] && !(bool)r["pending"] ? " · совпадает ✓" : "");
                    p.Items.Add(((bool)r["pending"] ? "? " : ((bool)r["online"] ? "● " : "○ ")) + (string)r["nick"] + " — " + (string)r["statusText"] + (((string)r["app"]).Length > 0 ? " · " + (string)r["app"] : "") + tail);
                }
                List<string> conflLines = new List<string>();
                foreach (object o in confUi)
                {
                    Dictionary<string, object> c = (Dictionary<string, object>)o;
                    conflLines.Add((int)c["sev"] + " · " + (string)c["mod"] + " — " + (string)c["kind"] + ((int)c["files"] > 0 ? " (" + (int)c["files"] + ")" : ""));
                }
                p.Detail = delegate (int i) { return conflLines.Count > 5 ? conflLines.GetRange(0, 5) : conflLines; };
            }

            Dictionary<string, object> meUi = Dict("state", me_state, "host", me == null ? "" : TStr(me, "host"), "hostNick", me == null ? "" : TStr(me, "hostNick"), "team", me == null ? "" : TStr(me, "team"), "checking", checking,
                "checked", me != null && TGet(me, "report") != null ? TStr(TObj(TGet(me, "report")), "checked") : "", "error", me != null && TGet(me, "report") != null ? TStr(TObj(TGet(me, "report")), "error") : "", "reported", me != null && TGet(me, "report") != null);
            p.Data = Dict("mode", mode, "why", why, "role", role, "nick", nick, "nickSource", nickSrc, "app", app, "team", team, "codes", codes, "members", new List<object>(teamRows.ToArray()), "sel", p.Sel,
                "conflicts", confUi, "conflictTotal", shown.Count, "owner", mode == "friendMember" ? nick : (selRow == null ? "" : (string)selRow["nick"]), "ownerHost", selHost,
                "me", meUi, "update", Dict("state", TStr(upd, "state"), "text", TStr(upd, "text"), "frac", TDbl(upd, "frac")), "primary", primary, "canRebuild", selHost);
        }

        static string Short(string id) { return id.Length > 8 ? id.Substring(0, 8) : id; }

        static string Bits(bool[] b)
        {
            StringBuilder sb = new StringBuilder();
            foreach (bool x in b) sb.Append(x ? '1' : '0');
            return sb.ToString();
        }

        static int[] Counts4(object o)
        {
            int[] c = new int[4];
            List<object> l = TArr(o);
            for (int i = 0; i < 4 && i < l.Count; i++) { try { c[i] = Convert.ToInt32(l[i], CultureInfo.InvariantCulture); } catch (Exception) { } }
            return c;
        }

        Dictionary<string, object> TeamSel()
        {
            Page p = pg;
            return p != null && p.Kind == "team" && p.Sel >= 0 && p.Sel < teamRows.Count ? teamRows[p.Sel] : null;
        }

        // [Y] / [N] on a member who waits
        void TeamRowAct(string act, string said)
        {
            Dictionary<string, object> r = TeamSel();
            if (teamMode != "host" || r == null || !(bool)r["pending"]) return;
            TeamPost(Dict("action", act, "id", (string)r["id"]), false);
            SetMsg(said + (string)r["nick"], COk, 5);
            TeamPollNow();
        }

        void TeamKickMember()
        {
            Dictionary<string, object> r = TeamSel();
            if (teamMode != "host" || r == null || (bool)r["pending"] || (bool)r["isHost"]) return;
            string id = (string)r["id"], nick = (string)r["nick"];
            ShowConfirm("ИСКЛЮЧИТЬ ИЗ КОМАНДЫ", "Исключить «" + nick + "» из команды? Ему придётся снова подать заявку.", "Исключить", "team", delegate ()
            {
                TeamPost(Dict("action", "kick", "id", id), false);
                SetMsg("Исключил из команды: " + nick, COk, 5);
                ShowTeam(); TeamPollNow();
            }, delegate () { ShowTeam(); });
        }


        void TeamDisband()
        {
            if (teamMode != "host") return;
            ShowConfirm("РАСПУСТИТЬ КОМАНДУ", "Распустить команду «" + teamName + "»? Список участников пропадёт, друзьям придётся вступать заново.", "Распустить", "team", delegate ()
            {
                TeamPost(Dict("action", "disband"), false);
                SetMsg("Команда распущена", COk, 5);
                ShowTeam(); TeamPollNow();
            }, delegate () { ShowTeam(); });
        }

        void TeamRebuild()
        {
            if (teamMode == "host" && TeamSel() != null && (bool)TeamSel()["isHost"]) HubEnter(2);
        }

        void TeamLeave()
        {
            if (teamMode == "friendWait" || teamMode == "friendLost")
            {
                TeamPost(Dict("action", "leave"), false); SetMsg("Вышел из команды", COk, 4); TeamPollNow();
            }
            else if (teamMode == "friendMember")
                ShowConfirm("ВЫЙТИ ИЗ КОМАНДЫ", "Выйти из команды «" + teamName + "»? Хост перестанет видеть твои моды, вступить снова можно в любой момент.", "Выйти", "team", delegate ()
                {
                    TeamPost(Dict("action", "leave"), false);
                    SetMsg("Вышел из команды", COk, 4);
                    ShowTeam(); TeamPollNow();
                }, delegate () { ShowTeam(); });
        }

        void TeamUpdate()
        {
            if (teamMode != "friendMember") return;
            teamLoadedZip = "";
            TeamPost(Dict("action", "update"), false);
            SetMsg("Скачиваю сборку с хоста…", CMuted, 5);
            TeamPollNow();
        }

        // the build came from the host: the same flow as a build file from the launcher (what changes -> apply)
        void TeamAutoLoad()
        {
            DaemonState st = teamSt;
            Dictionary<string, object> u = st != null && st.Data != null ? TObj(TGet(st.Data, "update")) : null;
            if (u == null || TStr(u, "state") != "done") { if (u != null && TStr(u, "state") == "running") teamLoadedZip = ""; return; }
            string zip = TStr(u, "zip");
            if (zip.Length == 0 || zip == teamLoadedZip) return;
            teamLoadedZip = zip;
            Log("Команда: сборка с хоста скачана — " + zip);
            if (simulate) { simTeamLoads.Add(zip); SetMsg("Сборка с хоста скачана — открываю обновление", COk, 5); return; }
            string r = KnownRoot();
            if (r == null || !File.Exists(zip)) { SetMsg("Сборка скачалась, но я не вижу файл: " + zip, CWarn, 8); return; }
            SetMsg("Сборка с хоста скачана — открываю обновление", COk, 5);
            StartLoad(zip, r);
        }

        // the dialogs
        void TeamNameDialog(bool rename)
        {
            if (teamMode != (rename ? "host" : "hostNoTeam")) return;
            string def = rename ? teamName : (teamNick.Length > 0 ? teamNick : DefaultNick()) + "'s team";
            if (def.Length > 32) def = def.Substring(0, 32).Trim();
            OpenEdit("НАЗВАНИЕ КОМАНДЫ", "Так команду увидят друзья. От 1 до 32 символов.", def, delegate (string t)
            {
                string c = CleanNick(t);
                if (c.Length == 0) { SetMsg("Название не может быть пустым", CWarn, 5); return false; }
                if (c.Length > 32) { SetMsg("Название длиннее 32 символов (сейчас " + c.Length + ")", CWarn, 5); return false; }
                TeamPost(Dict("action", rename ? "rename" : "create", "name", c), false);
                SetMsg(rename ? "Команда переименована: " + c : "Команда создана: " + c, COk, 5);
                TeamPollNow();
                return true;
            }, "Название: ", "");
        }

        void TeamJoinDialog()
        {
            if (teamMode != "friendNone") return;
            OpenEdit("КОД ПРИГЛАШЕНИЯ", "IP хоста в Radmin VPN, например 26.9.56.189. Хост видит его у себя на странице «Команда».", "", delegate (string t)
            {
                if (!IsIPv4(t)) { SetMsg("Код — это IP-адрес из четырёх чисел, например 26.9.56.189", CWarn, 5); return false; }
                TeamPost(Dict("action", "join", "host", t), false);
                SetMsg("Отправляю заявку хосту " + t, COk, 5);
                TeamPollNow();
                return true;
            }, "IP хоста: ", "");
        }

        void TeamNick()
        {
            if (teamMode == "loading" || teamMode == "offline") return;
            string r = MediaRoot();
            if (r == null) { SetMsg("Сначала установи игру — ник хранится в её папке", CWarn, 5); return; }
            EditNick(r, delegate (string clean)
            {
                TeamPost(Dict("action", "nick", "nick", clean), true);
                ShowTeam();
            });
        }

        // a yes / no page: Enter does it, Esc goes back
        void ShowConfirm(string title, string text, string yes, string nav, Action act, Action back)
        {
            Page p = NewPage(title);
            p.Kind = "confirm";
            LW(p, text, CText);
            p.Data = Dict("nav", nav, "yes", yes, "text", text);
            p.Keys = "[Enter] " + yes + "   [Esc] Отмена";
            p.OnEnter = delegate (int i) { act(); };
            p.OnEsc = back;
            pg = p;
        }

        // ------------------------------------------------------------ [A] the achievements page
        List<Dictionary<string, object>> achRows = new List<Dictionary<string, object>>();
        int achBuilt = -1;

        void StartAch() { ShowAch(); }

        void ShowAch()
        {
            Page p = NewPage("ДОСТИЖЕНИЯ");
            p.Kind = "achievements";
            p.Hot[ConsoleKey.Delete] = delegate ()
            {
                DaemonState s = achSt;
                if (s == null || s.Data == null) return;
                ShowConfirm("СБРОСИТЬ ПРОГРЕСС", "Удалить весь прогресс достижений? Открытые достижения и статистика обнулятся. Копия сохранится в GAMMA Coop\\achievements_backup.", "Удалить", "achievements", AchResetAct, delegate () { ShowAch(); });
            };
            p.Poll = delegate () { if (simulate && !simNoPoll) AchPollOnce(); };
            p.NextPoll = clock.Elapsed.TotalSeconds + 2;
            p.Tick = delegate ()
            {
                achSeen = Environment.TickCount;
                DaemonState st = achSt;
                if (st == null || st.Ver != achBuilt) BuildAchPage(p);
            };
            achBuilt = -1;
            if (simulate) AchPollOnce();
            BuildAchPage(p);
            pg = p;
            achSeen = Environment.TickCount;
            if (!simulate) AchKick();
        }

        void BuildAchPage(Page p)
        {
            DaemonState st = achSt;
            Dictionary<string, object> d = st == null ? null : st.Data;
            p.Lines.Clear(); p.Cols.Clear(); p.WText.Clear(); p.WCols.Clear();
            p.Items = null; achRows = new List<Dictionary<string, object>>();
            achBuilt = st == null ? -1 : st.Ver;
            List<object> groups = new List<object>(), items = new List<object>(), groupRaw = new List<object>();
            int done = 0, secDone = 0, secTotal = 0;
            Dictionary<string, int> gDone = new Dictionary<string, int>(), gTotal = new Dictionary<string, int>();
            bool offline = st != null && d == null;
            if (d != null)
            {
                Dictionary<string, string> gt = new Dictionary<string, string>();
                foreach (object o in TArr(TGet(d, "groups")))
                {
                    Dictionary<string, object> g = TObj(o);
                    if (g == null) continue;
                    gt[TStr(g, "id")] = TStr(g, "title");
                    groupRaw.Add(g);
                }
                p.Items = new List<string>();
                foreach (object o in TArr(TGet(d, "items")))
                {
                    Dictionary<string, object> it = TObj(o);
                    if (it == null) continue;
                    bool un = TBool(it, "unlocked"), secret = TBool(it, "secret"), hide = secret && !un;
                    string title = hide ? "???" : TStr(it, "title"), desc = hide ? "" : TStr(it, "desc");
                    double val = TDbl(it, "value"), goal = TDbl(it, "goal");
                    if (un) done++;
                    if (secret) { secTotal++; if (un) secDone++; }
                    else { int c; string gk = TStr(it, "group"); gTotal[gk] = (gTotal.TryGetValue(gk, out c) ? c : 0) + 1; if (un) gDone[gk] = (gDone.TryGetValue(gk, out c) ? c : 0) + 1; }
                    Dictionary<string, object> r = Dict("id", TStr(it, "id"), "group", TStr(it, "group"), "title", title, "desc", desc, "secret", secret, "unlocked", un, "when", un ? WhenText(TStr(it, "when")) : "", "value", val, "goal", goal, "icon", AchIconFull(it, hide, TStr(it, "group"), Path.Combine(appDir, "ui")));
                    items.Add(r);
                    string gn; if (!gt.TryGetValue(TStr(it, "group"), out gn)) gn = TStr(it, "group");
                    p.Items.Add((un ? "✓ " : "· ") + gn + ": " + title + (goal > 1 ? " — " + (long)val + "/" + (long)goal : ""));
                }
            }
            foreach (object o in groupRaw)   // only the groups that have a non-secret item, counted without the secret ones (they have their own section)
            {
                Dictionary<string, object> g = (Dictionary<string, object>)o;
                string gk = TStr(g, "id"); int tot, dn;
                if (!gTotal.TryGetValue(gk, out tot)) continue;
                gDone.TryGetValue(gk, out dn);
                groups.Add(Dict("id", gk, "title", TStr(g, "title"), "done", dn, "total", tot));
            }
            if (st == null) LW(p, "Подключаюсь к лаунчеру…", CMuted);
            else if (offline) LW(p, st.Why, CWarn);
            else LW(p, "Открыто " + done + " из " + items.Count, CText);
            if (p.Items != null && p.Items.Count == 0) p.Items = null;
            p.Keys = offline || d == null ? "[Esc] Назад" : "[↑↓] Выбор   [Del] Сбросить прогресс   [Esc] Назад";
            if (p.Items != null && p.Sel >= p.Items.Count) p.Sel = p.Items.Count - 1;
            p.Data = Dict("mode", st == null ? "loading" : (offline ? "offline" : "ok"), "why", st == null ? "" : st.Why, "groups", groups, "items", items, "done", done, "total", items.Count, "secret", Dict("done", secDone, "total", secTotal));
        }

        void AchResetAct()
        {
            if (simulate) { AchApplyReset(FakeD().AchReset()); ShowAch(); return; }
            ShowAch();
            Thread th = new Thread(delegate ()
            {
                try { dcl.Root = KnownRoot(); AchApplyReset(dcl.Call("POST", "/gc/local/achievements", "{\"action\":\"reset\"}")); }
                catch (Exception e) { SetMsg(e.Message, CBad, 8); }
            });
            th.IsBackground = true;
            th.Start();
        }

        // {"ok":true,"backup":...,+ the fresh state} or {"ok":false,"error":...}
        void AchApplyReset(string raw)
        {
            Dictionary<string, object> d = null;
            try { d = Js.DeserializeObject(raw) as Dictionary<string, object>; } catch (Exception) { }
            if (d == null) { SetMsg("Лаунчер ответил непонятно", CBad, 8); return; }
            if (TBool(d, "ok"))
            {
                SetAchRaw(raw);
                Log("Достижения: прогресс сброшен, копия " + TStr(d, "backup"));
                SetMsg("Прогресс сброшен, копия: " + TStr(d, "backup"), COk, 10);
            }
            else SetMsg(TStr(d, "error").Length > 0 ? TStr(d, "error") : "Не получилось сбросить прогресс", CBad, 8);
            if (!simulate) AchKick();
        }

        // ------------------------------------------------------------ selftest
        // the pages through the keys, in a fake game folder (the daemon is the in-memory fake: nothing is sent anywhere)
        string RunTeamSim()
        {
            string teamOk = "no", achOk = "no";
            string old = simMediaRoot;
            FakeDaemon oldFake = fakeD;
            DaemonState oldT = teamSt, oldA = achSt;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_team_" + Guid.NewGuid().ToString("N"));
            string step = "start";
            simNoPoll = true;
            try
            {
                MakeTree(Path.Combine(tmp, "game"));
                simMediaRoot = Path.Combine(tmp, "game");
                simTeamLoads.Clear(); simRadminActions.Clear(); simOpened.Clear();
                screen = 3; pg = null; msg = null;
                fakeD = new FakeDaemon("host"); fakeD.AppDir = appDir;
                teamSt = null; TeamPollOnce();

                // host: the member who waits is on top, accept him
                step = "host page";
                HubKey(Key(ConsoleKey.T, 't')); ViewCheck("hub: [T] page host");
                Dictionary<string, object> dt = pg == null ? null : pg.Data;
                bool h1 = pg != null && pg.Kind == "team" && dt != null && (string)dt["mode"] == "host" && pg.Items != null && pg.Items.Count == 3 && pg.Items[0].StartsWith("? Новичок") && pg.Keys.Contains("[Y] Принять") && pg.Keys.Contains("[N] Отклонить") && !pg.Keys.Contains("[Del]");
                Dictionary<string, object> ts = TeamSnap();
                bool h2 = ts != null && !(bool)ts["offline"] && (string)ts["role"] == "host" && ((List<object>)ts["members"]).Count == 3 && !((Dictionary<string, object>)((List<object>)ts["members"])[1]).ContainsKey("conflicts");
                step = "accept";
                HubKey(Key(ConsoleKey.Y, 'y')); PumpHub(); ViewCheck("hub: [T] page accepted");
                bool h3 = FakeD().Posts.Count == 1 && FakeD().Posts[0] == "accept:m2" && pg.Items.Count == 3 && !pg.Items[2].StartsWith("?") && pg.Items[2].Contains("Новичок") && msg != null && msg.Contains("Новичок");
                step = "conflicts";
                int bi = -1;
                for (int i = 0; i < pg.Items.Count; i++) if (pg.Items[i].Contains("Бродяга")) bi = i;
                while (pg.Sel < bi) HubKey(Key(ConsoleKey.DownArrow, '\0'));
                while (pg.Sel > bi && bi >= 0) HubKey(Key(ConsoleKey.UpArrow, (char)0));
                PumpHub(); ViewCheck("hub: [T] page member");
                dt = pg.Data;
                bool h4 = bi >= 0 && ((List<object>)dt["conflicts"]).Count == 5 && (int)((Dictionary<string, object>)((List<object>)dt["conflicts"])[0])["sev"] == 1 && pg.Keys.Contains("[Del] Исключить") && pg.Detail != null && pg.Detail(pg.Sel).Count == 5
                    && (string)((Dictionary<string, object>)((List<object>)dt["conflicts"])[1])["fixText"] == "выключи мод";
                step = "kick";
                HubKey(Key(ConsoleKey.Delete, '\0')); ViewCheck("hub: [T] confirm kick");
                bool h5 = pg != null && pg.Kind == "confirm" && pg.Keys.Contains("[Enter] Исключить");
                HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool h6 = pg != null && pg.Kind == "team" && pg.Items.Count == 2 && FakeD().Posts[1] == "kick:m1";
                step = "rebuild";
                while (pg.Sel > 0) HubKey(Key(ConsoleKey.UpArrow, '\0'));
                PumpHub();
                bool h7 = pg.Keys.Contains("[3] Пересохранить сборку") && ((List<object>)pg.Data["conflicts"]).Count == 1 && (string)((Dictionary<string, object>)((List<object>)pg.Data["conflicts"])[0])["fix"] == "rebuild";
                step = "rename";
                HubKey(Key(ConsoleKey.R, 'r'));
                bool h8 = hEdit && hEditTitle == "НАЗВАНИЕ КОМАНДЫ" && ed.Text == "Инвиктус";
                ed.Replace("Зона"); lastCharT = -1; HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool h9 = !hEdit && FakeD().Posts[2] == "rename:Зона" && (string)TeamSnap()["team"] == "Зона";
                step = "disband";
                HubKey(Key(ConsoleKey.X, 'x')); ViewCheck("hub: [T] confirm disband");
                bool h10 = pg.Kind == "confirm" && pg.Keys.Contains("Распустить");
                HubKey(Key(ConsoleKey.Escape, (char)27));
                bool h11 = pg != null && pg.Kind == "team";
                HubKey(Key(ConsoleKey.X, 'x')); HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub(); ViewCheck("hub: [T] page no team");
                bool h12 = pg.Kind == "team" && (string)pg.Data["mode"] == "hostNoTeam" && pg.Keys.Contains("[Enter] Создать команду") && pg.Items == null;
                step = "create";
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool h13 = hEdit && hEditTitle == "НАЗВАНИЕ КОМАНДЫ" && ed.Text == "Сталкер Один's team";
                ed.Replace(new string('x', 33)); lastCharT = -1; HubKey(Key(ConsoleKey.Enter, '\r'));
                bool h14 = hEdit && msg != null && msg.Contains("32");
                ed.Replace("Новая команда"); lastCharT = -1; HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool h15 = !hEdit && (string)pg.Data["mode"] == "host" && pg.Items.Count == 1 && ((List<object>)pg.Data["codes"]).Count == 2 && (string)((List<object>)pg.Data["codes"])[0] == "26.10.20.30";
                step = "nick";
                HubKey(Key(ConsoleKey.E, 'e'));
                bool h16 = hEdit && hEditTitle == "НИК ДЛЯ КОМАНДЫ";
                ed.Replace("Снайпер"); lastCharT = -1; HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool h17 = !hEdit && pg != null && pg.Kind == "team" && ReadNick(simMediaRoot) == "Снайпер" && FakeD().Nick == "Снайпер" && (string)pg.Data["nick"] == "Снайпер";
                HubKey(Key(ConsoleKey.Escape, (char)27));
                bool hostOk = h1 && h2 && h3 && h4 && h5 && h6 && h7 && h8 && h9 && h10 && h11 && h12 && h13 && h14 && h15 && h16 && h17 && pg == null;

                // a friend: no team -> the code -> waiting -> member (the check, the conflicts) -> update -> leave
                step = "friend";
                fakeD = new FakeDaemon("friend"); fakeD.AppDir = appDir; teamSt = null; TeamPollOnce();
                HubKey(Key(ConsoleKey.T, 't')); ViewCheck("hub: [T] page friend");
                bool f1 = pg.Kind == "team" && (string)pg.Data["mode"] == "friendNone" && pg.Keys.Contains("[Enter] Вступить в команду") && pg.Items == null;
                HubKey(Key(ConsoleKey.Enter, '\r'));
                bool f2 = hEdit && hEditTitle == "КОД ПРИГЛАШЕНИЯ";
                ed.Replace("26.9.56"); lastCharT = -1; HubKey(Key(ConsoleKey.Enter, '\r'));
                bool f3 = hEdit && msg != null && msg.Contains("IP");
                ed.Replace("26.9.56.189"); lastCharT = -1; HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub(); ViewCheck("hub: [T] page waiting");
                bool f4 = !hEdit && (string)pg.Data["mode"] == "friendWait" && FakeD().Posts[0] == "join:26.9.56.189" && pg.Keys.Contains("[L] Выйти");
                TeamPollOnce(); PumpHub();
                bool f5 = (string)pg.Data["mode"] == "friendWait";
                TeamPollOnce(); PumpHub(); ViewCheck("hub: [T] page checking");
                bool f6 = (string)pg.Data["mode"] == "friendMember" && (bool)((Dictionary<string, object>)pg.Data["me"])["checking"] && pg.Items != null && pg.Items.Count == 2 && pg.Items[0].StartsWith("● Хост Игорь");
                TeamPollOnce(); PumpHub(); ViewCheck("hub: [T] page friend member");
                bool f7 = !(bool)((Dictionary<string, object>)pg.Data["me"])["checking"] && ((List<object>)pg.Data["conflicts"]).Count == 3 && pg.Keys.Contains("[U] Обновиться с хоста") && pg.Keys.Contains("[C] Проверить снова");
                HubKey(Key(ConsoleKey.C, 'c'));
                bool f8 = FakeD().Posts[FakeD().Posts.Count - 1] == "check";
                TeamPollOnce(); PumpHub();
                HubKey(Key(ConsoleKey.U, 'u')); PumpHub();
                bool f9 = FakeD().Posts[FakeD().Posts.Count - 1] == "update" && ((Dictionary<string, object>)pg.Data["update"]).ContainsKey("state") && (string)((Dictionary<string, object>)pg.Data["update"])["state"] == "running" && simTeamLoads.Count == 0;
                TeamPollOnce(); PumpHub(); TeamPollOnce(); PumpHub();
                bool f10 = simTeamLoads.Count == 1 && simTeamLoads[0].EndsWith("GAMMA_Coop_light_sim.zip");
                PumpHub();
                bool f11 = simTeamLoads.Count == 1;   // the same build is not loaded twice
                HubKey(Key(ConsoleKey.L, 'l')); ViewCheck("hub: [T] confirm leave");
                bool f12 = pg.Kind == "confirm" && pg.Keys.Contains("[Enter] Выйти");
                HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool f13 = pg.Kind == "team" && (string)pg.Data["mode"] == "friendNone" && FakeD().Posts[FakeD().Posts.Count - 1] == "leave";
                // the host does not answer / is full: the Radmin hint and [W]
                FakeD().MeState = "unreachable"; TeamPollOnce(); PumpHub(); ViewCheck("hub: [T] page unreachable");
                bool f14 = (string)pg.Data["mode"] == "friendLost" && pg.Keys.Contains("[W] Radmin VPN");
                HubKey(Key(ConsoleKey.W, 'w'));
                bool f15 = simRadminActions.Count == 1;
                FakeD().MeState = "rejected"; TeamPollOnce(); PumpHub();
                bool f16 = (string)pg.Data["mode"] == "friendNone" && pg.Lines.Count > 0 && pg.Lines[0].Contains("отклонил");
                // the launcher does not answer: the offline page and the snapshot
                SetTeamWhy("Лаунчер не отвечает — тест"); PumpHub(); ViewCheck("hub: [T] page offline");
                Dictionary<string, object> off = TeamSnap();
                bool f17 = (string)pg.Data["mode"] == "offline" && off != null && (bool)off["offline"] && ((string)off["why"]).StartsWith("Лаунчер не отвечает") && pg.Lines[0].StartsWith("Лаунчер не отвечает");
                HubKey(Key(ConsoleKey.Escape, (char)27));
                bool friendOk = f1 && f2 && f3 && f4 && f5 && f6 && f7 && f8 && f9 && f10 && f11 && f12 && f13 && f14 && f15 && f16 && f17 && pg == null;
                teamOk = (hostOk && friendOk).ToString();
                if (teamOk != "True") teamOk = "False h=" + hostOk + " f=" + friendOk + " " + (hostOk ? "" : "h1-17:" + Bits(new bool[] { h1, h2, h3, h4, h5, h6, h7, h8, h9, h10, h11, h12, h13, h14, h15, h16, h17 })) + (friendOk ? "" : " f1-17:" + Bits(new bool[] { f1, f2, f3, f4, f5, f6, f7, f8, f9, f10, f11, f12, f13, f14, f15, f16, f17 }));

                // achievements
                step = "ach";
                fakeD = new FakeDaemon("host"); fakeD.AppDir = appDir; achSt = null; msg = null;
                HubKey(Key(ConsoleKey.A, 'a')); ViewCheck("hub: [A] page");
                Dictionary<string, object> ad = pg == null ? null : pg.Data;
                bool a1 = pg != null && pg.Kind == "achievements" && ad != null && ((List<object>)ad["groups"]).Count == AchDefCount("groupsShown") && ((List<object>)ad["items"]).Count == AchDefCount("items") && pg.Items != null && pg.Items.Count == AchDefCount("items") && (int)ad["done"] > 0;
                bool a2 = a1 && (pg.Items[0].StartsWith("✓ ") || pg.Items[0].StartsWith("· ")) && pg.Lines[0] == "Открыто " + (int)ad["done"] + " из " + AchDefCount("items");
                bool secretOk = false;
                foreach (object o in (List<object>)ad["items"]) { Dictionary<string, object> it = (Dictionary<string, object>)o; if ((bool)it["secret"] && !(bool)it["unlocked"]) secretOk = (string)it["title"] == "???" && (string)it["desc"] == "" && (string)it["icon"] == ""; }
                Dictionary<string, object> sc = ad["secret"] as Dictionary<string, object>;
                secretOk = secretOk && sc != null && (int)sc["total"] > 0 && (int)sc["total"] == CountSecret((List<object>)ad["items"]);
                step = "ach reset";
                HubKey(Key(ConsoleKey.Delete, '\0')); ViewCheck("hub: [A] confirm");
                bool a3 = pg.Kind == "confirm" && pg.Keys.Contains("[Enter] Удалить") && pg.Keys.Contains("[Esc] Отмена") && pg.WText[0].Contains("achievements_backup");
                FakeD().AchGameRunning = true;
                HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool a4 = msg == "Сначала закрой игру" && pg.Kind == "achievements" && (int)pg.Data["done"] > 0;
                FakeD().AchGameRunning = false;
                HubKey(Key(ConsoleKey.Delete, '\0')); HubKey(Key(ConsoleKey.Enter, '\r')); PumpHub();
                bool a5 = msg != null && msg.StartsWith("Прогресс сброшен, копия: ") && msg.Contains("achievements_backup") && (int)pg.Data["done"] == 0 && ((List<object>)pg.Data["items"]).Count == AchDefCount("items");
                HubKey(Key(ConsoleKey.Delete, '\0')); HubKey(Key(ConsoleKey.Escape, (char)27));
                bool a6 = pg.Kind == "achievements";
                SetAchWhy("Лаунчер не отвечает — тест"); PumpHub(); ViewCheck("hub: [A] page offline");
                bool a7 = (string)pg.Data["mode"] == "offline" && pg.Keys == "[Esc] Назад";
                HubKey(Key(ConsoleKey.Escape, (char)27));
                achOk = (a1 && a2 && secretOk && a3 && a4 && a5 && a6 && a7 && pg == null).ToString();
            }
            catch (Exception ex) { teamOk = achOk = "ошибка (" + step + ") " + ex.Message; }
            finally
            {
                simMediaRoot = old; fakeD = oldFake; teamSt = oldT; achSt = oldA; hEdit = false; simNoPoll = false;
                screen = 3; pg = null; msg = null;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
            return "\"hubTeam\":\"" + Esc(teamOk) + "\",\"hubAchievements\":\"" + Esc(achOk) + "\"";
        }

        // how many groups / items achievements.json has now (the selftests and the view check compare the pages with it; it grows when achievements are added)
        static int CountSecret(List<object> items) { int n = 0; foreach (object o in items) if ((bool)((Dictionary<string, object>)o)["secret"]) n++; return n; }

        int AchDefCount(string key)
        {
            try
            {
                Dictionary<string, object> d = Js.DeserializeObject(File.ReadAllText(Path.Combine(appDir, "achievements.json"), Encoding.UTF8)) as Dictionary<string, object>;
                if (key == "groupsShown")   // groups with at least one non-secret item
                {
                    HashSet<string> gs = new HashSet<string>();
                    foreach (object o in TArr(TGet(d, "items"))) { Dictionary<string, object> it = TObj(o); if (!TBool(it, "secret")) gs.Add(TStr(it, "group")); }
                    return gs.Count;
                }
                return TArr(TGet(d, key)).Count;
            }
            catch (Exception) { return -1; }
        }

        // the icon of an achievement card: "ach/<id>.png" or "". A secret locked one never has an icon. An older launcher sends no "icon" key at all:
        // then ach/<id>.png is used when that file is in the ui folder. Anything that is not ach/<letters, digits, _ ->.png is dropped.
        static string AchIconPick(Dictionary<string, object> it, bool hide, string uiDir)
        {
            if (hide || it == null) return "";
            string ic;
            if (it.ContainsKey("icon")) ic = TStr(it, "icon");
            else
            {
                string id = TStr(it, "id");
                ic = "ach/" + id + ".png";
                try { if (!System.Text.RegularExpressions.Regex.IsMatch(ic, @"^ach/[A-Za-z0-9_\-]+\.png$") || !File.Exists(Path.Combine(uiDir, "ach", id + ".png"))) return ""; }
                catch (Exception) { return ""; }
            }
            return System.Text.RegularExpressions.Regex.IsMatch(ic, @"^ach/[A-Za-z0-9_\-]+\.png\z") ? ic : "";
        }

        // the icon shown on a card: the item's own, else the picture of its group (ach/group_<group>.png, when the file is there), else "" (a placeholder); a locked secret: always ""
        static string AchIconFull(Dictionary<string, object> it, bool hide, string group, string uiDir)
        {
            string ic = AchIconPick(it, hide, uiDir);
            if (ic.Length > 0 || hide) return ic;
            try
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(group, @"^[A-Za-z0-9_\-]+\z") && File.Exists(Path.Combine(uiDir, "ach", "group_" + group + ".png"))) return "ach/group_" + group + ".png";
            }
            catch (Exception) { }
            return "";
        }

        static readonly Dictionary<string, string> FactionRu = new Dictionary<string, string> {
            { "stalker", "Одиночки" }, { "dolg", "Долг" }, { "freedom", "Свобода" }, { "csky", "Чистое Небо" }, { "ecolog", "Учёные" }, { "killer", "Наёмники" }, { "army", "Военные" },
            { "bandit", "Бандиты" }, { "monolith", "Монолит" }, { "renegade", "Ренегаты" }, { "greh", "Грех" }, { "isg", "ISG" }, { "zombied", "Зомбированные" } };

        // the short status of a team member from "detail" of the daemon: place, faction, hp (-1 = unknown) with its tone, Invictus; null = nothing known
        static Dictionary<string, object> TeamDetail(object o)
        {
            Dictionary<string, object> d = TObj(o);
            if (d == null) return null;
            string place = TStr(d, "levelName").Trim();
            if (place.Length == 0) place = TStr(d, "level").Trim();
            string fid = TStr(d, "faction").Trim(), faction = "";
            if (fid.Length > 0)
            {
                string k = fid.ToLowerInvariant();
                if (k.StartsWith("actor_")) k = k.Substring(6);
                if (!FactionRu.TryGetValue(k, out faction)) faction = fid;
            }
            int hp = -1;
            object ho = TGet(d, "hp");
            if (ho != null && !(ho is bool) && !(ho is string))
            {
                double v = TDbl(d, "hp");
                if (v <= 1.0) v *= 100;
                hp = (int)Math.Max(0, Math.Min(100, Math.Round(v)));
            }
            bool inv = TBool(d, "invictus");
            if (place.Length == 0 && faction.Length == 0 && hp < 0 && !inv) return null;
            return Dict("place", place, "faction", faction, "hp", hp, "tone", hp < 30 ? "bad" : (hp < 60 ? "warn" : "ok"), "invictus", inv);
        }

        // Alpha 4 of the window: achievement icons, the interface scale (launcher.json "uiScale"), the detail of a team member + the nick hint
        string RunA4Sim()
        {
            string iconOk = "no", scaleOk = "no", detailOk = "no", step = "start";
            string old = simMediaRoot;
            FakeDaemon oldFake = fakeD;
            DaemonState oldT = teamSt, oldA = achSt;
            string tmp = Path.Combine(Path.GetTempPath(), "gc_a4_" + Guid.NewGuid().ToString("N"));
            simNoPoll = true;
            try
            {
                string game = Path.Combine(tmp, "game"), ui = Path.Combine(tmp, "ui");
                MakeTree(game);
                Directory.CreateDirectory(Path.Combine(ui, "ach"));
                File.WriteAllBytes(Path.Combine(ui, "ach", "loner.png"), new byte[] { 1 });

                // icons: the validation, the secret rule, the older launcher without the key
                step = "icons";
                string[] bad = { "../x.png", "http://evil.example/a.png", "ach/../x.png", "ach/a.png?x=1", "ach/a b.png", "ach/loner.png\n", "ach/loner.jpg", "/ach/loner.png", "ach\\loner.png", "" };
                bool i1 = AchIconPick(Dict("id", "x", "icon", "ach/loner.png"), false, ui) == "ach/loner.png" && AchIconPick(Dict("id", "x", "icon", "ach/Old-1_a.png"), false, ui) == "ach/Old-1_a.png";
                bool i2 = true;
                foreach (string b in bad) if (AchIconPick(Dict("id", "loner", "icon", b), false, ui) != "") i2 = false;
                bool i3 = AchIconPick(Dict("id", "loner", "icon", "ach/loner.png"), true, ui) == "" && AchIconPick(Dict("id", "loner"), true, ui) == "";
                bool i4 = AchIconPick(Dict("id", "loner"), false, ui) == "ach/loner.png" && AchIconPick(Dict("id", "nope"), false, ui) == "" && AchIconPick(Dict("id", "../loner"), false, ui) == "";
                // the fake daemon answers like the real endpoint: file there -> icon, secret locked -> ""
                FakeDaemon fd = new FakeDaemon("host"); fd.AppDir = appDir;
                Dictionary<string, object> fa = Js.DeserializeObject(fd.Ach()) as Dictionary<string, object>;
                bool i5 = fa != null, anyIcon = false, anySecret = false;
                if (i5) foreach (object o in TArr(TGet(fa, "items")))
                {
                    Dictionary<string, object> it = TObj(o);
                    string id = TStr(it, "id"), ic = TStr(it, "icon");
                    bool hide = TBool(it, "secret") && !TBool(it, "unlocked");
                    string want = hide ? "" : (File.Exists(Path.Combine(appDir, "ui", "ach", id + ".png")) ? "ach/" + id + ".png" : "");
                    if (!it.ContainsKey("icon") || ic != want) i5 = false;
                    if (ic.Length > 0) anyIcon = true;
                    if (hide) anySecret = true;
                }
                i5 = i5 && anyIcon && anySecret;
                // the page: a hostile icon of the daemon is dropped, a good one and the older launcher's missing key (file ach\loner.png of the real ui folder) pass
                step = "icons page";
                simMediaRoot = game;
                screen = 3; pg = null; msg = null;
                fakeD = new FakeDaemon("host"); fakeD.AppDir = appDir; achSt = null;
                HubKey(Key(ConsoleKey.A, 'a'));
                SetAchRaw("{\"groups\":[{\"id\":\"g\",\"title\":\"G\",\"done\":1,\"total\":4}],\"items\":[" +
                    "{\"id\":\"a\",\"group\":\"g\",\"title\":\"A\",\"desc\":\"a\",\"secret\":false,\"unlocked\":true,\"goal\":1,\"value\":1,\"icon\":\"ach/loner.png\"}," +
                    "{\"id\":\"b\",\"group\":\"g\",\"title\":\"B\",\"desc\":\"b\",\"secret\":false,\"unlocked\":false,\"goal\":1,\"value\":0,\"icon\":\"../x.png\"}," +
                    "{\"id\":\"c\",\"group\":\"g\",\"title\":\"C\",\"desc\":\"c\",\"secret\":true,\"unlocked\":false,\"goal\":1,\"value\":0,\"icon\":\"ach/loner.png\"}," +
                    "{\"id\":\"loner\",\"group\":\"g\",\"title\":\"D\",\"desc\":\"d\",\"secret\":false,\"unlocked\":false,\"goal\":1,\"value\":0}]}");
                BuildAchPage(pg);
                List<object> pi = pg != null && pg.Kind == "achievements" && pg.Data != null ? (List<object>)pg.Data["items"] : new List<object>();
                bool i6 = pi.Count == 4 && (string)((Dictionary<string, object>)pi[0])["icon"] == "ach/loner.png" && (string)((Dictionary<string, object>)pi[1])["icon"] == ""
                    && (string)((Dictionary<string, object>)pi[2])["icon"] == "" && (string)((Dictionary<string, object>)pi[3])["icon"] == (File.Exists(Path.Combine(appDir, "ui", "ach", "loner.png")) ? "ach/loner.png" : "");
                bool i7 = pi.Count == 4 && (string)((Dictionary<string, object>)pi[2])["desc"] == "" && (string)((Dictionary<string, object>)pi[2])["title"] == "???" && (string)((Dictionary<string, object>)pg.Data["secret"])["total"].ToString() == "1" && ((List<object>)pg.Data["groups"]).Count == 1;
                HubKey(Key(ConsoleKey.Escape, (char)27));
                iconOk = (i1 && i2 && i3 && i4 && i5 && i6 && i7).ToString();
                if (iconOk != "True") iconOk = "False " + Bits(new bool[] { i1, i2, i3, i4, i5, i6, i7 });

                // the scale: the numbers, the file (the other keys stay), a bad file is not touched
                step = "scale";
                bool s1 = NormUiScale(40) == 80 && NormUiScale(300) == 150 && NormUiScale(100) == 100 && NormUiScale(113) == 110 && NormUiScale(115) == 120 && NormUiScale(-5) == 80;
                string sg = Path.Combine(tmp, "scale");
                bool s2 = ReadUiScale(sg) == 100;   // no file
                WF(sg, @"GAMMA Coop\launcher.json", "{\"host\":\"10.0.0.5\",\"nick\":\"Ник\",\"skipped\":[\"a\"]}");
                bool s3 = ReadUiScale(sg) == 100 && WriteUiScale(sg, 110) == null && ReadUiScale(sg) == 110;
                string lj = File.ReadAllText(NickFile(sg), Encoding.UTF8);
                bool s4 = lj.Contains("\"uiScale\":110") && lj.Contains("\"host\":\"10.0.0.5\"") && lj.Contains("\"skipped\"") && ReadNick(sg) == "Ник";
                bool s5 = WriteUiScale(sg, 40) == null && ReadUiScale(sg) == 80 && WriteUiScale(sg, 300) == null && ReadUiScale(sg) == 150 && File.ReadAllText(NickFile(sg), Encoding.UTF8).Contains("\"uiScale\":150");
                WF(sg, @"GAMMA Coop\launcher.json", "{\"uiScale\":\"abc\"}");
                bool s6 = ReadUiScale(sg) == 100;
                WF(sg, @"GAMMA Coop\launcher.json", "{\"uiScale\":300}");
                bool s7 = ReadUiScale(sg) == 150;
                WF(sg, @"GAMMA Coop\launcher.json", "{not json");
                string badRes = WriteUiScale(sg, 120);
                bool s8 = badRes != null && File.ReadAllText(NickFile(sg), Encoding.UTF8) == "{not json" && ReadUiScale(sg) == 100;
                scaleOk = (s1 && s2 && s3 && s4 && s5 && s6 && s7 && s8).ToString();
                if (scaleOk != "True") scaleOk = "False " + Bits(new bool[] { s1, s2, s3, s4, s5, s6, s7, s8 });

                // the detail of a member: the mapping, then through the pages of the host and of a friend
                step = "detail";
                Dictionary<string, object> t1 = TeamDetail(Dict("level", "l01_escape", "levelName", "Кордон", "faction", "actor_dolg", "hp", 0.76, "invictus", true));
                bool d1 = t1 != null && (string)t1["place"] == "Кордон" && (string)t1["faction"] == "Долг" && (int)t1["hp"] == 76 && (string)t1["tone"] == "ok" && (bool)t1["invictus"];
                Dictionary<string, object> t2 = TeamDetail(Dict("level", "l05_bar", "faction", "stalker", "hp", 24));
                Dictionary<string, object> t3 = TeamDetail(Dict("faction", "actor_weird", "hp", 55));
                Dictionary<string, object> t4 = TeamDetail(Dict("faction", "csky", "hp", 100, "levelName", "Бар", "level", "l05_bar"));
                bool d2 = t2 != null && (string)t2["place"] == "l05_bar" && (string)t2["faction"] == "Одиночки" && (int)t2["hp"] == 24 && (string)t2["tone"] == "bad" && !(bool)t2["invictus"]
                    && t3 != null && (string)t3["place"] == "" && (string)t3["faction"] == "actor_weird" && (int)t3["hp"] == 55 && (string)t3["tone"] == "warn"
                    && t4 != null && (string)t4["place"] == "Бар" && (string)t4["faction"] == "Чистое Небо" && (int)t4["hp"] == 100;
                bool d3 = TeamDetail(null) == null && TeamDetail(Dict()) == null && TeamDetail(Dict("level", "", "faction", "")) == null && TeamDetail(Dict("invictus", false, "hp", "x")) == null && TeamDetail("text") == null;
                fakeD = new FakeDaemon("host"); fakeD.AppDir = appDir; teamSt = null; TeamPollOnce();
                HubKey(Key(ConsoleKey.T, 't')); ViewCheck("hub: [T] page host");
                bool d4 = false, d5 = false;
                if (pg != null && pg.Kind == "team" && pg.Data != null)
                {
                    List<object> rows = (List<object>)pg.Data["members"];
                    Dictionary<string, object> hostRow = null, brRow = null, newRow = null;
                    foreach (object o in rows) { Dictionary<string, object> r = (Dictionary<string, object>)o; string nk = (string)r["nick"]; if ((bool)r["isHost"]) hostRow = r; else if (nk == "Бродяга") brRow = r; else if (nk == "Новичок") newRow = r; }
                    Dictionary<string, object> hd = hostRow == null ? null : hostRow["detail"] as Dictionary<string, object>, bd = brRow == null ? null : brRow["detail"] as Dictionary<string, object>;
                    d4 = hd != null && (string)hd["place"] == "Кордон" && (string)hd["faction"] == "Долг" && (int)hd["hp"] == 76 && (bool)hd["invictus"] && bd != null && (string)bd["place"] == "Затон" && (string)bd["faction"] == "Свобода" && (string)bd["tone"] == "bad"
                        && newRow != null && newRow["detail"] == null;
                    d5 = (string)pg.Data["nickSource"] == "xrrazom";
                }
                HubKey(Key(ConsoleKey.Escape, (char)27));
                fakeD = new FakeDaemon("friend"); fakeD.AppDir = appDir; fakeD.MeState = "member"; teamSt = null; TeamPollOnce();
                HubKey(Key(ConsoleKey.T, 't')); ViewCheck("hub: [T] page friend member");
                bool d6 = false;
                if (pg != null && pg.Kind == "team" && pg.Data != null && (string)pg.Data["mode"] == "friendMember")
                {
                    List<object> rows = (List<object>)pg.Data["members"];
                    Dictionary<string, object> r0 = rows.Count == 2 ? (Dictionary<string, object>)rows[0] : null, r1 = rows.Count == 2 ? (Dictionary<string, object>)rows[1] : null;
                    Dictionary<string, object> hd = r0 == null ? null : r0["detail"] as Dictionary<string, object>, md = r1 == null ? null : r1["detail"] as Dictionary<string, object>;
                    d6 = (string)pg.Data["nickSource"] == "windows" && hd != null && (string)hd["place"] == "Свалка" && (string)hd["faction"] == "Одиночки" && (int)hd["hp"] == 100 && (bool)hd["invictus"]
                        && md != null && (string)md["place"] == "l05_bar" && (string)md["faction"] == "" && (int)md["hp"] == 50 && (string)md["tone"] == "warn";
                }
                HubKey(Key(ConsoleKey.Escape, (char)27));
                detailOk = (d1 && d2 && d3 && d4 && d5 && d6 && pg == null).ToString();
                if (detailOk != "True") detailOk = "False " + Bits(new bool[] { d1, d2, d3, d4, d5, d6, pg == null });
            }
            catch (Exception ex) { iconOk = scaleOk = detailOk = "ошибка (" + step + ") " + ex.Message; }
            finally
            {
                simMediaRoot = old; fakeD = oldFake; teamSt = oldT; achSt = oldA; hEdit = false; simNoPoll = false;
                screen = 3; pg = null; msg = null;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
            return "\"a4Icons\":\"" + Esc(iconOk) + "\",\"a4Scale\":\"" + Esc(scaleOk) + "\",\"a4Detail\":\"" + Esc(detailOk) + "\"";
        }

        // ------------------------------------------------------------ selftests of the client (a stub of the daemon on 127.0.0.1, another port)
        // the stub answers like the daemon: 403 without X-GC-Local: 1, with an Origin, or with another Host
        class DaemonStub
        {
            public int Port;
            public readonly List<string> Seen = new List<string>();     // "METHOD path | body"
            public readonly List<string> Bad = new List<string>();      // what the client did wrong
            public string TeamJson = "{\"role\":\"host\",\"nick\":\"Сталкер\",\"app\":\"Alpha 3\",\"team\":\"\",\"inviteCodes\":[\"26.1.2.3\"],\"members\":[],\"me\":{\"state\":\"none\"},\"update\":{\"state\":\"none\"}}";
            TcpListener tl;
            Thread th;
            volatile bool stop;

            public void Start(int port)
            {
                Port = port;
                tl = new TcpListener(IPAddress.Loopback, port);
                tl.Start();
                th = new Thread(Loop);
                th.IsBackground = true;
                th.Start();
            }

            public void Stop() { stop = true; try { tl.Stop(); } catch (Exception) { } }

            static string Line(Stream s)
            {
                StringBuilder sb = new StringBuilder();
                int b;
                while ((b = s.ReadByte()) >= 0) { if (b == '\n') break; if (b != '\r') sb.Append((char)b); }
                return sb.ToString();
            }

            void Loop()
            {
                while (!stop)
                {
                    TcpClient c = null;
                    try
                    {
                        c = tl.AcceptTcpClient();
                        c.ReceiveTimeout = 3000;
                        NetworkStream ns = c.GetStream();
                        string[] req = Line(ns).Split(' ');
                        string host = "", local = "", origin = null;
                        int clen = 0;
                        string h;
                        while ((h = Line(ns)).Length > 0)
                        {
                            if (h.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) host = h.Substring(5).Trim();
                            else if (h.StartsWith("X-GC-Local:", StringComparison.OrdinalIgnoreCase)) local = h.Substring(11).Trim();
                            else if (h.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) origin = h.Substring(7).Trim();
                            else if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) clen = int.Parse(h.Substring(15).Trim());
                        }
                        byte[] body = new byte[clen];
                        int got = 0;
                        while (got < clen) { int n = ns.Read(body, got, clen - got); if (n <= 0) break; got += n; }
                        string bt = new UTF8Encoding(false).GetString(body);
                        lock (Seen) Seen.Add(req[0] + " " + req[1] + " | " + bt);
                        string status = "200 OK", reply;
                        if (local != "1") Bad.Add("нет X-GC-Local: 1");
                        if (origin != null) Bad.Add("есть Origin");
                        if (host != "127.0.0.1:" + Port) Bad.Add("Host " + host);
                        if (local != "1" || origin != null || host != "127.0.0.1:" + Port) { status = "403 Forbidden"; reply = "local only"; }
                        else if (req[1] == "/gc/local/team" && req[0] == "GET") reply = TeamJson;
                        else if (req[1] == "/gc/local/team" && req[0] == "POST")
                        {
                            Dictionary<string, object> a = new JavaScriptSerializer().DeserializeObject(bt) as Dictionary<string, object>;
                            if (a != null && (string)a["action"] == "create") TeamJson = TeamJson.Replace("\"team\":\"\"", "\"team\":\"" + (string)a["name"] + "\"");
                            reply = TeamJson;
                        }
                        else if (req[1] == "/gc/local/achievements" && req[0] == "GET") reply = "{\"groups\":[{\"id\":\"g\",\"title\":\"Группа\",\"done\":1,\"total\":2}],\"items\":[]}";
                        else if (req[1] == "/gc/local/achievements" && req[0] == "POST") reply = "{\"ok\":false,\"error\":\"Сначала закрой игру\"}";
                        else { status = "404 Not Found"; reply = "no"; }
                        byte[] rb = new UTF8Encoding(false).GetBytes(reply);
                        byte[] hb = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + rb.Length + "\r\nConnection: close\r\n\r\n");
                        ns.Write(hb, 0, hb.Length); ns.Write(rb, 0, rb.Length); ns.Flush();
                    }
                    catch (Exception) { }
                    finally { try { if (c != null) c.Close(); } catch (Exception) { } }
                }
            }
        }

        static int FreePort()
        {
            TcpListener t = new TcpListener(IPAddress.Loopback, 0);
            t.Start();
            int port = ((IPEndPoint)t.LocalEndpoint).Port;
            t.Stop();
            return port;
        }

        string TestTeamClient(string tmp)
        {
            string root = Path.Combine(tmp, "teamclient");
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "GAMMA Coop.exe"), "fake");
            int port = FreePort();
            DaemonStub stub = new DaemonStub();
            DaemonClient c = new DaemonClient();
            c.Port = port; c.Root = root;
            List<string> started = new List<string>();
            try
            {
                // no game folder
                c.Root = null;
                try { c.Call("GET", "/gc/local/team", null); return TFail("без папки игры не отказал"); }
                catch (Exception e) { if (e.Message != "Сначала установи игру") return TFail("без папки: " + e.Message); }
                c.Root = root;

                // nothing listens and the daemon cannot be started
                c.Starter = delegate (string r) { started.Add(r); return false; };
                try { c.Call("GET", "/gc/local/team", null); return TFail("без демона не отказал"); }
                catch (Exception e) { if (!e.Message.StartsWith("Лаунчер не отвечает — ")) return TFail("текст отказа: " + e.Message); }
                if (started.Count != 1 || started[0] != root || c.Starts != 1) return TFail("демон не запущен или не тот: " + started.Count);
                try { c.Call("GET", "/gc/local/team", null); } catch (Exception) { }
                if (started.Count != 1) return TFail("демон запускали чаще раза в 30 секунд: " + started.Count);

                // the start brings the daemon up: the call is repeated after 1.5 s and works
                c = new DaemonClient(); c.Port = port; c.Root = root;
                c.Starter = delegate (string r) { started.Add("up"); stub.Start(port); return true; };
                DateTime t0 = DateTime.UtcNow;
                string raw = c.Call("GET", "/gc/local/team", null);
                double secs = (DateTime.UtcNow - t0).TotalSeconds;
                if (started.Count != 2 || c.Starts != 1 || secs < 1.2 || secs > 6) return TFail("повтор после запуска: " + started.Count + " " + secs.ToString("0.0", Inv));
                Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
                if (d == null || (string)d["role"] != "host" || (string)d["nick"] != "Сталкер") return TFail("ответ не разобран: " + raw);

                // the headers are right, the actions go as UTF-8 JSON, the answer is the new state
                string r2 = c.Call("POST", "/gc/local/team", Js.Serialize(Dict("action", "create", "name", "Зона отчуждения")));
                if (!r2.Contains("Зона отчуждения")) return TFail("POST create: " + r2);
                string a1 = c.Call("GET", "/gc/local/achievements", null);
                string a2 = c.Call("POST", "/gc/local/achievements", "{\"action\":\"reset\"}");
                if (!a1.Contains("\"groups\"") || !a2.Contains("Сначала закрой игру")) return TFail("достижения: " + a1 + " " + a2);
                lock (stub.Seen)
                {
                    if (stub.Bad.Count > 0) return TFail("клиент ошибся: " + string.Join("; ", stub.Bad.ToArray()));
                    if (stub.Seen.Count != 4 || stub.Seen[1] != "POST /gc/local/team | {\"action\":\"create\",\"name\":\"Зона отчуждения\"}" || stub.Seen[3] != "POST /gc/local/achievements | {\"action\":\"reset\"}") return TFail("запросы: " + string.Join(" // ", stub.Seen.ToArray()));
                }
                return "OK";
            }
            finally { stub.Stop(); }
        }

        // launcher.json: startMode / renderer next to host / nick; the renderer list from ModOrganizer.ini
        string TestLauncherSettings(string tmp)
        {
            string d = Path.Combine(tmp, "lsettings");
            Directory.CreateDirectory(Path.Combine(d, "GAMMA"));
            if (ReadStartMode(d) != "game" || ReadRenderer(d) != "") return TFail("по умолчанию не «game» и не пусто");
            if (RendererTitles(d).Count != 0) return TFail("без ModOrganizer.ini список не пустой");
            string ini = "[General]\r\n1\\title=Лишний\r\n1\\binary=D:/G/ANOMALY/bin/Not.exe\r\n\r\n[customExecutables]\r\nsize=7\r\n"
                + "1\\binary=D:/G/ANOMALY/AnomalyLauncher.exe\r\n1\\title=Anomaly Launcher\r\n"
                + "2\\binary=D:/G/ANOMALY/bin/AnomalyDX11AVX.exe\r\n2\\title=Anomaly (DX11-AVX)\r\n"
                + "3\\binary=D:\\\\G\\\\anomaly\\\\BIN\\\\AnomalyDX11.exe\r\n3\\title=Anomaly (DX11)\r\n"
                + "4\\title=Anomaly (DX9)\r\n4\\binary=d:/g/Anomaly/Bin/AnomalyDX9.exe\r\n"
                + "5\\binary=C:/Tools/Explorer++/Explorer++.exe\r\n5\\title=Explorer++\r\n"
                + "6\\binary=D:/G/ANOMALY/bin/AnomalyDX9.exe\r\n6\\title=Anomaly (DX9)\r\n"
                + "7\\title=Без бинарника\r\n\r\n[Servers]\r\n8\\title=Не тот раздел\r\n8\\binary=D:/G/ANOMALY/bin/X.exe\r\n";
            File.WriteAllText(Path.Combine(d, @"GAMMA\ModOrganizer.ini"), ini, new UTF8Encoding(false));
            List<string> t = RendererTitles(d);
            if (string.Join("|", t.ToArray()) != "Anomaly (DX11-AVX)|Anomaly (DX11)|Anomaly (DX9)") return TFail("список рендеров: " + string.Join("|", t.ToArray()));
            string f = NickFile(d);
            WF(d, @"GAMMA Coop\launcher.json", "{\"host\":\"10.1.1.1:7777\",\"nick\":\"Ник\",\"skipped\":[\"a\"]}");
            if (WriteLauncherKey(d, "startMode", "mo2", "режим запуска") != null || ReadStartMode(d) != "mo2") return TFail("startMode не записан");
            if (WriteLauncherKey(d, "renderer", "Anomaly (DX11)", "рендер") != null || ReadRenderer(d) != "Anomaly (DX11)") return TFail("renderer не записан");
            Dictionary<string, object> o = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
            if (o == null || (string)o["host"] != "10.1.1.1:7777" || (string)o["nick"] != "Ник" || ((System.Collections.IList)o["skipped"]).Count != 1 || (string)o["startMode"] != "mo2" || (string)o["renderer"] != "Anomaly (DX11)") return TFail("другие ключи пострадали");
            if (WriteLauncherKey(d, "startMode", "game", "режим запуска") != null || ReadStartMode(d) != "game") return TFail("startMode не вернулся");
            if (WriteLauncherKey(d, "renderer", "", "рендер") != null || ReadRenderer(d) != "") return TFail("renderer не очистился");
            byte[] bytes = File.ReadAllBytes(f);
            if (bytes.Length > 2 && bytes[0] == 0xEF) return TFail("запись с BOM");
            if (File.Exists(f + ".tmp")) return TFail("остался .tmp");
            File.WriteAllText(f, "{ not json", new UTF8Encoding(false));
            if (WriteLauncherKey(d, "startMode", "mo2", "режим запуска") == null || File.ReadAllText(f) != "{ not json") return TFail("плохой файл перезаписан");
            return "OK";
        }
    }
}
