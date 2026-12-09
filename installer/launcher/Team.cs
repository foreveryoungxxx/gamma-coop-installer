// GAMMA Coop team: the host creates a team, friends knock (heartbeat + conflict report), the window reads /gc/local/team.
// Compiled into GAMMA Coop.exe together with Launcher.cs (SyncServer calls TeamNode; NetDaemon = `GAMMA Coop.exe --net`; TeamTest = `--teamtest <dir>`).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// ---------- conflict check (friend side): his mods against the host's current build ----------

static class TeamCheck
{
    public const string BinGroup = "Движок (anomaly/bin)", GdGroup = "Anomaly gamedata";

    static string Norm(string s) { return s.Replace('\\', '/').ToLowerInvariant(); }

    // 1 = critical .. 4 = only for you; rel = path inside the mod (or "gamedata/..." / "bin/..." for the engine groups)
    public static int Sev(string rel)
    {
        string p = Norm(rel);
        if (p.StartsWith("bin/", StringComparison.Ordinal) || p.StartsWith("anomaly/bin/", StringComparison.Ordinal)) return 1;
        if (p.EndsWith(".script", StringComparison.Ordinal) || p.EndsWith(".dll", StringComparison.Ordinal)) return 1;
        if (!p.StartsWith("gamedata/", StringComparison.Ordinal)) return 4;
        string g = p.Substring(9);
        if (g.StartsWith("scripts/", StringComparison.Ordinal) || g.StartsWith("spawns/", StringComparison.Ordinal) || g.StartsWith("levels/", StringComparison.Ordinal) || g.StartsWith("ai/", StringComparison.Ordinal)) return 1;
        if (g.StartsWith("configs/text/", StringComparison.Ordinal) || g.StartsWith("configs/ui/", StringComparison.Ordinal)) return 3;
        if (g.StartsWith("configs/", StringComparison.Ordinal)) return 1;
        if (g.StartsWith("meshes/", StringComparison.Ordinal) || g.StartsWith("anims/", StringComparison.Ordinal)) return 2;
        if (g.StartsWith("sounds/", StringComparison.Ordinal)) return 3;
        return 4;
    }

    // manifest path -> group (mod name) and the path inside it; false = not a game file
    static bool Group(string path, out string group, out string rel)
    {
        group = rel = null;
        if (path.StartsWith("mods/", StringComparison.Ordinal))
        {
            int k = path.IndexOf('/', 5);
            if (k < 0) return false;
            group = path.Substring(5, k - 5); rel = path.Substring(k + 1);
            return group.Length > 0 && rel.Length > 0;
        }
        if (path.StartsWith("anomaly/bin/", StringComparison.Ordinal)) { group = BinGroup; rel = "bin/" + path.Substring(12); return true; }
        if (path.StartsWith("anomaly/gamedata/", StringComparison.Ordinal)) { group = GdGroup; rel = "gamedata/" + path.Substring(17); return true; }
        return false;
    }

    class Agg
    {
        public int Count, Worst = 5;
        public string Example = "";
        public int Missing;
        public void Add(string rel, string shown, bool missing)
        {
            Count++;
            if (missing) Missing++;
            int s = Sev(rel);
            if (s < Worst) { Worst = s; Example = shown; }
        }
    }

    public static Dictionary<string, object> Item(int sev, string mod, string kind, int files, string example, string fix)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["sev"] = sev; d["mod"] = mod; d["kind"] = kind; d["files"] = files; d["example"] = example; d["fix"] = fix;
        return d;
    }

    public static void SortItems(List<object> items)
    {
        items.Sort(delegate (object a, object b)
        {
            Dictionary<string, object> x = (Dictionary<string, object>)a, y = (Dictionary<string, object>)b;
            int c = ((int)x["sev"]).CompareTo((int)y["sev"]);
            return c != 0 ? c : string.Compare((string)x["mod"], (string)y["mod"], StringComparison.OrdinalIgnoreCase);
        });
    }

    public static int[] Counts(List<object> items)
    {
        int[] c = new int[4];
        foreach (object o in items)
        {
            int s = (int)((Dictionary<string, object>)o)["sev"];
            if (s >= 1 && s <= 4) c[s - 1]++;
        }
        return c;
    }

    public static Dictionary<string, object> Report(string hostBuildId, List<object> items, string error)
    {
        Dictionary<string, object> r = new Dictionary<string, object>();
        r["checked"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        r["hostBuildId"] = hostBuildId; r["conflicts"] = items; r["error"] = error;
        r["counts"] = new List<object>(Array.ConvertAll(Counts(items), delegate (int i) { return (object)i; }));
        return r;
    }

    // null = cancelled. Throws when the host cannot be read.
    public static Dictionary<string, object> Check(string root, string host, int port, Func<bool> cancelled, Action<string> log)
    {
        byte[] mb = SyncClient.GetBytes(host, port, "/gc/manifest", 1500, 15000, 60000, 200L * 1024 * 1024);
        Dictionary<string, object> man = SyncNet.ParseManifest(mb);
        string hostBuild = SyncNet.Str(man, "buildId");
        List<ManFile> files = SyncNet.Files(man);

        string profile, err;
        List<string> enabledList = SyncCheck.FriendEnabled(root, out profile, out err);
        if (enabledList == null) return Report(hostBuild, new List<object>(), err);
        HashSet<string> enabled = new HashSet<string>(enabledList, StringComparer.OrdinalIgnoreCase);

        long nb;
        HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);
        List<string> needed = SyncClient.DiffFiles(root, files, null, cancelled, missing, out nb);
        if (needed == null) return null;
        HashSet<string> neededSet = new HashSet<string>(needed, StringComparer.Ordinal);

        Dictionary<string, Agg> all = new Dictionary<string, Agg>(StringComparer.OrdinalIgnoreCase), diff = new Dictionary<string, Agg>(StringComparer.OrdinalIgnoreCase);
        foreach (ManFile f in files)
        {
            string g, rel;
            if (!Group(f.Path, out g, out rel)) continue;
            Agg a;
            if (!all.TryGetValue(g, out a)) { a = new Agg(); all[g] = a; }
            a.Add(rel, f.Path, false);
            if (neededSet.Contains(f.Path))
            {
                if (!diff.TryGetValue(g, out a)) { a = new Agg(); diff[g] = a; }
                a.Add(rel, f.Path, missing.Contains(f.Path));
            }
        }

        List<object> items = new List<object>();
        string modsDir = Path.Combine(root, @"GAMMA\mods");
        foreach (KeyValuePair<string, Agg> kv in all)
        {
            string mod = kv.Key;
            Agg a = kv.Value, d;
            bool real = mod != BinGroup && mod != GdGroup;
            if (real)
            {
                if (!Directory.Exists(SyncCheck.Lp(Path.GetFullPath(Path.Combine(modsDir, mod))))) { items.Add(Item(a.Worst, mod, "нет мода", a.Count, a.Example, "update")); continue; }
                if (!enabled.Contains(mod)) { items.Add(Item(a.Worst, mod, "мод выключен", a.Count, a.Example, "update")); continue; }
            }
            if (diff.TryGetValue(mod, out d))
                items.Add(Item(d.Worst, mod, d.Missing == d.Count ? "нет файлов" : "файлы отличаются", d.Count, d.Example, "update"));
        }

        // enabled here, absent from the host's build
        foreach (string mod in enabledList)
        {
            if (all.ContainsKey(mod) || mod == SyncCheck.McmModName || mod == SyncCheck.CoopMcmMod) continue;
            string dir = Path.Combine(modsDir, mod);
            if (!Directory.Exists(dir)) continue;
            Agg a = new Agg();
            try
            {
                DirectoryInfo di = new DirectoryInfo(SyncCheck.Lp(Path.GetFullPath(dir)));
                string pre = di.FullName.TrimEnd('\\') + "\\";
                foreach (FileInfo fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    string rel = fi.FullName.Substring(pre.Length);
                    if (SyncCheck.Noise(mod, rel)) continue;
                    a.Add(rel, rel.Replace('\\', '/'), false);
                }
            }
            catch (Exception) { }
            if (a.Count > 0) items.Add(Item(a.Worst, mod, "лишний мод", a.Count, a.Example, "disable"));
        }
        SortItems(items);
        log("team: conflict check against " + host + ":" + port + " - " + items.Count + " items");
        return Report(hostBuild, items, "");
    }
}

