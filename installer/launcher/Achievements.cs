// GAMMA Coop launcher: achievements core. Definitions = installer\achievements.json (data-driven), state = <root>\GAMMA Coop\stats.json.
// Compiled into GAMMA Coop.exe with Launcher.cs (hooks: Launched / Crashed / SyncResult / Tick; endpoint GET /gc/local/achievements = Achievements.Json; test = `--achtest <dir> [defs.json]`).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static class Achievements
{
    static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    static readonly object gate = new object();

    class State
    {
        public Dictionary<string, double> Stats = new Dictionary<string, double>();
        public Dictionary<string, string> Unlocked = new Dictionary<string, string>();
    }

    // ---------- files ----------

    static string StatsFile(string root) { return Path.Combine(root, @"GAMMA Coop\stats.json"); }

    // <root>\GAMMA Coop\app\installer\achievements.json, then next to the exe (a dev run / the app folder itself)
    public static string DefsFile(string root)
    {
        List<string> c = new List<string>();
        c.Add(Path.Combine(root, @"GAMMA Coop\app\installer\achievements.json"));
        try
        {
            string ed = Path.GetDirectoryName(Path.GetFullPath(System.Windows.Forms.Application.ExecutablePath));
            c.Add(Path.Combine(ed, @"installer\achievements.json"));
            c.Add(Path.Combine(ed, "achievements.json"));
        }
        catch (Exception) { }
        foreach (string p in c) if (File.Exists(p)) return p;
        return null;
    }

    // the newest gc_stats.json (same search as discord_rpc.json)
    static string GameStatsFile(string root)
    {
        string[] c = { Path.Combine(root, @"ANOMALY\appdata\savedgames\gc_stats.json"), Path.Combine(root, @"GAMMA\overwrite\appdata\savedgames\gc_stats.json") };
        string best = null;
        DateTime bt = DateTime.MinValue;
        foreach (string p in c)
        {
            try
            {
                if (!File.Exists(p)) continue;
                DateTime t = File.GetLastWriteTimeUtc(p);
                if (best == null || t > bt) { best = p; bt = t; }
            }
            catch (Exception) { }
        }
        return best;
    }

    static Dictionary<string, object> ReadJson(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(raw); }
        catch (Exception) { text = Encoding.GetEncoding(1251).GetString(raw); }
        text = text.TrimStart('﻿');
        return Js.DeserializeObject(text) as Dictionary<string, object>;
    }

    static double Dbl(object o)
    {
        try { return o == null ? 0 : Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
    }

    // ---------- state ----------

    static State TryLoad(string path)
    {
        Dictionary<string, object> d = ReadJson(path);
        if (d == null) throw new InvalidDataException("stats.json is not an object");
        State s = new State();
        Dictionary<string, object> st = d.ContainsKey("stats") ? d["stats"] as Dictionary<string, object> : null;
        if (st != null) foreach (KeyValuePair<string, object> kv in st) s.Stats[kv.Key] = Dbl(kv.Value);
        Dictionary<string, object> un = d.ContainsKey("unlocked") ? d["unlocked"] as Dictionary<string, object> : null;
        if (un != null) foreach (KeyValuePair<string, object> kv in un) s.Unlocked[kv.Key] = kv.Value == null ? "" : kv.Value.ToString();
        return s;
    }

    // a damaged stats.json: the last good copy (.bak) is used and the damaged file is kept next to it
    static State Load(string root)
    {
        string f = StatsFile(root);
        if (!File.Exists(f)) return new State();
        try { return TryLoad(f); }
        catch (Exception)
        {
            try { File.Copy(f, f + ".corrupt", true); } catch (Exception) { }
            try { if (File.Exists(f + ".bak")) return TryLoad(f + ".bak"); } catch (Exception) { }
            return new State();
        }
    }

    static void Save(string root, State s)
    {
        string f = StatsFile(root);
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        Dictionary<string, object> st = new Dictionary<string, object>();
        foreach (KeyValuePair<string, double> kv in s.Stats) st[kv.Key] = Num(kv.Value);
        Dictionary<string, object> un = new Dictionary<string, object>();
        foreach (KeyValuePair<string, string> kv in s.Unlocked) un[kv.Key] = kv.Value;
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["stats"] = st; d["unlocked"] = un;
        string tmp = f + ".tmp";
        File.WriteAllText(tmp, Js.Serialize(d), new UTF8Encoding(false));
        if (File.Exists(f))
        {
            try { TryLoad(f); File.Copy(f, f + ".bak", true); } catch (Exception) { }   // .bak = the last file that parsed
            File.Replace(tmp, f, null);
        }
        else File.Move(tmp, f);
    }

    static object Num(double v)
    {
        if (v == Math.Floor(v) && Math.Abs(v) < 9e15) return (long)v;
        return v;
    }

    // one reader-modifier-writer at a time, also across the launcher and the --net daemon
    static void Mutate(string root, Action<State> change) { Mutate(root, change, true); }

    static void Mutate(string root, Action<State> change, bool eval)
    {
        lock (gate)
        {
            Mutex m = null;
            bool held = false;
            try
            {
                try
                {
                    bool mc;
                    m = SyncNet.NewMutex("Local\\GAMMACoopStats_" + root.ToLowerInvariant().GetHashCode().ToString("x"), false, out mc);
                    held = m.WaitOne(5000);
                }
                catch (AbandonedMutexException) { held = true; }
                State s = Load(root);
                string before = Js.Serialize(new object[] { s.Stats, s.Unlocked });
                if (change != null) change(s);
                if (eval) Evaluate(root, s);
                if (Js.Serialize(new object[] { s.Stats, s.Unlocked }) != before) Save(root, s);
            }
            finally
            {
                if (m != null) { if (held) { try { m.ReleaseMutex(); } catch (Exception) { } } m.Dispose(); }
            }
        }
    }

    static void Flatten(string prefix, Dictionary<string, object> d, Dictionary<string, double> into)
    {
        foreach (KeyValuePair<string, object> kv in d)
        {
            Dictionary<string, object> sub = kv.Value as Dictionary<string, object>;
            if (sub != null) { Flatten(prefix + kv.Key + ".", sub, into); continue; }
            if (kv.Value is string || kv.Value is System.Collections.IEnumerable) continue;
            into[prefix + kv.Key] = Dbl(kv.Value);
        }
    }

    static int CountScreenshots(string root)
    {
        try
        {
            string d = Path.Combine(root, @"ANOMALY\appdata\screenshots");
            if (!Directory.Exists(d)) return 0;
            int n = 0;
            foreach (string f in Directory.GetFiles(d))
            {
                string e = Path.GetExtension(f).ToLowerInvariant();
                if (e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".tga" || e == ".dds") n++;
            }
            return n;
        }
        catch (Exception) { return 0; }
    }

    // merges the game stats (gc_stats.json, kept as the best value seen) and the live screenshot count, then unlocks what reached its goal
    static void Evaluate(string root, State s)
    {
        try
        {
            string gf = GameStatsFile(root);
            if (gf != null)
            {
                Dictionary<string, object> gd = ReadJson(gf);
                if (gd != null)
                {
                    Dictionary<string, double> g = new Dictionary<string, double>();
                    Flatten("game.", gd, g);
                    foreach (KeyValuePair<string, double> kv in g)
                    {
                        double old;
                        if (!s.Stats.TryGetValue(kv.Key, out old) || kv.Value > old) s.Stats[kv.Key] = kv.Value;
                    }
                }
            }
        }
        catch (Exception) { }
        s.Stats["screenshots"] = Math.Max(0, CountScreenshots(root) - Get(s, "screenshots_base"));   // the count at the last reset is the zero point
        List<object> items = Items(root);
        string now = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        List<string[]> fresh = new List<string[]>();
        foreach (object o in items)
        {
            Dictionary<string, object> it = (Dictionary<string, object>)o;
            string id = Str(it, "id");
            double v;
            if (id.Length == 0 || s.Unlocked.ContainsKey(id)) continue;
            if (s.Stats.TryGetValue(Str(it, "stat"), out v) && v >= Dbl(it["goal"]))
            {
                s.Unlocked[id] = now;
                fresh.Add(new string[] { Str(it, "title"), Str(it, "desc"), it.ContainsKey("secret") && it["secret"] is bool && (bool)it["secret"] ? "1" : "0", id, "" });
            }
        }
        if (fresh.Count > 0) { try { AppendNotify(root, fresh); } catch (Exception) { } }
    }

    // ---------- in-game popups: <savedgames>\gc_notify.json ----------
    // {"seq": N, "items": [{"seq": n, "title": "...", "desc": "...", "secret": bool, "id": "ach id", "who": "friend nick" (only for a friend's unlock)}]}, the last 20, read by gc_stats.script every 5 s.
    // Written by hand (raw UTF-8, only the quote, backslash and control chars are escaped): the game's small Lua JSON reader is happiest without the serializer's escapes.
    const int NotifyKeep = 20;

    public static string NotifyFile(string root)
    {
        string gf = GameStatsFile(root);   // the savedgames folder of the newest gc_stats.json, else the ANOMALY one
        string dir = gf != null ? Path.GetDirectoryName(gf) : Path.Combine(root, @"ANOMALY\appdata\savedgames");
        return Path.Combine(dir, "gc_notify.json");
    }

    static string JStr(string v)
    {
        StringBuilder b = new StringBuilder("\"");
        foreach (char c in v ?? "")
        {
            if (c == '"') b.Append("\\\"");
            else if (c == '\\') b.Append("\\\\");
            else if (c < ' ') b.Append(' ');
            else b.Append(c);
        }
        return b.Append('"').ToString();
    }

    static string NotifyItem(long seq, string title, string desc, bool secret, string id, string who)
    {
        return "{\"seq\":" + seq + ",\"title\":" + JStr(title) + ",\"desc\":" + JStr(desc) + ",\"secret\":" + (secret ? "true" : "false")
            + (string.IsNullOrEmpty(id) ? "" : ",\"id\":" + JStr(id)) + (string.IsNullOrEmpty(who) ? "" : ",\"who\":" + JStr(who)) + "}";
    }

    // add: {title, desc, "1"/"0" secret, id, who}; called under the stats mutex, so the seq counter has one writer
    static void AppendNotify(string root, List<string[]> add)
    {
        string f = NotifyFile(root);
        long seq = 0;
        List<string> all = new List<string>();   // serialized items, oldest first
        try
        {
            Dictionary<string, object> d = ReadJson(f);
            if (d != null)
            {
                seq = (long)Dbl(d.ContainsKey("seq") ? d["seq"] : null);
                foreach (object o in Arr(d, "items"))
                {
                    Dictionary<string, object> it = (Dictionary<string, object>)o;
                    all.Add(NotifyItem((long)Dbl(it.ContainsKey("seq") ? it["seq"] : null), Str(it, "title"), Str(it, "desc"), it.ContainsKey("secret") && it["secret"] is bool && (bool)it["secret"], Str(it, "id"), Str(it, "who")));
                }
            }
        }
        catch (Exception) { }
        foreach (string[] a in add) { seq++; all.Add(NotifyItem(seq, a[0], a[1], a[2] == "1", a.Length > 3 ? a[3] : "", a.Length > 4 ? a[4] : "")); }
        if (all.Count > NotifyKeep) all.RemoveRange(0, all.Count - NotifyKeep);
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        string tmp = f + ".tmp";
        File.WriteAllText(tmp, "{\"seq\":" + seq + ",\"items\":[" + string.Join(",", all.ToArray()) + "]}", new UTF8Encoding(false));
        if (File.Exists(f)) File.Replace(tmp, f, null);
        else File.Move(tmp, f);
    }

    // ---------- own unlocks for the team: detail["ach"] ----------

    // {"seq": count of own unlocks, "recent": [{"seq","id","title","desc","secret"}, last 5]} or null when nothing is unlocked (own unlocks only)
    public static Dictionary<string, object> PublicAch(string root)
    {
        try
        {
            State s;
            lock (gate) s = Load(root);
            if (s.Unlocked.Count == 0) return null;
            Dictionary<string, Dictionary<string, object>> defsById = new Dictionary<string, Dictionary<string, object>>();
            foreach (object o in Items(root)) { Dictionary<string, object> it = (Dictionary<string, object>)o; defsById[Str(it, "id")] = it; }
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>(s.Unlocked);
            l.Sort(delegate (KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                int c = string.CompareOrdinal(a.Value, b.Value);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            List<object> recent = new List<object>();
            for (int i = Math.Max(0, l.Count - 5); i < l.Count; i++)
            {
                Dictionary<string, object> def;
                if (!defsById.TryGetValue(l[i].Key, out def)) continue;
                Dictionary<string, object> r = new Dictionary<string, object>();
                r["seq"] = i + 1; r["id"] = TeamNode.Clean(l[i].Key, 40); r["title"] = TeamNode.Clean(Str(def, "title"), 80); r["desc"] = TeamNode.Clean(Str(def, "desc"), 200);
                r["secret"] = def.ContainsKey("secret") && def["secret"] is bool && (bool)def["secret"];
                recent.Add(r);
            }
            Dictionary<string, object> a2 = new Dictionary<string, object>();
            a2["seq"] = l.Count; a2["recent"] = recent;
            return a2;
        }
        catch (Exception) { return null; }
    }

    // a friend's unlocks -> popups ("who" = the friend's nick); items are the cleaned detail["ach"]["recent"] entries
    public static void NotifyFriend(string root, string who, List<Dictionary<string, object>> items)
    {
        List<string[]> add = new List<string[]>();
        foreach (Dictionary<string, object> it in items)
            add.Add(new string[] { Str(it, "title"), Str(it, "desc"), it.ContainsKey("secret") && it["secret"] is bool && (bool)it["secret"] ? "1" : "0", Str(it, "id"), who });
        if (add.Count == 0) return;
        Mutate(root, delegate (State x) { AppendNotify(root, add); }, false);
    }

    static string Str(Dictionary<string, object> d, string k)
    {
        object o;
        return d.TryGetValue(k, out o) && o != null ? o.ToString() : "";
    }

    // ---------- definitions ----------

    static string defsPath, defsRoot;
    static DateTime defsStamp;
    static Dictionary<string, object> defs;

    static Dictionary<string, object> Defs(string root)
    {
        lock (gate)
        {
            string p = DefsFile(root);
            if (p == null) return null;
            DateTime t = File.GetLastWriteTimeUtc(p);
            if (defs != null && defsPath == p && defsRoot == root && defsStamp == t) return defs;
            defs = ReadJson(p); defsPath = p; defsRoot = root; defsStamp = t;
            return defs;
        }
    }

    static List<object> Arr(Dictionary<string, object> d, string k)
    {
        List<object> r = new List<object>();
        System.Collections.IEnumerable en = d != null && d.ContainsKey(k) ? d[k] as System.Collections.IEnumerable : null;
        if (en != null) foreach (object o in en) if (o is Dictionary<string, object>) r.Add(o);
        return r;
    }

    static List<object> Items(string root)
    {
        try { return Arr(Defs(root), "items"); } catch (Exception) { return new List<object>(); }
    }

    // ---------- hooks (never throw) ----------

    public static void Launched(string root) { Safe(root, delegate (State s) { Inc(s, "launches", 1); }); }

    public static void Crashed(string root, int n)
    {
        if (n <= 0) return;
        Safe(root, delegate (State s) { Inc(s, "crashes", n); s.Stats["no_crash_cur_min"] = 0; });
    }

    // a finished sync check with a reference build: clean = +1, any problem = streak back to 0
    public static void SyncChecked(string root, bool clean)
    {
        Safe(root, delegate (State s)
        {
            if (clean)
            {
                Inc(s, "sync_clean_streak", 1);
                s.Stats["sync_clean_best"] = Math.Max(Get(s, "sync_clean_best"), Get(s, "sync_clean_streak"));
            }
            else s.Stats["sync_clean_streak"] = 0;
        });
    }

    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    static long lastTickMs = -1;
    static double gameSec, sessionSec;   // sessionSec = how long the current run of the game process has lasted

    static long lastGameStatsStamp;

    // called every loop pass (~1 s): counts the minutes the game process ran
    public static void Tick(string root, bool gameRunning)
    {
        long now = clock.ElapsedMilliseconds;
        double dt = lastTickMs < 0 ? 0 : Math.Min((now - lastTickMs) / 1000.0, 5.0);
        lastTickMs = now;
        if (!gameRunning) { sessionSec = 0; return; }
        sessionSec += dt;
        gameSec += dt;
        // the game wrote new counters: evaluate now, so an in-game popup comes within seconds, not at the next full minute
        try
        {
            string gs = GameStatsFile(root);
            long stamp = gs != null && File.Exists(gs) ? File.GetLastWriteTimeUtc(gs).Ticks : 0;
            if (stamp != 0 && stamp != lastGameStatsStamp)
            {
                bool first = lastGameStatsStamp == 0;
                lastGameStatsStamp = stamp;
                if (!first) Safe(root, null);
            }
        }
        catch (Exception) { }
        if (gameSec < 60) return;
        int n = (int)(gameSec / 60);
        gameSec -= n * 60;
        Safe(root, delegate (State s)
        {
            Inc(s, "play_min", n);
            Inc(s, "no_crash_cur_min", n);
            s.Stats["no_crash_best_min"] = Math.Max(Get(s, "no_crash_best_min"), Get(s, "no_crash_cur_min"));
            s.Stats["session_best_min"] = Math.Max(Get(s, "session_best_min"), (int)(sessionSec / 60));
        });
    }

    static double Get(State s, string k) { double v; return s.Stats.TryGetValue(k, out v) ? v : 0; }
    static void Inc(State s, string k, double by) { s.Stats[k] = Get(s, k) + by; }
    static void Safe(string root, Action<State> change) { try { Mutate(root, change); } catch (Exception) { } }

    // ---------- endpoint ----------

    // GET /gc/local/achievements
    public static string Json(string root)
    {
        State s = null;
        try { Mutate(root, delegate (State x) { s = x; }); } catch (Exception) { }
        if (s == null) s = Load(root);
        Dictionary<string, object> defs0 = null;
        try { defs0 = Defs(root); } catch (Exception) { }
        List<object> groups = new List<object>(), items = new List<object>();
        Dictionary<string, int> done = new Dictionary<string, int>(), total = new Dictionary<string, int>();
        foreach (object o in Arr(defs0, "items"))
        {
            Dictionary<string, object> it = (Dictionary<string, object>)o;
            string id = Str(it, "id"), grp = Str(it, "group");
            string when;
            bool un = s.Unlocked.TryGetValue(id, out when);
            bool secret = it.ContainsKey("secret") && it["secret"] is bool && (bool)it["secret"];
            bool hide = secret && !un;
            double goal = Dbl(it.ContainsKey("goal") ? it["goal"] : null);
            double val = hide ? 0 : Get(s, Str(it, "stat"));
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["id"] = id; r["group"] = grp;
            r["title"] = hide ? "???" : Str(it, "title");
            r["desc"] = hide ? "Секретное достижение" : Str(it, "desc");
            r["secret"] = secret; r["unlocked"] = un; r["when"] = un ? when : "";
            r["icon"] = hide ? "" : Str(it, "icon");
            r["value"] = Num(Math.Min(val, goal)); r["goal"] = Num(goal);
            items.Add(r);
            int c;
            total[grp] = (total.TryGetValue(grp, out c) ? c : 0) + 1;
            if (un) done[grp] = (done.TryGetValue(grp, out c) ? c : 0) + 1;
        }
        foreach (object o in Arr(defs0, "groups"))
        {
            Dictionary<string, object> g = (Dictionary<string, object>)o;
            string id = Str(g, "id");
            int d, t;
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["id"] = id; r["title"] = Str(g, "title");
            r["done"] = done.TryGetValue(id, out d) ? d : 0; r["total"] = total.TryGetValue(id, out t) ? t : 0;
            groups.Add(r);
        }
        Dictionary<string, object> res = new Dictionary<string, object>();
        res["groups"] = groups; res["items"] = items;
        return Js.Serialize(res);
    }

    // ---------- reset ----------

    // the game answers for itself: set by Launcher.Main (tests replace it)
    public static Func<bool> IsGameRunning = delegate () { return false; };

    // POST /gc/local/achievements {"action":"reset"}
    public static string Action(string root, byte[] body)
    {
        Dictionary<string, object> req = null;
        try { req = Js.DeserializeObject(Encoding.UTF8.GetString(body)) as Dictionary<string, object>; } catch (Exception) { }
        if (req == null || Str(req, "action") != "reset") return Js.Serialize(Fail("Неизвестное действие"));
        bool running = false;
        try { running = IsGameRunning(); } catch (Exception) { }
        if (running) return Js.Serialize(Fail("Сначала закрой игру"));
        string backup = "";
        string err = "";
        try
        {
            Mutate(root, delegate (State s)
            {
                string bd = Path.Combine(root, @"GAMMA Coop\achievements_backup");
                string dst = Path.Combine(bd, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                for (int i = 2; Directory.Exists(dst); i++) dst = Path.Combine(bd, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + i);
                Directory.CreateDirectory(dst);
                List<string> files = new List<string>();
                files.Add(StatsFile(root));
                foreach (string sub in new string[] { @"ANOMALY\appdata\savedgames", @"GAMMA\overwrite\appdata\savedgames" })
                    foreach (string n in new string[] { "gc_stats.json", "gc_stats_state.json" })
                        files.Add(Path.Combine(root, sub, n));
                foreach (string f in files)
                {
                    if (!File.Exists(f)) continue;
                    // two game folders hold the same file name: keep the folder in the backup name
                    string tag = f.StartsWith(Path.Combine(root, "GAMMA\\"), StringComparison.OrdinalIgnoreCase) ? "overwrite_" : (f.StartsWith(Path.Combine(root, "ANOMALY\\"), StringComparison.OrdinalIgnoreCase) ? "anomaly_" : "");
                    File.Copy(f, Path.Combine(dst, tag + Path.GetFileName(f)), true);
                    if (f != StatsFile(root)) File.Delete(f);
                }
                s.Stats.Clear(); s.Unlocked.Clear();
                s.Stats["screenshots_base"] = CountScreenshots(root);
                backup = dst;
                string[] all = Directory.GetDirectories(bd);
                Array.Sort(all, StringComparer.Ordinal);
                for (int i = 0; i < all.Length - 5; i++) try { Directory.Delete(all[i], true); } catch (Exception) { }
            }, false);
        }
        catch (Exception e) { err = e.Message; }
        if (backup.Length == 0) return Js.Serialize(Fail(err.Length > 0 ? err : "Не удалось сбросить"));
        Dictionary<string, object> res = Js2(Json(root));
        res["ok"] = true; res["backup"] = backup;
        return Js.Serialize(res);
    }

    static Dictionary<string, object> Fail(string msg)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["ok"] = false; d["error"] = msg;
        return d;
    }

    // ---------- test ----------

    public static int Test(string dir, string realDefs)
    {
        List<string> lines = new List<string>();
        string res;
        try
        {
            dir = Path.GetFullPath(dir);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            if (realDefs != null)
            {
                // the shipped definitions: unique ids, known groups, goals > 0, a stat key everywhere
                Dictionary<string, object> rd = ReadJson(realDefs);
                HashSet<string> gs = new HashSet<string>(), ids = new HashSet<string>();
                foreach (object o in Arr(rd, "groups")) gs.Add(Str((Dictionary<string, object>)o, "id"));
                List<object> ri = Arr(rd, "items");
                Chk(gs.Count >= 13 && ri.Count > 40, "shipped defs: " + gs.Count + " groups, " + ri.Count + " items");
                foreach (object o in ri)
                {
                    Dictionary<string, object> it = (Dictionary<string, object>)o;
                    Chk(ids.Add(Str(it, "id")) && Str(it, "id").Length > 0, "duplicate or empty id " + Str(it, "id"));
                    Chk(gs.Contains(Str(it, "group")), "unknown group in " + Str(it, "id"));
                    Chk(Dbl(it["goal"]) > 0 && Str(it, "stat").Length > 0 && Str(it, "title").Length > 0 && it["secret"] is bool, "bad item " + Str(it, "id"));
                }
                lines.Add("shipped defs ok: " + ri.Count + " items");
            }
            // 1. fake root: small defs + launcher stats + a fake gc_stats.json
            string root = Path.Combine(dir, "root");
            string di = Path.Combine(root, @"GAMMA Coop\app\installer");
            Directory.CreateDirectory(di);
            File.WriteAllText(Path.Combine(di, "achievements.json"),
                "{\"version\":1,\"groups\":[{\"id\":\"a\",\"title\":\"A\"},{\"id\":\"b\",\"title\":\"B\"}],\"items\":["
                + "{\"id\":\"l1\",\"group\":\"a\",\"title\":\"Launches\",\"desc\":\"d1\",\"stat\":\"launches\",\"goal\":2,\"secret\":false,\"icon\":\"ach/l1.png\"},"
                + "{\"id\":\"g1\",\"group\":\"a\",\"title\":\"Revives\",\"desc\":\"d2\",\"stat\":\"game.revives\",\"goal\":50,\"secret\":false},"
                + "{\"id\":\"s1\",\"group\":\"b\",\"title\":\"Hidden\",\"desc\":\"real desc\",\"stat\":\"game.faction_kills.monolith\",\"goal\":5,\"secret\":true,\"icon\":\"ach/s1.png\"},"
                + "{\"id\":\"p1\",\"group\":\"b\",\"title\":\"Photos\",\"desc\":\"d4\",\"stat\":\"screenshots\",\"goal\":2,\"secret\":false}]}", new UTF8Encoding(false));
            Launched(root);
            Dictionary<string, object> j = (Dictionary<string, object>)Js.DeserializeObject(Json(root));
            Dictionary<string, object> l1 = Find(j, "l1");
            Chk(!(bool)l1["unlocked"] && Dbl(l1["value"]) == 1 && Dbl(l1["goal"]) == 2, "l1 after 1 launch");
            Chk(Str(l1, "icon") == "ach/l1.png" && Str(Find(j, "s1"), "icon") == "" && Str(Find(j, "g1"), "icon") == "", "icon pass-through / secret masking");
            Launched(root);
            string when1 = Str(Find(Js2(Json(root)), "l1"), "when");
            Chk(when1.Length > 0 && (bool)Find(Js2(Json(root)), "l1")["unlocked"], "l1 not unlocked at goal");
            Thread.Sleep(1100);
            Launched(root);
            Chk(Str(Find(Js2(Json(root)), "l1"), "when") == when1, "unlock timestamp changed");
            Chk(Dbl(Load(root).Stats["launches"]) == 3, "launches is not 3");
            // in-game popup file: one item for l1, not repeated by the next Tick/Evaluate
            Dictionary<string, object> nj = ReadJson(NotifyFile(root));
            List<object> ni = Arr(nj, "items");
            Chk(nj != null && Dbl(nj["seq"]) == 1 && ni.Count == 1, "gc_notify after the first unlock");
            Dictionary<string, object> n0 = (Dictionary<string, object>)ni[0];
            Chk(Dbl(n0["seq"]) == 1 && Str(n0, "title") == "Launches" && Str(n0, "desc") == "d1" && (bool)n0["secret"] == false, "gc_notify item 1");
            Chk(Str(n0, "id") == "l1" && !n0.ContainsKey("who"), "gc_notify item 1 id / no who");
            Dictionary<string, object> pa = PublicAch(root);
            Chk(pa != null && Dbl(pa["seq"]) == 1 && ((List<object>)pa["recent"]).Count == 1 && Str((Dictionary<string, object>)((List<object>)pa["recent"])[0], "id") == "l1", "PublicAch after l1");

            // 2. game stats merge, secret masking
            string sg = Path.Combine(root, @"ANOMALY\appdata\savedgames");
            Directory.CreateDirectory(sg);
            File.WriteAllText(Path.Combine(sg, "gc_stats.json"), "{\"revives\":20,\"faction_kills\":{\"monolith\":3}}", new UTF8Encoding(false));
            j = Js2(Json(root));
            Dictionary<string, object> g1 = Find(j, "g1"), s1 = Find(j, "s1");
            Chk(Dbl(g1["value"]) == 20 && !(bool)g1["unlocked"], "game.revives not merged");
            Chk(Str(s1, "title") == "???" && Str(s1, "desc") == "Секретное достижение" && Dbl(s1["value"]) == 0 && (bool)s1["secret"] && !(bool)s1["unlocked"], "secret not masked");
            File.WriteAllText(Path.Combine(sg, "gc_stats.json"), "{\"revives\":60,\"faction_kills\":{\"monolith\":5}}", new UTF8Encoding(false));
            j = Js2(Json(root));
            g1 = Find(j, "g1"); s1 = Find(j, "s1");
            Chk((bool)g1["unlocked"] && Dbl(g1["value"]) == 50, "game.revives goal");
            Chk((bool)s1["unlocked"] && Str(s1, "title") == "Hidden" && Str(s1, "desc") == "real desc", "secret not shown after unlock");
            nj = ReadJson(NotifyFile(root)); ni = Arr(nj, "items");
            Chk(Dbl(nj["seq"]) == 3 && ni.Count == 3, "gc_notify after g1 + s1: seq " + Dbl(nj["seq"]));
            Chk(Dbl(((Dictionary<string, object>)ni[1])["seq"]) == 2 && Str((Dictionary<string, object>)ni[1], "title") == "Revives", "gc_notify item 2");
            Chk(Dbl(((Dictionary<string, object>)ni[2])["seq"]) == 3 && Str((Dictionary<string, object>)ni[2], "title") == "Hidden" && (bool)((Dictionary<string, object>)ni[2])["secret"], "gc_notify item 3 (secret)");
            // a game stat that went down (new save) does not lose the best value
            File.WriteAllText(Path.Combine(sg, "gc_stats.json"), "{\"revives\":1}", new UTF8Encoding(false));
            Chk((bool)Find(Js2(Json(root)), "g1")["unlocked"], "unlock lost");

            // 3. screenshots (live) and groups
            string ss = Path.Combine(root, @"ANOMALY\appdata\screenshots");
            Directory.CreateDirectory(ss);
            File.WriteAllText(Path.Combine(ss, "a.png"), "x"); File.WriteAllText(Path.Combine(ss, "b.jpg"), "x"); File.WriteAllText(Path.Combine(ss, "c.txt"), "x");
            j = Js2(Json(root));
            Chk((bool)Find(j, "p1")["unlocked"], "screenshots not counted");
            Chk(Dbl(ReadJson(NotifyFile(root))["seq"]) == 4 && Arr(ReadJson(NotifyFile(root)), "items").Count == 4, "gc_notify after p1");
            Json(root); Json(root);
            Chk(Dbl(ReadJson(NotifyFile(root))["seq"]) == 4, "gc_notify duplicated on a later Evaluate");
            // the file keeps only the last 20 items; the seq keeps growing; no .tmp is left behind
            List<string[]> many = new List<string[]>();
            for (int i = 0; i < 25; i++) many.Add(new string[] { "T" + i + " \"q\" \\ \u00ab\u043f\u0440\u0438\u0432\u0435\u0442\u00bb", "D" + i, "0" });
            AppendNotify(root, many);
            nj = ReadJson(NotifyFile(root)); ni = Arr(nj, "items");
            Chk(Dbl(nj["seq"]) == 29 && ni.Count == 20 && Dbl(((Dictionary<string, object>)ni[0])["seq"]) == 10 && Dbl(((Dictionary<string, object>)ni[19])["seq"]) == 29, "gc_notify keeps 20");
            Chk(Str((Dictionary<string, object>)ni[19], "title") == "T24 \"q\" \\ \u00ab\u043f\u0440\u0438\u0432\u0435\u0442\u00bb", "gc_notify text round trip");
            Chk(!File.Exists(NotifyFile(root) + ".tmp"), "gc_notify.tmp left behind");
            Dictionary<string, object> fi = new Dictionary<string, object>();
            fi["id"] = "zz"; fi["title"] = "Z \"t\""; fi["desc"] = "zd"; fi["secret"] = true;
            NotifyFriend(root, "Bud \"x\"", new List<Dictionary<string, object>>(new Dictionary<string, object>[] { fi }));
            nj = ReadJson(NotifyFile(root)); ni = Arr(nj, "items");
            Dictionary<string, object> nf = (Dictionary<string, object>)ni[19];
            Chk(Dbl(nj["seq"]) == 30 && ni.Count == 20 && Str(nf, "who") == "Bud \"x\"" && Str(nf, "id") == "zz" && Str(nf, "title") == "Z \"t\"" && (bool)nf["secret"], "NotifyFriend who");
            Chk(!((Dictionary<string, object>)ni[18]).ContainsKey("who"), "who leaked to an own item");
            System.Collections.IList gl = (System.Collections.IList)j["groups"];
            Dictionary<string, object> ga = (Dictionary<string, object>)gl[0], gb = (Dictionary<string, object>)gl[1];
            Chk(Dbl(ga["done"]) == 2 && Dbl(ga["total"]) == 2 && Dbl(gb["done"]) == 2 && Dbl(gb["total"]) == 2, "group counters");

            // 4. launcher stats: crashes / no-crash stretch / sync streak
            Crashed(root, 2);
            State st = Load(root);
            Chk(Get(st, "crashes") == 2, "crashes");
            gameSec = 0; lastTickMs = -1;
            sessionSec = 0; gameSec = 125; sessionSec = 125; Tick(root, true);   // 2 minutes
            st = Load(root);
            Chk(Get(st, "session_best_min") == 2, "session_best_min");
            Tick(root, false);
            Chk(sessionSec == 0, "session not reset when the game is closed");
            Chk(Get(st, "play_min") == 2 && Get(st, "no_crash_cur_min") == 2 && Get(st, "no_crash_best_min") == 2, "play minutes");
            Crashed(root, 1);
            st = Load(root);
            Chk(Get(st, "no_crash_cur_min") == 0 && Get(st, "no_crash_best_min") == 2, "no-crash stretch after a crash");
            SyncChecked(root, true); SyncChecked(root, true); SyncChecked(root, false); SyncChecked(root, true);
            st = Load(root);
            Chk(Get(st, "sync_clean_streak") == 1 && Get(st, "sync_clean_best") == 2, "sync streak");

            // 5. a damaged stats.json: the old values come back from .bak, nothing is lost
            File.WriteAllText(StatsFile(root), "{ not json", new UTF8Encoding(false));
            st = Load(root);
            Chk(Get(st, "crashes") >= 2 && st.Unlocked.ContainsKey("l1"), "values lost after a damaged stats.json");
            Chk(File.Exists(StatsFile(root) + ".corrupt"), "damaged file not kept");
            Launched(root);
            Chk(Get(Load(root), "launches") == 4, "stats not written back after recovery");

            // 6. the endpoint over HTTP (same guard as /gc/local/team)
            int port;
            System.Net.Sockets.TcpListener tl = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            tl.Start(); port = ((System.Net.IPEndPoint)tl.LocalEndpoint).Port; tl.Stop();
            SyncServer srv = SyncServer.Start(root, port, delegate (string x) { lines.Add(x); }, true, true, null);
            try
            {
                using (SyncClient.Resp r = SyncClient.Request("127.0.0.1", port, "GET", "/gc/local/achievements", null, 1500, 8000, null, ""))
                    Chk(r.Status == 403, "achievements endpoint without the guard header: " + r.Status);
                using (SyncClient.Resp r = SyncClient.Request("127.0.0.1", port, "GET", "/gc/local/achievements", null, 1500, 8000, null, "X-GC-Local: 1\r\n"))
                {
                    Chk(r.Status == 200, "achievements endpoint " + r.Status);
                    using (MemoryStream ms = new MemoryStream())
                    {
                        r.S.CopyTo(ms);
                        string body = Encoding.UTF8.GetString(ms.ToArray());
                        Dictionary<string, object> hj = (Dictionary<string, object>)Js.DeserializeObject(body);
                        Chk(((System.Collections.IList)hj["items"]).Count == 4 && ((System.Collections.IList)hj["groups"]).Count == 2, "endpoint shape");
                        lines.Add("endpoint: " + body);
                    }
                }
                // 7. reset: refused while the game runs, otherwise backup + everything cleared
                string sgd = Path.Combine(root, @"ANOMALY\appdata\savedgames");
                File.WriteAllText(Path.Combine(sgd, "gc_stats.json"), "{\"revives\":60}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(sgd, "gc_stats_state.json"), "{\"x\":1}", new UTF8Encoding(false));
                Func<string, Dictionary<string, object>> post = delegate (string b)
                {
                    using (SyncClient.Resp r = SyncClient.Request("127.0.0.1", port, "POST", "/gc/local/achievements", Encoding.UTF8.GetBytes(b), 1500, 8000, null, "X-GC-Local: 1\r\n"))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        Chk(r.Status == 200, "reset status " + r.Status);
                        r.S.CopyTo(ms);
                        return Js2(Encoding.UTF8.GetString(ms.ToArray()));
                    }
                };
                bool fakeGame = true;
                IsGameRunning = delegate () { return fakeGame; };
                Dictionary<string, object> rr = post("{\"action\":\"reset\"}");
                Chk(!(bool)rr["ok"] && Str(rr, "error") == "Сначала закрой игру", "reset not refused while the game runs");
                Chk(File.Exists(Path.Combine(sgd, "gc_stats.json")) && Get(Load(root), "launches") == 4, "refused reset changed something");
                fakeGame = false;
                rr = post("{\"action\":\"reset\"}");
                Chk((bool)rr["ok"], "reset failed: " + Str(rr, "error"));
                string bk = Str(rr, "backup");
                Chk(Directory.Exists(bk) && File.Exists(Path.Combine(bk, "stats.json")) && File.Exists(Path.Combine(bk, "anomaly_gc_stats.json")) && File.Exists(Path.Combine(bk, "anomaly_gc_stats_state.json")), "backup files missing in " + bk);
                Chk(!File.Exists(Path.Combine(sgd, "gc_stats.json")) && !File.Exists(Path.Combine(sgd, "gc_stats_state.json")), "game files not deleted");
                st = Load(root);
                Chk(st.Unlocked.Count == 0 && Get(st, "screenshots_base") == 2 && !st.Unlocked.ContainsKey("l1") && Get(st, "launches") == 0 && Get(st, "crashes") == 0 && !st.Stats.ContainsKey("game.revives"), "stats not cleared: " + st.Unlocked.Count);
                Chk(Dbl(Find(rr, "l1")["value"]) == 0 && !(bool)Find(rr, "g1")["unlocked"], "reply is not the fresh achievements");
                // the 2 old screenshots are the zero point now; a new one counts
                File.WriteAllText(Path.Combine(root, @"ANOMALY\appdata\screenshots\d.png"), "x");
                Chk(Dbl(Find(Js2(Json(root)), "p1")["value"]) == 1, "screenshots after reset: only new ones count");
                for (int i = 0; i < 6; i++) { Thread.Sleep(1100); post("{\"action\":\"reset\"}"); }
                Chk(Directory.GetDirectories(Path.Combine(root, @"GAMMA Coop\achievements_backup")).Length == 5, "backups not limited to 5");
            }
            finally { srv.Stop(); }
            res = "ACHTEST OK";
        }
        catch (Exception e) { res = "ACHTEST FAIL: " + e.Message; }
        try { File.WriteAllText(Path.Combine(dir, "achtest_result.txt"), res + "\r\n" + string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false)); }
        catch (Exception) { }
        return res == "ACHTEST OK" ? 0 : 1;
    }

    static void Chk(bool ok, string what) { if (!ok) throw new Exception(what); }
    static Dictionary<string, object> Js2(string s) { return (Dictionary<string, object>)Js.DeserializeObject(s); }

    static Dictionary<string, object> Find(Dictionary<string, object> j, string id)
    {
        foreach (object o in (System.Collections.IList)j["items"])
        {
            Dictionary<string, object> d = (Dictionary<string, object>)o;
            if (Str(d, "id") == id) return d;
        }
        throw new Exception("item not found: " + id);
    }
}