// ---------- team state: host (team.json, members, reports) or friend (team_member.json, heartbeat, check) ----------

// what the player is doing in the game: gc_stats.script writes gc_status.json (level id, faction id, hp %, invictus flag) every 5 s;
// a stale file (game closed / on the menu) means "unknown" = an empty detail
static class GameStatus
{
    // what goes to the team: the game detail (only while inGame) + our own recent unlocks (detail["ach"], whenever there are any)
    public static Dictionary<string, object> Detail(string root, bool inGame)
    {
        Dictionary<string, object> r = inGame ? Detail(root) : new Dictionary<string, object>();
        Dictionary<string, object> a = CleanAch(Achievements.PublicAch(root));
        if (a != null) r["ach"] = a;
        return r;
    }

    public static Dictionary<string, object> Detail(string root)
    {
        Dictionary<string, object> r = new Dictionary<string, object>();
        try
        {
            string best = null;
            DateTime bt = DateTime.MinValue;
            foreach (string p in new string[] { Path.Combine(root, @"ANOMALY\appdata\savedgames\gc_status.json"), Path.Combine(root, @"GAMMA\overwrite\appdata\savedgames\gc_status.json") })
            {
                if (!File.Exists(p)) continue;
                DateTime t = File.GetLastWriteTimeUtc(p);
                if (best == null || t > bt) { best = p; bt = t; }
            }
            if (best == null || (DateTime.UtcNow - bt).TotalSeconds > 20) return r;
            Dictionary<string, object> d = SyncNet.Js.DeserializeObject(File.ReadAllText(best, new UTF8Encoding(false))) as Dictionary<string, object>;
            if (d == null) return r;
            return Clean(d);
        }
        catch (Exception) { return r; }
    }

    // the shape that travels over the network: level + Russian names are filled in here, everything clipped
    public static Dictionary<string, object> Clean(Dictionary<string, object> d) { return Clean(d, true); }

    // game = false keeps only "ach" (the player is not in the game, but his unlocks still travel)
    public static Dictionary<string, object> Clean(Dictionary<string, object> d, bool game)
    {
        Dictionary<string, object> r = new Dictionary<string, object>();
        if (d == null) return r;
        if (game) CleanGame(d, r);
        Dictionary<string, object> a = CleanAch(d.ContainsKey("ach") ? d["ach"] as Dictionary<string, object> : null);
        if (a != null) r["ach"] = a;
        return r;
    }

    public static long Lng(object o)
    {
        long v;
        return o != null && long.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
    }

    // {"seq": n, "recent": [{"seq","id","title","desc","secret"} x <= 5]}; null when empty or malformed
    static Dictionary<string, object> CleanAch(Dictionary<string, object> a)
    {
        if (a == null) return null;
        long seq = Lng(a.ContainsKey("seq") ? a["seq"] : null);
        System.Collections.IEnumerable en = a.ContainsKey("recent") ? a["recent"] as System.Collections.IEnumerable : null;
        if (seq <= 0 || seq > 100000 || en == null || a["recent"] is string) return null;
        List<object> recent = new List<object>();
        foreach (object o in en)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) continue;
            string id = TeamNode.Clean(SyncNet.Str(d, "id"), 40), title = TeamNode.Clean(SyncNet.Str(d, "title"), 80);
            long s = Lng(d.ContainsKey("seq") ? d["seq"] : null);
            if (id.Length == 0 || title.Length == 0 || s <= 0 || s > 100000) continue;
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["seq"] = s; r["id"] = id; r["title"] = title; r["desc"] = TeamNode.Clean(SyncNet.Str(d, "desc"), 200);
            r["secret"] = d.ContainsKey("secret") && d["secret"] is bool && (bool)d["secret"];
            recent.Add(r);
            if (recent.Count >= 5) break;
        }
        Dictionary<string, object> res = new Dictionary<string, object>();
        res["seq"] = seq; res["recent"] = recent;
        return res;
    }

    static void CleanGame(Dictionary<string, object> d, Dictionary<string, object> r)
    {
        string level = TeamNode.Clean(SyncNet.Str(d, "level"), 40), fac = TeamNode.Clean(SyncNet.Str(d, "faction"), 24);
        if (level.Length == 0 && fac.Length == 0) return;
        string ln, fn;
        if (!Launcher.Locations.TryGetValue(level, out ln)) ln = TeamNode.Clean(SyncNet.Str(d, "levelName"), 48);
        if (ln.Length == 0) ln = level;
        if (!Launcher.Factions.TryGetValue(fac, out fn)) fn = fac;
        double hp = -1;
        try { if (d.ContainsKey("hp") && d["hp"] != null) hp = Convert.ToDouble(d["hp"], CultureInfo.InvariantCulture); } catch (Exception) { }
        r["level"] = level; r["levelName"] = ln; r["faction"] = fac; r["factionName"] = fn;
        r["hp"] = hp < 0 ? -1 : (int)Math.Min(100, Math.Round(hp));
        r["invictus"] = d.ContainsKey("invictus") && d["invictus"] is bool && (bool)d["invictus"];
    }
}

class TeamNode
{
    class Mem
    {
        public string Id = "", Nick = "", Ip = "", State = "pending", Added = "", Status = "", App = "", BuildId = "", ReportHash = "";
        public DateTime LastSeen = DateTime.MinValue;
        public Dictionary<string, object> Report;
        public int[] Counts = new int[4];
        public Dictionary<string, object> Detail = new Dictionary<string, object>();
    }

    readonly string root;
    readonly Action<string> log;
    readonly Func<bool> mo, game;
    readonly object lk = new object(), knockLock = new object();
    readonly AutoResetEvent knockEvent = new AutoResetEvent(false), checkEvent = new AutoResetEvent(false);
    public SyncServer Server;
    public DateTime LastLocal = DateTime.UtcNow;

    // host
    string teamName, teamCreated = "";
    readonly List<Mem> members = new List<Mem>();
    List<object> hostDrift = new List<object>();
    string hostDriftChecked = "";

    // friend
    string myId = "", memHost = "";
    bool memJoined = true;
    HostProbe autoHost;
    string meState = "searching", meTeam = "", meHostNick = "", lastHostBuild = "", acceptedHash = "";
    object meRoster;
    Dictionary<string, object> myReport;
    bool checking;
    string uState = "none", uText = "", uZip = "";
    double uFrac;

    public TeamNode(string root, Action<string> log, Func<bool> moRunning, Func<bool> gameRunning)
    {
        this.root = root; this.log = log; mo = moRunning; game = gameRunning;
        LoadTeam();
        LoadMember();
        if (!memJoined) meState = "none";
    }

    // ---------- helpers ----------

    public static string Clean(string s, int max)
    {
        if (s == null) return "";
        StringBuilder sb = new StringBuilder();
        foreach (char c in s) if (!char.IsControl(c)) sb.Append(c);
        string r = sb.ToString().Trim();
        if (r.Length > max) r = r.Substring(0, max).Trim();
        return r;
    }

    static string Str(Dictionary<string, object> d, string k) { return SyncNet.Str(d, k); }
    static Dictionary<string, object> Obj(string json) { return SyncNet.Js.DeserializeObject(json) as Dictionary<string, object>; }
    static string Now() { return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture); }
    static string CoopFile(string root, string name) { return Path.Combine(Path.Combine(root, "GAMMA Coop"), name); }

    static void WriteText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, text, new UTF8Encoding(false));
    }

    static bool ValidId(string id)
    {
        if (id.Length == 0 || id.Length > 40) return false;
        foreach (char c in id) if (!(char.IsLetterOrDigit(c) && c < 128) && c != '-') return false;
        return true;
    }

    static int Int(object o, int def)
    {
        int v;
        return o != null && int.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
    }

    static string Sha1Hex(string s)
    {
        using (SHA1 h = SHA1.Create()) return SyncNet.Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s)));
    }

    // order: launcher.json "nick" (set by hand) -> the xrRazom co-op name from the game's user.ltx -> the Windows user
    public static string NickInfo(string root, out string source)
    {
        try
        {
            string f = CoopFile(root, "launcher.json");
            if (File.Exists(f))
            {
                string n = Clean(Str(Obj(File.ReadAllText(f, Encoding.UTF8)), "nick"), 32);
                if (n.Length > 0) { source = "manual"; return n; }
            }
        }
        catch (Exception) { }
        string x = XrrNick(root);
        if (x.Length > 0) { source = "xrrazom"; return x; }
        source = "windows";
        string u = Clean(Environment.UserName, 32);
        return u.Length > 0 ? u : "player";
    }

    // xrRazom keeps the co-op nickname in the engine console variable xrr_player_name, saved as a line of user.ltx on game exit
    // (the game's appdata is ANOMALY\appdata; GAMMA\overwrite\appdata is the MO2 fallback); the newest file wins
    static string XrrNick(string root)
    {
        string best = "";
        DateTime bt = DateTime.MinValue;
        foreach (string p in new string[] { Path.Combine(root, @"ANOMALY\appdata\user.ltx"), Path.Combine(root, @"GAMMA\overwrite\appdata\user.ltx") })
        {
            try
            {
                if (!File.Exists(p)) continue;
                DateTime t = File.GetLastWriteTimeUtc(p);
                if (best.Length > 0 && t <= bt) continue;
                foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    if (!line.StartsWith("xrr_player_name", StringComparison.Ordinal)) continue;
                    string v = Clean(line.Substring(15), 32);
                    if (v.Length > 0 && line.Length > 15 && char.IsWhiteSpace(line[15])) { best = v; bt = t; }
                    break;
                }
            }
            catch (Exception) { }
        }
        return best;
    }

    public string Nick() { string s; return NickInfo(root, out s); }

    void SetNick(string nick)
    {
        nick = Clean(nick, 32);
        if (nick.Length == 0) return;
        string f = CoopFile(root, "launcher.json");
        Dictionary<string, object> d = null;
        try { if (File.Exists(f)) d = Obj(File.ReadAllText(f, Encoding.UTF8)); } catch (Exception) { }
        if (d == null) d = new Dictionary<string, object>();
        d["nick"] = nick;
        WriteText(f, SyncNet.Js.Serialize(d));
    }

    string Status()
    {
        try { if (game()) return "game"; if (mo()) return "mo2"; } catch (Exception) { }
        return "idle";
    }

    bool IsHost() { return SyncNet.IsHost(root); }

    // ---------- persistence ----------

    void LoadTeam()
    {
        try
        {
            string f = CoopFile(root, "team.json");
            if (!File.Exists(f)) return;
            Dictionary<string, object> d = Obj(File.ReadAllText(f, Encoding.UTF8));
            if (d == null) return;
            teamName = Clean(Str(d, "name"), 48); teamCreated = Str(d, "created");
            System.Collections.IEnumerable en = d.ContainsKey("members") ? d["members"] as System.Collections.IEnumerable : null;
            if (en != null)
                foreach (object o in en)
                {
                    Dictionary<string, object> m = o as Dictionary<string, object>;
                    if (m == null || !ValidId(Str(m, "id"))) continue;
                    Mem x = new Mem();
                    x.Id = Str(m, "id"); x.Nick = Clean(Str(m, "nick"), 32); x.Ip = Clean(Str(m, "ip"), 45); x.Added = Str(m, "added");
                    string st = Str(m, "state");
                    x.State = st == "member" || st == "rejected" ? st : "pending";
                    members.Add(x);
                }
            if (teamName.Length == 0) { teamName = null; members.Clear(); }
        }
        catch (Exception e) { log("team: team.json: " + e.Message); }
    }

    // call under lk
    void SaveTeam()
    {
        try
        {
            string f = CoopFile(root, "team.json");
            if (teamName == null) { if (File.Exists(f)) File.Delete(f); return; }
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["name"] = teamName; d["created"] = teamCreated;
            List<object> l = new List<object>();
            foreach (Mem m in members)
            {
                Dictionary<string, object> x = new Dictionary<string, object>();
                x["id"] = m.Id; x["nick"] = m.Nick; x["ip"] = m.Ip; x["state"] = m.State; x["added"] = m.Added;
                l.Add(x);
            }
            d["members"] = l;
            WriteText(f, SyncNet.Js.Serialize(d));
        }
        catch (Exception e) { log("team: cannot save team.json: " + e.Message); }
    }

    void LoadMember()
    {
        try
        {
            string f = CoopFile(root, "team_member.json");
            if (File.Exists(f))
            {
                Dictionary<string, object> d = Obj(File.ReadAllText(f, Encoding.UTF8));
                if (d != null)
                {
                    myId = Str(d, "id"); memHost = Clean(Str(d, "host"), 64);
                    object j; memJoined = !(d.TryGetValue("joined", out j) && j is bool && !(bool)j);
                }
            }
        }
        catch (Exception e) { log("team: team_member.json: " + e.Message); }
        if (!ValidId(myId))
        {
            myId = Guid.NewGuid().ToString();
            if (!IsHost()) SaveMember();
        }
    }

    void SaveMember()
    {
        try
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = myId; d["host"] = memHost; d["joined"] = memJoined;
            WriteText(CoopFile(root, "team_member.json"), SyncNet.Js.Serialize(d));
        }
        catch (Exception e) { log("team: cannot save team_member.json: " + e.Message); }
    }

    // ---------- JSON from the network: clipped copies ----------

    static List<object> CleanConflicts(object o)
    {
        List<object> l = new List<object>();
        System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
        if (en == null || o is string) return l;
        foreach (object x in en)
        {
            Dictionary<string, object> d = x as Dictionary<string, object>;
            if (d == null) continue;
            int sev = Int(d.ContainsKey("sev") ? d["sev"] : null, 4);
            if (sev < 1) sev = 1; if (sev > 4) sev = 4;
            l.Add(TeamCheck.Item(sev, Clean(Str(d, "mod"), 200), Clean(Str(d, "kind"), 40), Math.Max(0, Int(d.ContainsKey("files") ? d["files"] : null, 0)), Clean(Str(d, "example"), 300), Clean(Str(d, "fix"), 16)));
            if (l.Count >= 2000) break;
        }
        return l;
    }

    static Dictionary<string, object> CleanReport(object o)
    {
        Dictionary<string, object> d = o as Dictionary<string, object>;
        if (d == null) return null;
        List<object> items = CleanConflicts(d.ContainsKey("conflicts") ? d["conflicts"] : null);
        TeamCheck.SortItems(items);
        Dictionary<string, object> r = TeamCheck.Report(Clean(Str(d, "hostBuildId"), 64), items, Clean(Str(d, "error"), 300));
        r["checked"] = Clean(Str(d, "checked"), 40);
        return r;
    }

    static List<object> CleanRoster(object o)
    {
        List<object> l = new List<object>();
        System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
        if (en == null || o is string) return l;
        foreach (object x in en)
        {
            Dictionary<string, object> d = x as Dictionary<string, object>;
            if (d == null) continue;
            Dictionary<string, object> r = new Dictionary<string, object>();
            r["nick"] = Clean(Str(d, "nick"), 32); r["status"] = Clean(Str(d, "status"), 8); r["app"] = Clean(Str(d, "app"), 32);
            r["online"] = d.ContainsKey("online") && d["online"] is bool && (bool)d["online"];
            List<object> c = new List<object>();
            System.Collections.IEnumerable ce = d.ContainsKey("counts") ? d["counts"] as System.Collections.IEnumerable : null;
            if (ce != null) foreach (object v in ce) { c.Add(Int(v, 0)); if (c.Count >= 4) break; }
            while (c.Count < 4) c.Add(0);
            r["counts"] = c;
            r["detail"] = GameStatus.Clean(d.ContainsKey("detail") ? d["detail"] as Dictionary<string, object> : null);
            l.Add(r);
            if (l.Count >= 64) break;
        }
        return l;
    }

    // ---------- host side ----------

    public string AugmentInfo(string infoJson)
    {
        try
        {
            Dictionary<string, object> d = Obj(infoJson);
            lock (lk) d["team"] = teamName ?? "";
            d["hostNick"] = Nick();
            return SyncNet.Js.Serialize(d);
        }
        catch (Exception) { return infoJson; }
    }

    static Dictionary<string, object> Reply(string state)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["state"] = state;
        return d;
    }

    static List<object> CountsList(int[] c)
    {
        List<object> l = new List<object>();
        foreach (int i in c) l.Add(i);
        return l;
    }

    static int[] HostCounts(List<object> items) { return TeamCheck.Counts(items); }

    // POST /gc/team/knock; null = this PC is not a host
    public string Knock(IPAddress remote, byte[] body)
    {
        if (!IsHost()) return null;
        Dictionary<string, object> d = Obj(new UTF8Encoding(false).GetString(body));
        if (d == null) throw new FormatException("bad knock");
        string id = Str(d, "id");
        if (!ValidId(id)) throw new FormatException("bad id");
        string nick = Clean(Str(d, "nick"), 32);
        if (nick.Length == 0) nick = "player";
        string ip = remote.ToString();
        string hostBuild = Server != null ? Server.BuildIdOrEmpty() : "";
        string hostNick = Nick(), hostStatus = Status();
        lock (lk)
        {
            if (teamName == null) return SyncNet.Js.Serialize(Reply("noteam"));
            Mem m = null;
            foreach (Mem x in members) if (x.Id == id) { m = x; break; }
            if (m == null)
            {
                int pending = 0;
                foreach (Mem x in members) if (x.State == "pending") pending++;
                if (pending >= 16) return SyncNet.Js.Serialize(Reply("full"));
                m = new Mem(); m.Id = id; m.Added = Now();
                members.Add(m);
                log("team: new request from " + nick + " (" + ip + ")");
            }
            m.Nick = nick; m.Ip = ip;
            if (m.State == "rejected") { SaveTeam(); return SyncNet.Js.Serialize(Reply("rejected")); }
            if (m.State == "pending")
            {
                SaveTeam();
                Dictionary<string, object> p = Reply("pending"); p["team"] = teamName;
                return SyncNet.Js.Serialize(p);
            }
            m.LastSeen = DateTime.UtcNow;
            string st = Clean(Str(d, "status"), 8);
            m.Status = st == "mo2" || st == "game" ? st : "idle";
            m.App = Clean(Str(d, "app"), 32); m.BuildId = Clean(Str(d, "buildId"), 64);
            m.Detail = GameStatus.Clean(d.ContainsKey("detail") ? d["detail"] as Dictionary<string, object> : null, m.Status == "game");
            ObserveAch(m.Nick, m.Detail);
            string hash = Clean(Str(d, "reportHash"), 64);
            bool need = false;
            Dictionary<string, object> rep = d.ContainsKey("report") ? CleanReport(d["report"]) : null;
            if (rep != null)
            {
                m.Report = rep; m.ReportHash = hash; m.Counts = TeamCheck.Counts((List<object>)rep["conflicts"]);
                try { WriteText(CoopFile(root, @"team_reports\" + m.Id + ".json"), SyncNet.Js.Serialize(rep)); } catch (Exception) { }
            }
            else if (hash.Length > 0 && hash != m.ReportHash) need = true;
            Dictionary<string, object> r = Reply("member");
            r["team"] = teamName; r["hostNick"] = hostNick; r["hostBuildId"] = hostBuild;
            if (need) r["needReport"] = true;
            List<object> roster = new List<object>();
            roster.Add(RosterEntry(hostNick, hostStatus, true, AppInfo.Version, HostCounts(hostDrift), GameStatus.Detail(root, hostStatus == "game")));
            foreach (Mem x in members)
                if (x.State == "member") roster.Add(RosterEntry(x.Nick, x.Status, Online(x), x.App, x.Counts, Online(x) ? x.Detail : null));
            r["roster"] = roster;
            return SyncNet.Js.Serialize(r);
        }
    }

    // other members' unlocks -> popups. The first sight of a member (since this process started) is only a baseline; never for ourselves.
    readonly Dictionary<string, long> achSeen = new Dictionary<string, long>();

    void ObserveAch(string nick, Dictionary<string, object> detail)
    {
        try
        {
            if (nick == null || nick.Length == 0 || detail == null || nick == Nick()) return;
            Dictionary<string, object> a = detail.ContainsKey("ach") ? detail["ach"] as Dictionary<string, object> : null;
            long seq = a != null ? GameStatus.Lng(a["seq"]) : 0, seen;
            List<Dictionary<string, object>> fresh = new List<Dictionary<string, object>>();
            lock (achSeen)
            {
                if (!achSeen.TryGetValue(nick, out seen) || seq < seen) { achSeen[nick] = seq; return; }
                if (seq == seen) return;
                achSeen[nick] = seq;
                foreach (object o in (List<object>)a["recent"]) { Dictionary<string, object> it = (Dictionary<string, object>)o; if (GameStatus.Lng(it["seq"]) > seen) fresh.Add(it); }
            }
            if (fresh.Count > 0) { Achievements.NotifyFriend(root, nick, fresh); log("team: " + nick + " unlocked " + fresh.Count + " achievement(s)"); }
        }
        catch (Exception) { }
    }

    static bool Online(Mem m) { return (DateTime.UtcNow - m.LastSeen).TotalSeconds < 45; }

    static Dictionary<string, object> RosterEntry(string nick, string status, bool online, string app, int[] counts, Dictionary<string, object> detail)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["nick"] = nick; d["status"] = status; d["online"] = online; d["app"] = app; d["counts"] = CountsList(counts);
        d["detail"] = detail ?? new Dictionary<string, object>();
        return d;
    }

    // the host's own drift (its mods against its last saved build), in the shape of conflict items
    public void RefreshHostDrift()
    {
        SyncResult r = SyncCheck.Run(root);
        List<object> items = new List<object>();
        foreach (SyncProblem p in r.Problems)
            items.Add(TeamCheck.Item(p.Example.Length > 0 ? TeamCheck.Sev(p.Example) : 1, Clean(p.Mod, 200), Clean(p.Kind, 40), p.Example.Length > 0 ? 1 : 0, Clean(p.Example, 300), "rebuild"));
        TeamCheck.SortItems(items);
        lock (lk) { hostDrift = items; hostDriftChecked = Now(); }
    }

    // ---------- friend side ----------

    static bool SplitHost(string h, out string host, out int port)
    {
        host = h; port = SyncNet.DefaultPort;
        h = h.Trim();
        if (h.Length == 0) return false;
        int k = h.LastIndexOf(':');
        int p;
        if (k > 0 && int.TryParse(h.Substring(k + 1), out p)) { host = h.Substring(0, k); port = p; }
        else host = h;
        return host.Length > 0;
    }

    HostProbe ResolveHost()
    {
        string h;
        HostProbe a;
        lock (lk) { h = memHost; a = autoHost; }
        if (h.Length > 0)
        {
            HostProbe p = new HostProbe();
            if (!SplitHost(h, out p.Host, out p.Port)) return null;
            return p;
        }
        if (a != null) return a;
        a = SyncClient.FindHost(root, log);
        lock (lk) autoHost = a;
        return a;
    }

    static byte[] Post(HostProbe hp, string path, byte[] body)
    {
        using (SyncClient.Resp r = SyncClient.Request(hp.Host, hp.Port, "POST", path, body, 1500, 8000, null))
        {
            if (r.Status != 200) throw new IOException("хост ответил " + r.Status);
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[65536];
                int n;
                while ((n = r.S.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > 1024 * 1024) throw new IOException("ответ хоста слишком большой");
                }
                return ms.ToArray();
            }
        }
    }

    static string ReportHash(Dictionary<string, object> rep)
    {
        return Sha1Hex(SyncNet.Js.Serialize(rep["conflicts"]) + "|" + Str(rep, "hostBuildId") + "|" + Str(rep, "error"));
    }

    // one heartbeat; also what "join" does at once
    public void KnockNow()
    {
        lock (knockLock)
        {
            if (IsHost()) return;
            Dictionary<string, object> rep;
            lock (lk)
            {
                if (!memJoined) { meState = "none"; return; }
                if (meState == "none") meState = "searching";
                rep = myReport;
            }
            try
            {
                HostProbe hp = ResolveHost();
                if (hp == null) { lock (lk) meState = "unreachable"; return; }
                Dictionary<string, object> b = new Dictionary<string, object>();
                b["id"] = myId; b["nick"] = Nick(); b["app"] = AppInfo.Version; b["buildId"] = SyncClient.InstalledId(root); b["status"] = Status();
                b["detail"] = GameStatus.Detail(root, (string)b["status"] == "game");
                string hash = "";
                if (rep != null)
                {
                    hash = ReportHash(rep);
                    b["reportHash"] = hash;
                    bool send; lock (lk) send = hash != acceptedHash;
                    b["report"] = send ? rep : null;
                }
                else b["report"] = null;
                Dictionary<string, object> r = Obj(new UTF8Encoding(false).GetString(Post(hp, "/gc/team/knock", new UTF8Encoding(false).GetBytes(SyncNet.Js.Serialize(b)))));
                Apply(r, hp, hash);
            }
            catch (Exception e)
            {
                log("team: knock failed: " + e.Message);
                lock (lk) { meState = "unreachable"; if (memHost.Length == 0) autoHost = null; }
            }
        }
    }

    void Apply(Dictionary<string, object> r, HostProbe hp, string sentHash)
    {
        string st = Str(r, "state");
        bool trigger = false;
        lock (lk)
        {
            if (st == "member")
            {
                string hb = Clean(Str(r, "hostBuildId"), 64);
                if (meState != "member" || (hb.Length > 0 && hb != lastHostBuild)) trigger = true;
                lastHostBuild = hb;
                meState = "member"; meTeam = Clean(Str(r, "team"), 48); meHostNick = Clean(Str(r, "hostNick"), 32);
                List<object> cr = CleanRoster(r.ContainsKey("roster") ? r["roster"] : null);
                meRoster = cr;
                foreach (object o in cr)
                {
                    Dictionary<string, object> re = (Dictionary<string, object>)o;
                    if (re["online"] is bool && (bool)re["online"]) ObserveAch(Str(re, "nick"), re["detail"] as Dictionary<string, object>);
                }
                bool need = r.ContainsKey("needReport") && r["needReport"] is bool && (bool)r["needReport"];
                acceptedHash = need ? "" : sentHash;
            }
            else if (st == "pending" || st == "rejected" || st == "noteam")
            {
                meState = st; meTeam = Clean(Str(r, "team"), 48); meRoster = null; acceptedHash = "";
                lastHostBuild = "";
            }
            else meState = "unreachable";
        }
        if (trigger) checkEvent.Set();
    }

    // the conflict check (inline); the daemon calls it from its check thread
    public void CheckNow()
    {
        lock (lk) { if (checking) return; checking = true; }
        Dictionary<string, object> rep = null;
        try
        {
            HostProbe hp = ResolveHost();
            if (hp == null) throw new Exception("хост не найден");
            Stopwatch sw = Stopwatch.StartNew();
            bool stop = false;
            Func<bool> cancelled = delegate ()
            {
                if (stop) return true;
                if (sw.ElapsedMilliseconds < 3000) return false;
                sw.Reset(); sw.Start();
                try { stop = game(); } catch (Exception) { }
                return stop;
            };
            rep = TeamCheck.Check(root, hp.Host, hp.Port, cancelled, log);
        }
        catch (Exception e)
        {
            log("team: check failed: " + e.Message);
            rep = TeamCheck.Report("", new List<object>(), Clean(e.Message, 300));
        }
        finally { lock (lk) { checking = false; if (rep != null) myReport = rep; } }
    }

    // ---------- local state / actions (the window) ----------

    public string LocalState()
    {
        LastLocal = DateTime.UtcNow;
        bool host = IsHost();
        string nickSrc;
        string nick = NickInfo(root, out nickSrc), hostBuild = host && Server != null ? Server.BuildIdOrEmpty() : "";
        string status = Status();
        List<object> codes = new List<object>();
        if (host)
        {
            try
            {
                List<IPAddress> addrs = SyncServer.PrivateAddresses();
                foreach (IPAddress a in addrs) if (a.GetAddressBytes()[0] == 26) codes.Add(a.ToString());
                foreach (IPAddress a in addrs) if (a.GetAddressBytes()[0] != 26) codes.Add(a.ToString());
            }
            catch (Exception) { }
        }
        Dictionary<string, object> d = new Dictionary<string, object>();
        lock (lk)
        {
            d["role"] = host ? "host" : "friend"; d["nick"] = nick; d["nickSource"] = nickSrc; d["app"] = AppInfo.Version;
            d["team"] = host ? (teamName ?? "") : meTeam;
            d["inviteCodes"] = codes;
            List<object> ms = new List<object>();
            if (host && teamName != null)
            {
                Dictionary<string, object> h = new Dictionary<string, object>();
                h["id"] = "host"; h["nick"] = nick; h["state"] = "member"; h["online"] = true; h["status"] = status; h["app"] = AppInfo.Version;
                h["detail"] = status == "game" ? GameStatus.Detail(root) : new Dictionary<string, object>();
                h["buildId"] = hostBuild; h["checked"] = hostDriftChecked; h["counts"] = CountsList(HostCounts(hostDrift)); h["conflicts"] = hostDrift;
                ms.Add(h);
                foreach (Mem m in members)
                {
                    Dictionary<string, object> x = new Dictionary<string, object>();
                    x["id"] = m.Id; x["nick"] = m.Nick; x["state"] = m.State; x["online"] = m.State == "member" && Online(m); x["status"] = m.Status; x["app"] = m.App;
                    x["detail"] = m.State == "member" && Online(m) ? m.Detail : new Dictionary<string, object>();
                    x["buildId"] = m.BuildId; x["checked"] = m.Report != null ? Str(m.Report, "checked") : "";
                    x["counts"] = CountsList(m.Counts); x["conflicts"] = m.Report != null ? m.Report["conflicts"] : new List<object>();
                    ms.Add(x);
                }
            }
            d["members"] = ms;
            Dictionary<string, object> me = new Dictionary<string, object>();
            string shown = memHost.Length > 0 ? memHost : (autoHost != null ? autoHost.Host + (autoHost.Port != SyncNet.DefaultPort ? ":" + autoHost.Port : "") : "");
            me["state"] = host ? "none" : meState; me["host"] = shown; me["team"] = meTeam; me["hostNick"] = meHostNick;
            me["detail"] = status == "game" ? GameStatus.Detail(root) : new Dictionary<string, object>();
            me["roster"] = meRoster ?? new List<object>(); me["report"] = myReport; me["checking"] = checking;
            d["me"] = me;
            Dictionary<string, object> u = new Dictionary<string, object>();
            u["state"] = uState; u["text"] = uText; u["frac"] = uFrac; u["zip"] = uZip;
            d["update"] = u;
        }
        return SyncNet.Js.Serialize(d);
    }

    Mem Find(string id)
    {
        foreach (Mem m in members) if (m.Id == id) return m;
        return null;
    }

    public string LocalAction(byte[] body)
    {
        LastLocal = DateTime.UtcNow;
        Dictionary<string, object> d = Obj(new UTF8Encoding(false).GetString(body));
        if (d == null) throw new FormatException("bad action");
        string act = Str(d, "action");
        bool host = IsHost();
        bool joinNow = false;
        lock (lk)
        {
            if (act == "nick") SetNick(Str(d, "nick"));
            else if (host)
            {
                string id = Str(d, "id");
                Mem m = Find(id);
                if (act == "create") { if (teamName == null) { string n = Clean(Str(d, "name"), 48); if (n.Length > 0) { teamName = n; teamCreated = Now(); members.Clear(); SaveTeam(); } } }
                else if (act == "rename") { string n = Clean(Str(d, "name"), 48); if (teamName != null && n.Length > 0) { teamName = n; SaveTeam(); } }
                else if (act == "accept") { if (m != null) { m.State = "member"; SaveTeam(); } }
                else if (act == "reject" || act == "kick") { if (m != null) { m.State = "rejected"; m.Report = null; m.Counts = new int[4]; SaveTeam(); } }
                else if (act == "disband") { teamName = null; teamCreated = ""; members.Clear(); SaveTeam(); }
            }
            else
            {
                if (act == "join")
                {
                    string h = Clean(Str(d, "host"), 64);
                    string hh; int pp;
                    if (SplitHost(h, out hh, out pp)) { memHost = h; memJoined = true; autoHost = null; meState = "searching"; SaveMember(); joinNow = true; }
                }
                else if (act == "leave") { memJoined = false; meState = "none"; meTeam = ""; meRoster = null; acceptedHash = ""; SaveMember(); }
                else if (act == "check") checkEvent.Set();
                else if (act == "update") StartUpdate();
            }
        }
        if (joinNow) KnockNow();
        return LocalState();
    }

    // call under lk
    void StartUpdate()
    {
        if (uState == "running") return;
        uState = "running"; uText = "Ищу хост…"; uFrac = 0; uZip = "";
        Thread t = new Thread(delegate ()
        {
            string zip = null, err = null;
            try
            {
                HostProbe hp = ResolveHost();
                if (hp == null) throw new Exception("хост не найден");
                zip = SyncClient.Download(root, hp, delegate (string text, double frac) { lock (lk) { uText = text; uFrac = frac; } }, null, log);
            }
            catch (Exception e) { err = e.Message; log("team: update failed: " + e.Message); }
            lock (lk)
            {
                if (err != null) { uState = "error"; uText = Clean(err, 300); }
                else if (zip == null) { uState = "error"; uText = "отменено"; }
                else { uState = "done"; uText = "Готово"; uFrac = 1; uZip = zip; }
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    // ---------- background threads (the daemon) ----------

    public void StartBackground()
    {
        Thread hb = new Thread(delegate ()
        {
            while (true)
            {
                try { KnockNow(); } catch (Exception e) { log("team: heartbeat: " + e.Message); }
                knockEvent.WaitOne(15000);
            }
        });
        Thread ck = new Thread(delegate ()
        {
            Thread.Sleep(5000);
            while (true)
            {
                try
                {
                    if (IsHost()) { if (!game()) RefreshHostDrift(); }
                    else
                    {
                        bool member; lock (lk) member = meState == "member";
                        if (member && !game()) CheckNow();
                    }
                }
                catch (Exception e) { log("team: check thread: " + e.Message); }
                checkEvent.WaitOne(10 * 60 * 1000);
            }
        });
        hb.IsBackground = true; ck.IsBackground = true;
        hb.Start(); ck.Start();
    }
}

// ---------- GAMMA Coop.exe --net ----------

static class NetDaemon
{
    public static int Run(string root, string mutexName, Func<bool> mo, Func<bool> game)
    {
        string coop = Path.Combine(root, "GAMMA Coop");
        Directory.CreateDirectory(coop);
        string logPath = Path.Combine(coop, "net.log");
        object logLock = new object();
        Action<string> log = delegate (string s)
        {
            try
            {
                lock (logLock)
                {
                    FileInfo fi = new FileInfo(logPath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string old = Path.Combine(coop, "net.old.log");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(logPath, old);
                    }
                    File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8);
                }
            }
            catch (Exception) { }
        };
        bool created;
        using (Mutex mtx = SyncNet.NewMutex(mutexName, true, out created))
        {
            if (!created) return 0;
            bool host = SyncNet.IsHost(root);
            string addrKey = host ? AddrKey() : "";
            log("net daemon " + AppInfo.Version + " started, " + (host ? "host" : "friend"));
            TeamNode node = new TeamNode(root, log, mo, game);
            SyncServer srv = SyncServer.Start(root, SyncNet.DefaultPort, log, !host, true, node);
            node.Server = srv;
            node.StartBackground();
            // our own exe: when it changes on disk (new version) or is renamed away, we exit so that the new launcher / window starts the new daemon
            string exe = null; long exeLen = 0; DateTime exeTime = DateTime.MinValue;
            try { exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; FileInfo fi = new FileInfo(exe); exeLen = fi.Length; exeTime = fi.LastWriteTimeUtc; }
            catch (Exception) { exe = null; }
            DateTime busy = DateTime.UtcNow, checkedAt = DateTime.UtcNow;
            while (true)
            {
                Thread.Sleep(5000);
                if ((DateTime.UtcNow - checkedAt).TotalSeconds >= 30)
                {
                    checkedAt = DateTime.UtcNow;
                    try
                    {
                        // role and private addresses may change (role.txt, VPN comes up): rebind the listeners (host: private + loopback; friend: loopback)
                        bool h2 = SyncNet.IsHost(root);
                        string k2 = h2 ? AddrKey() : "";
                        if (h2 != host || k2 != addrKey)
                        {
                            log("net daemon: " + (h2 != host ? "role is now " + (h2 ? "host" : "friend") : "private addresses changed") + ", rebinding");
                            srv.Stop();
                            srv = SyncServer.Start(root, SyncNet.DefaultPort, log, !h2, true, node);
                            node.Server = srv;
                            host = h2; addrKey = k2;
                        }
                        if (exe != null)
                        {
                            FileInfo fi = new FileInfo(exe);
                            if (!fi.Exists || fi.Length != exeLen || fi.LastWriteTimeUtc != exeTime) { log("net daemon: its exe changed on disk, exiting"); break; }
                        }
                    }
                    catch (Exception e) { log("net daemon: periodic check: " + e.Message); }
                }
                // friends knocking (any /gc/* from another PC) keep the daemon alive, as the window and the game do
                bool b = srv.Active > 0 || (DateTime.UtcNow - node.LastLocal).TotalMinutes < 10 || (DateTime.UtcNow - SyncServer.LastRemote).TotalMinutes < 10;
                try { b = b || mo() || game(); } catch (Exception) { b = true; }
                if (b) busy = DateTime.UtcNow;
                else if ((DateTime.UtcNow - busy).TotalMinutes >= 10) { log("net daemon: idle for 10 minutes"); break; }
            }
            srv.Stop();
            log("net daemon: exiting");
        }
        return 0;
    }

    static string AddrKey()
    {
        try
        {
            List<string> l = new List<string>();
            foreach (IPAddress a in SyncServer.PrivateAddresses()) l.Add(a.ToString());
            l.Sort(StringComparer.Ordinal);
            return string.Join(",", l.ToArray());
        }
        catch (Exception) { return ""; }
    }
}

// ---------- GAMMA Coop.exe --teamtest <emptyDir>: two fake roots talk over 127.0.0.1; result in <dir>\teamtest_result.txt ----------

static class TeamTest
{
    static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
    static byte[] B(string s) { return new UTF8Encoding(false).GetBytes(s); }

    static void Put(string file, string text)
    {
        string full = SyncCheck.Lp(Path.GetFullPath(file));
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllBytes(full, B(text));
    }

    static List<Dictionary<string, object>> NotifyItems(string root)
    {
        List<Dictionary<string, object>> l = new List<Dictionary<string, object>>();
        string f = Achievements.NotifyFile(root);
        if (!File.Exists(f)) return l;
        Dictionary<string, object> d = SyncNet.Js.DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
        foreach (object o in (System.Collections.IList)d["items"]) l.Add((Dictionary<string, object>)o);
        return l;
    }

    static int FreePort()
    {
        System.Net.Sockets.TcpListener tl = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tl.Start();
        int port = ((IPEndPoint)tl.LocalEndpoint).Port;
        tl.Stop();
        return port;
    }

    static Dictionary<string, object> Call(int port, string method, string path, string body)
    {
        using (SyncClient.Resp r = SyncClient.Request("127.0.0.1", port, method, path, body == null ? null : B(body), 1500, 8000, null, path.StartsWith("/gc/local/") ? "X-GC-Local: 1\r\n" : ""))
        {
            Check(r.Status == 200, method + " " + path + " -> " + r.Status);
            using (MemoryStream ms = new MemoryStream())
            {
                r.S.CopyTo(ms);
                return SyncNet.Js.DeserializeObject(Encoding.UTF8.GetString(ms.ToArray())) as Dictionary<string, object>;
            }
        }
    }

    static string S(Dictionary<string, object> d, string k) { return SyncNet.Str(d, k); }

    public static int Run(string dir)
    {
        List<string> lines = new List<string>();
        SyncServer hs = null, fs = null;
        string res;
        try
        {
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            string host = Path.Combine(dir, "host"), friend = Path.Combine(dir, "friend");
            // leftovers of an earlier run (a joined friend, a stored team) would change the first answers; only our own subfolders are removed
            foreach (string sub in new string[] { host, friend }) if (Directory.Exists(sub)) Directory.Delete(sub, true);
            Action<string> log = delegate (string s) { lock (lines) lines.Add(s); };

            // host build: ModA (script), ModB (texture), ModD (sound), ModE (same)
            string[][] data = {
                new string[] { "mods/ModA/gamedata/scripts/x.script", "host script" }, new string[] { "mods/ModB/gamedata/textures/t.dds", "host tex" },
                new string[] { "mods/ModD/gamedata/sounds/s.ogg", "host snd" }, new string[] { "mods/ModE/gamedata/scripts/e.script", "same" } };
            List<object> fl = new List<object>();
            List<KeyValuePair<string, byte[]>> ents = new List<KeyValuePair<string, byte[]>>();
            foreach (string[] d in data)
            {
                byte[] b = B(d[1]);
                Dictionary<string, object> fd = new Dictionary<string, object>();
                fd["path"] = d[0]; fd["size"] = b.Length;
                using (SHA256 h = SHA256.Create()) fd["sha256"] = SyncNet.Hex(h.ComputeHash(b));
                fl.Add(fd);
                ents.Add(new KeyValuePair<string, byte[]>(d[0], b));
            }
            Dictionary<string, object> man = new Dictionary<string, object>();
            man["buildId"] = "teambuild01"; man["created"] = "2026-01-02T03:04:05Z"; man["sourceComputer"] = "HOSTPC"; man["files"] = fl;
            ents.Add(new KeyValuePair<string, byte[]>("manifest.json", B(SyncNet.Js.Serialize(man))));
            string hostZip = Path.Combine(host, @"GAMMA Coop\builds\host.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(hostZip));
            using (FileStream fz = new FileStream(hostZip, FileMode.Create, FileAccess.ReadWrite))
            using (ZipArchive z = new ZipArchive(fz, ZipArchiveMode.Create))
                foreach (KeyValuePair<string, byte[]> kv in ents) using (Stream o = z.CreateEntry(kv.Key).Open()) o.Write(kv.Value, 0, kv.Value.Length);
            File.WriteAllText(SyncCheck.LastSavedFile(host), hostZip, new UTF8Encoding(false));

            // friend: ModA script differs, ModB texture differs, ModC is extra (script), ModD is disabled, ModE is the same
            Put(friend + @"\GAMMA\mods\ModA\gamedata\scripts\x.script", "friend script!");
            Put(friend + @"\GAMMA\mods\ModB\gamedata\textures\t.dds", "friend tex!");
            Put(friend + @"\GAMMA\mods\ModC\gamedata\scripts\c.script", "extra");
            Put(friend + @"\GAMMA\mods\ModD\gamedata\sounds\s.ogg", "host snd");
            Put(friend + @"\GAMMA\mods\ModE\gamedata\scripts\e.script", "same");
            Put(friend + @"\GAMMA\profiles\G.A.M.M.A\modlist.txt", "+ModA\r\n+ModB\r\n+ModC\r\n-ModD\r\n+ModE\r\n");
            Check(SyncNet.IsHost(host) && !SyncNet.IsHost(friend), "IsHost is wrong");

            int hp = FreePort(), fp = FreePort();
            Directory.CreateDirectory(Path.Combine(friend, "GAMMA Coop"));
            File.WriteAllText(Path.Combine(friend, @"GAMMA Coop\launcher.json"), "{\"host\":\"127.0.0.1:" + hp + "\",\"nick\":\"Friend\"}", new UTF8Encoding(false));
            Func<bool> no = delegate () { return false; };
            bool friendInGame = false;
            Func<bool> fgame = delegate () { return friendInGame; };
            // the host has no nick in launcher.json: the xrRazom name from user.ltx is used
            Put(host + @"\ANOMALY\appdata\user.ltx", "foo 1\r\nxrr_player_name Katana_Test\r\nbar 2\r\n");
            TeamNode hn = new TeamNode(host, log, no, no), fn = new TeamNode(friend, log, no, fgame);
            hs = SyncServer.Start(host, hp, log, true, false, hn); hn.Server = hs;
            fs = SyncServer.Start(friend, fp, log, true, false, fn); fn.Server = fs;

            // 1. no team -> noteam; create -> pending; accept -> member + roster of 2
            fn.KnockNow();
            Check(S((Dictionary<string, object>)Call(fp, "GET", "/gc/local/team", null)["me"], "state") == "noteam", "knock without a team is not noteam");
            Dictionary<string, object> st = Call(hp, "POST", "/gc/local/team", "{\"action\":\"create\",\"name\":\"Zone\"}");
            Check(S(st, "team") == "Zone" && S(st, "role") == "host", "create failed");
            fn.KnockNow();
            Check(S((Dictionary<string, object>)Call(fp, "GET", "/gc/local/team", null)["me"], "state") == "pending", "knock is not pending");
            st = Call(hp, "GET", "/gc/local/team", null);
            System.Collections.IList ml = (System.Collections.IList)st["members"];
            Check(ml.Count == 2, "host sees " + ml.Count + " members (host + pending expected)");
            string fid = S((Dictionary<string, object>)ml[1], "id");
            Check(S((Dictionary<string, object>)ml[1], "state") == "pending" && S((Dictionary<string, object>)ml[1], "nick") == "Friend", "pending entry is wrong");
            Call(hp, "POST", "/gc/local/team", "{\"action\":\"accept\",\"id\":\"" + fid + "\"}");
            fn.KnockNow();
            Dictionary<string, object> me = (Dictionary<string, object>)Call(fp, "GET", "/gc/local/team", null)["me"];
            Check(S(me, "state") == "member", "knock is not member: " + S(me, "state"));
            Check(((System.Collections.IList)me["roster"]).Count == 2, "roster is not 2");

            // 1b. nick sources + the "detail" of a player who is in the game
            st = Call(hp, "GET", "/gc/local/team", null);
            Check(S(st, "nick") == "Katana_Test" && S(st, "nickSource") == "xrrazom", "host nick: " + S(st, "nick") + " / " + S(st, "nickSource"));
            Check(S(Call(fp, "GET", "/gc/local/team", null), "nickSource") == "manual", "friend nickSource");
            string nsrc;
            Check(TeamNode.NickInfo(Path.Combine(dir, "nonick"), out nsrc).Length > 0 && nsrc == "windows", "windows fallback: " + nsrc);
            Put(friend + @"\ANOMALY\appdata\savedgames\gc_status.json", "{\"level\":\"l01_escape\",\"faction\":\"stalker\",\"hp\":87.4,\"invictus\":true}");
            fn.KnockNow();
            Dictionary<string, object> dt = (Dictionary<string, object>)((Dictionary<string, object>)((System.Collections.IList)Call(hp, "GET", "/gc/local/team", null)["members"])[1])["detail"];
            Check(dt.Count == 0, "detail must be empty while the friend is not in the game");
            friendInGame = true;
            fn.KnockNow();
            dt = (Dictionary<string, object>)((Dictionary<string, object>)((System.Collections.IList)Call(hp, "GET", "/gc/local/team", null)["members"])[1])["detail"];
            Check(S(dt, "level") == "l01_escape" && S(dt, "levelName") == "Кордон" && S(dt, "faction") == "stalker" && S(dt, "factionName") == "Одиночка" && S(dt, "hp") == "87" && S(dt, "invictus") == "True", "detail: " + SyncNet.Js.Serialize(dt));
            friendInGame = false;
            fn.KnockNow();

            // 1c. "a friend got an achievement": unlocks travel in detail["ach"] and become who-popups in the other side's gc_notify.json
            string defs = "{\"version\":1,\"groups\":[{\"id\":\"a\",\"title\":\"A\"}],\"items\":[{\"id\":\"l1\",\"group\":\"a\",\"title\":\"First\",\"desc\":\"d1\",\"stat\":\"launches\",\"goal\":1,\"secret\":false},"
                + "{\"id\":\"l2\",\"group\":\"a\",\"title\":\"Second\",\"desc\":\"d2\",\"stat\":\"launches\",\"goal\":2,\"secret\":true}]}";
            Put(host + @"\GAMMA Coop\app\installer\achievements.json", defs);
            Put(friend + @"\GAMMA Coop\app\installer\achievements.json", defs);
            fn.KnockNow();   // both sides have seen each other with no unlocks (baseline 0)
            Check(NotifyItems(host).Count == 0 && NotifyItems(friend).Count == 0, "notify files must start empty");
            Achievements.Launched(friend);   // the friend unlocks l1
            fn.KnockNow();
            List<Dictionary<string, object>> hi = NotifyItems(host);
            Check(hi.Count == 1 && S(hi[0], "who") == "Friend" && S(hi[0], "id") == "l1" && S(hi[0], "title") == "First" && S(hi[0], "desc") == "d1", "host popup for the friend's unlock: " + SyncNet.Js.Serialize(hi));
            fn.KnockNow(); fn.KnockNow();
            Check(NotifyItems(host).Count == 1, "host popup repeated");
            List<Dictionary<string, object>> fi = NotifyItems(friend);
            Check(fi.Count == 1 && S(fi[0], "id") == "l1" && !fi[0].ContainsKey("who"), "friend got a popup for himself or lost the own one: " + SyncNet.Js.Serialize(fi));
            Achievements.Launched(host);   // the host unlocks l1; the friend sees it in the roster
            fn.KnockNow();
            fi = NotifyItems(friend);
            Check(fi.Count == 2 && S(fi[1], "who") == "Katana_Test" && S(fi[1], "id") == "l1", "friend popup for the host's unlock: " + SyncNet.Js.Serialize(fi));
            hi = NotifyItems(host);
            Check(hi.Count == 2 && !hi[1].ContainsKey("who") && S(hi[1], "id") == "l1", "host got a popup for himself: " + SyncNet.Js.Serialize(hi));
            // a new nick = a member seen for the first time: baseline only; the next unlock pops up under the new nick
            File.WriteAllText(Path.Combine(friend, @"GAMMA Coop\launcher.json"), "{\"host\":\"127.0.0.1:" + hp + "\",\"nick\":\"Friend2\"}", new UTF8Encoding(false));
            fn.KnockNow();
            Check(NotifyItems(host).Count == 2, "first sight of a member must not pop up");
            Achievements.Launched(friend);   // l2 (secret)
            fn.KnockNow();
            hi = NotifyItems(host);
            Check(hi.Count == 3 && S(hi[2], "who") == "Friend2" && S(hi[2], "id") == "l2" && hi[2]["secret"] is bool && (bool)hi[2]["secret"], "host popup for l2: " + SyncNet.Js.Serialize(hi));
            Check(NotifyItems(friend).Count == 3 && !NotifyItems(friend)[2].ContainsKey("who"), "friend own l2 popup");
            File.WriteAllText(Path.Combine(friend, @"GAMMA Coop\launcher.json"), "{\"host\":\"127.0.0.1:" + hp + "\",\"nick\":\"Friend\"}", new UTF8Encoding(false));
            fn.KnockNow();
            // junk in detail["ach"] never gets through
            Dictionary<string, object> junk = new Dictionary<string, object>();
            junk["ach"] = SyncNet.Js.DeserializeObject("{\"seq\":3,\"recent\":[{\"seq\":3,\"id\":\"x\",\"title\":\"" + new string('t', 500) + "\",\"desc\":\"d\",\"evil\":1},{\"id\":\"\"},7,{\"seq\":4,\"id\":\"a\",\"title\":\"b\"},{\"seq\":5,\"id\":\"a\",\"title\":\"b\"},{\"seq\":6,\"id\":\"a\",\"title\":\"b\"},{\"seq\":7,\"id\":\"a\",\"title\":\"b\"},{\"seq\":8,\"id\":\"a\",\"title\":\"b\"}],\"extra\":1}");
            junk["other"] = "x";
            Dictionary<string, object> jc = GameStatus.Clean(junk, false);
            System.Collections.IList jr = (System.Collections.IList)((Dictionary<string, object>)jc["ach"])["recent"];
            Check(jc.Count == 1 && ((Dictionary<string, object>)jc["ach"]).Count == 2 && jr.Count == 5 && S((Dictionary<string, object>)jr[0], "title").Length == 80 && ((Dictionary<string, object>)jr[0]).Count == 5, "ach clean: " + SyncNet.Js.Serialize(jc));

            // 2. the conflict check
            fn.CheckNow();
            fn.KnockNow();
            st = Call(hp, "GET", "/gc/local/team", null);
            ml = (System.Collections.IList)st["members"];
            Dictionary<string, object> fm = (Dictionary<string, object>)ml[1];
            System.Collections.IList cn = (System.Collections.IList)fm["counts"];
            Check(Convert.ToInt32(cn[0]) == 2 && Convert.ToInt32(cn[1]) == 0 && Convert.ToInt32(cn[2]) == 1 && Convert.ToInt32(cn[3]) == 1, "counts: " + SyncNet.Js.Serialize(cn));
            System.Collections.IList cf = (System.Collections.IList)fm["conflicts"];
            Check(cf.Count == 4, "conflicts: " + SyncNet.Js.Serialize(cf));
            string[][] want = { new string[] { "1", "ModA", "файлы отличаются", "update" }, new string[] { "1", "ModC", "лишний мод", "disable" },
                new string[] { "3", "ModD", "мод выключен", "update" }, new string[] { "4", "ModB", "файлы отличаются", "update" } };
            for (int i = 0; i < 4; i++)
            {
                Dictionary<string, object> c = (Dictionary<string, object>)cf[i];
                Check(S(c, "sev") == want[i][0] && S(c, "mod") == want[i][1] && S(c, "kind") == want[i][2] && S(c, "fix") == want[i][3], "item " + i + ": " + SyncNet.Js.Serialize(c));
            }

            // the local endpoint refuses a request without the header, with an Origin, or with a foreign Host
            foreach (string hdr in new string[] { "", "X-GC-Local: 1\r\nOrigin: http://evil.example\r\n" })
                using (SyncClient.Resp r = SyncClient.Request("127.0.0.1", hp, "GET", "/gc/local/team", null, 1500, 8000, null, hdr))
                    Check(r.Status == 403, "local request without the guard header / with Origin got " + r.Status);
            using (System.Net.Sockets.TcpClient tc = new System.Net.Sockets.TcpClient("127.0.0.1", hp))
            {
                byte[] raw = B("GET /gc/local/team HTTP/1.1\r\nHost: evil.example\r\nX-GC-Local: 1\r\nConnection: close\r\n\r\n");
                tc.GetStream().Write(raw, 0, raw.Length);
                string first = SyncNet.ReadLine(new BufferedStream(tc.GetStream()));
                Check(first != null && first.Contains(" 403 "), "foreign Host not refused: " + first);
            }

            // 3. kick -> rejected; a foreign body is refused
            Call(hp, "POST", "/gc/local/team", "{\"action\":\"kick\",\"id\":\"" + fid + "\"}");
            fn.KnockNow();
            Check(S((Dictionary<string, object>)Call(fp, "GET", "/gc/local/team", null)["me"], "state") == "rejected", "kicked friend is not rejected");
            Check(SyncNet.Str(Call(hp, "GET", "/gc/info", null), "team") == "Zone", "/gc/info has no team");

            // 4. the download refactor
            Check(SyncTest.Run(Path.Combine(dir, "sync")) == 0, "synctest failed (see sync\\synctest_result.txt)");
            res = "TEAMTEST OK";
        }
        catch (Exception e) { res = "TEAMTEST FAIL: " + e.Message; }
        if (hs != null) hs.Stop();
        if (fs != null) fs.Stop();
        try { lock (lines) File.WriteAllText(Path.Combine(dir, "teamtest_result.txt"), res + "\r\n" + string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false)); }
        catch (Exception) { }
        return res == "TEAMTEST OK" ? 0 : 1;
    }
}
