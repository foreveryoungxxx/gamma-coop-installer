using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace GammaCoop
{
    // what the host's GET /gc/info said. Fail: "" = it answered, "noaddr" = no host address known at all, "offline" = nobody answered
    class HostInfo
    {
        public string Host = "", BuildId = "", Created = "", Source = "", App = "", Fail = "";
        public int Port;
    }

    // «Обновиться от хоста»: is the host there and which build does it have? The same addresses and the same request as the launcher's SyncClient.FindHost.
    static class HostCheck
    {
        public const int DefaultPort = 27070;
        public static Func<string, HostInfo> Hook;   // -Simulate: replaces the whole probe
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        static string S(Dictionary<string, object> d, string k)
        {
            object o;
            return d != null && d.TryGetValue(k, out o) && o != null ? o.ToString() : "";
        }

        static void Add(List<string[]> l, string h, int defPort)
        {
            if (h == null) return;
            h = h.Trim();
            if (h.Length == 0) return;
            int p = defPort, k = h.LastIndexOf(':');
            if (k > 0)
            {
                int pp;
                if (int.TryParse(h.Substring(k + 1), out pp) && pp > 0 && pp < 65536) { p = pp; h = h.Substring(0, k); }
            }
            string ps = p.ToString(CultureInfo.InvariantCulture);
            foreach (string[] a in l) if (string.Equals(a[0], h, StringComparison.OrdinalIgnoreCase) && a[1] == ps) return;
            l.Add(new string[] { h, ps });
        }

        // {host, port}: the daemon's host, launcher.json "host" (may be host:port), hostAddresses of a build zip in GAMMA Coop\builds (the installed one, else the newest)
        static List<string[]> Addresses(string root, Func<string> daemonHost, Action<string> log)
        {
            List<string[]> l = new List<string[]>();
            try { if (daemonHost != null) Add(l, daemonHost(), DefaultPort); }
            catch (Exception e) { log("Хост: адрес от лаунчера не получен — " + e.Message); }
            if (string.IsNullOrEmpty(root)) return l;
            try
            {
                string f = Path.Combine(root, @"GAMMA Coop\launcher.json");
                if (File.Exists(f))
                {
                    Dictionary<string, object> d = Js.DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
                    Add(l, S(d, "host"), DefaultPort);
                }
            }
            catch (Exception e) { log("Хост: launcher.json — " + e.Message); }
            try
            {
                string builds = Path.Combine(root, @"GAMMA Coop\builds");
                if (Directory.Exists(builds))
                {
                    string inst = "";
                    try { InstalledInfo ii = Coop.ReadInstalled(root); if (ii != null) inst = ii.BuildId; } catch (Exception) { }
                    List<string> zips = new List<string>(Directory.GetFiles(builds, "*.zip"));
                    zips.Sort(delegate (string a, string b) { return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)); });
                    Dictionary<string, object> pick = null;
                    foreach (string zp in zips)
                    {
                        Dictionary<string, object> man = null;
                        try
                        {
                            using (FileStream fs = new FileStream(zp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read))
                            {
                                ZipArchiveEntry e = z.GetEntry("manifest.json");
                                if (e != null)
                                    using (StreamReader sr = new StreamReader(e.Open(), Encoding.UTF8))
                                        man = Js.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                            }
                        }
                        catch (Exception) { }
                        if (man == null) continue;
                        if (pick == null) pick = man;
                        if (inst.Length > 0 && S(man, "buildId") == inst) { pick = man; break; }
                    }
                    if (pick != null)
                    {
                        int sp;
                        if (!int.TryParse(S(pick, "syncPort"), out sp) || sp <= 0) sp = DefaultPort;
                        object ho;
                        System.Collections.IEnumerable en = pick.TryGetValue("hostAddresses", out ho) ? ho as System.Collections.IEnumerable : null;
                        if (en != null && !(ho is string))
                            foreach (object a in en) if (a != null) Add(l, a.ToString(), sp);
                    }
                }
            }
            catch (Exception e) { log("Хост: адреса из сборок не прочитал — " + e.Message); }
            return l;
        }

        // GET /gc/info over a raw socket: connect 1.5 s, everything 5 s, at most 1 MB
        static HostInfo Fetch(string host, int port)
        {
            Stopwatch sw = Stopwatch.StartNew();
            using (TcpClient c = new TcpClient())
            {
                IAsyncResult ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(1500)) throw new TimeoutException("нет ответа");
                c.EndConnect(ar);
                NetworkStream ns = c.GetStream();
                byte[] rq = Encoding.ASCII.GetBytes("GET /gc/info HTTP/1.1\r\nHost: " + host + ":" + port + "\r\nConnection: close\r\n\r\n");
                ns.WriteTimeout = 5000;
                ns.Write(rq, 0, rq.Length);
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buf = new byte[8192];
                    while (true)
                    {
                        int left = 5000 - (int)sw.ElapsedMilliseconds;
                        if (left <= 0) throw new TimeoutException("хост отвечает слишком долго");
                        ns.ReadTimeout = left;
                        int n = ns.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        ms.Write(buf, 0, n);
                        if (ms.Length > (1 << 20)) throw new IOException("ответ хоста слишком большой");
                    }
                    string t = Encoding.UTF8.GetString(ms.ToArray());
                    int hb = t.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    string head = hb >= 0 ? t.Substring(0, hb) : t, body = hb >= 0 ? t.Substring(hb + 4) : "";
                    string[] st = head.Split(new char[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (st.Length < 2 || !st[0].StartsWith("HTTP/", StringComparison.Ordinal)) throw new IOException("непонятный ответ хоста");
                    if (st[1] != "200") throw new IOException("хост ответил " + st[1]);
                    int a = body.IndexOf('{'), b = body.LastIndexOf('}');
                    if (a < 0 || b < a) throw new IOException("пустой ответ хоста");
                    Dictionary<string, object> d = Js.DeserializeObject(body.Substring(a, b - a + 1)) as Dictionary<string, object>;
                    HostInfo h = new HostInfo();
                    h.Host = host; h.Port = port; h.BuildId = S(d, "buildId"); h.Created = S(d, "created"); h.Source = S(d, "sourceComputer"); h.App = S(d, "app");
                    return h;
                }
            }
        }

        // the first address that answers with a build id wins; Fail says why nothing did
        public static HostInfo Probe(string root, Func<string> daemonHost, Action<string> log)
        {
            if (Hook != null) return Hook(root);
            if (log == null) log = delegate (string s) { };
            List<string[]> addrs = Addresses(root, daemonHost, log);
            if (addrs.Count == 0) { log("Хост: адреса нет"); HostInfo n = new HostInfo(); n.Fail = "noaddr"; return n; }
            foreach (string[] a in addrs)
            {
                try
                {
                    HostInfo h = Fetch(a[0], int.Parse(a[1], CultureInfo.InvariantCulture));
                    if (h.BuildId.Length == 0) { log("Хост: " + a[0] + ":" + a[1] + " ответил без id сборки"); continue; }
                    log("Хост: " + a[0] + ":" + a[1] + " ответил, сборка " + h.BuildId);
                    return h;
                }
                catch (Exception e) { log("Хост: " + a[0] + ":" + a[1] + " — " + e.Message); }
            }
            HostInfo off = new HostInfo(); off.Fail = "offline";
            return off;
        }
    }

    // «Обновить лаунчер»: the host / solo player updates the app from GitHub (SelfUpdate); a friend updates from the host's build, so nothing is offered to him.
    // One quiet check per window start (background thread) -> hub banner, a chip in the sidebar, the [U] key; the settings page has its own check.
    public partial class App
    {
        volatile SelfUpdate.CheckResult upCheck;   // the last check (null = none yet)
        volatile bool upFriend;                    // the quiet check found that this PC updates from the host's build
        bool upStarted;
        volatile int upExplicit;                   // 0 = nothing, 1 = a check started by [U] is running, 2 = its result is ready
        readonly List<string> simUpdates = new List<string>();   // -Simulate: the games the update would have been applied to
        volatile HostInfo hostInfo;                // the last quiet / explicit look at the host (a friend only)
        volatile string hostState = "";            // "" (not asked) | checking | online | offline | noaddr
        volatile int hostVer;                      // grows with every change of hostInfo / hostState (the settings row refreshes itself)
        volatile bool hostProbing;
        DateTime hostProbeAt = DateTime.MinValue;
        bool simFriend, upGh;                      // simFriend: -Simulate acts as a friend; upGh: the check [G] started is running
        string simMyId = "";                       // -Simulate: the installed build id of this PC
        Func<string, string, string> daemonCallHook;   // tests: instead of the daemon (method, body -> JSON)

        bool UpAvail() { SelfUpdate.CheckResult c = upCheck; return c != null && c.Newer && !(simulate ? simFriend : upFriend); }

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
                    if (r != null && SelfUpdate.ShouldUseHost(r)) { upFriend = true; StartHostProbe(); return; }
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
            bool friend = IsFriend(r);
            SelfUpdate.CheckResult c = upCheck;
            Dictionary<string, object> d = Dict("mode", friend ? "friend" : "solo", "current", c != null ? c.Current : Coop.CurrentVersion, "latest", c != null ? c.Latest : "", "newer", !friend && c != null && c.Newer, "error", c != null ? c.Error : "");
            if (friend)
            {
                HostInfo h = hostInfo;
                string mine = MyBuildId(r), st = hostState.Length > 0 ? hostState : "checking";
                bool on = st == "online" && h != null && h.Fail.Length == 0;
                d["mine"] = ShortId(mine); d["host"] = on ? ShortId(h.BuildId) : ""; d["hostState"] = st; d["hostApp"] = on ? h.App : "";
                d["same"] = on && mine.Length > 0 && string.Equals(mine, h.BuildId, StringComparison.OrdinalIgnoreCase);
            }
            return d;
        }

        bool IsFriend(string r) { return simulate ? simFriend : (upFriend || (r != null && SelfUpdate.ShouldUseHost(r))); }

        static string ShortId(string id) { return id != null && id.Length > 8 ? id.Substring(0, 8) : (id ?? ""); }

        string MyBuildId(string r)
        {
            if (simulate) return simMyId;
            try { InstalledInfo ii = r == null ? null : Coop.ReadInstalled(r); return ii != null ? ii.BuildId : ""; }
            catch (Exception) { return ""; }
        }

        static string UpSettingsLine(Dictionary<string, object> up)
        {
            string cur = (string)up["current"];
            if ((string)up["mode"] == "friend")
            {
                string mine = (string)up["mine"], st = (string)up["hostState"];
                string head = "Установщик: " + cur + " · сборка у тебя " + (mine.Length > 0 ? mine : "нет");
                if (st == "online") return (bool)up["same"] ? head + ", у хоста такая же ✓" : head + ", у хоста " + (string)up["host"] + " — [U] обновиться от хоста";
                if (st == "offline") return head + ", хост не в сети — [U] проверить снова";
                if (st == "noaddr") return head + ", адрес хоста неизвестен — [U] подробнее";
                return head + ", проверяю хост…";
            }
            if ((bool)up["newer"]) return "Установщик: " + cur + " → вышла " + (string)up["latest"] + " — [U] обновить";
            return "Установщик: " + cur + " — [U] проверить обновления";
        }

        // [U] on the hub / the settings page: update if a newer version is known, otherwise check now
        void UpdateKey()
        {
            string r = KnownRoot();
            if (IsFriend(r))
            {
                if (!simulate) upFriend = true;
                FriendUpdate(r);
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
            bool gh = upGh; upGh = false;
            SelfUpdate.CheckResult c = upCheck;
            if (c == null) return;
            Log("Проверка обновлений: " + c.Current + " → " + (c.Latest.Length > 0 ? c.Latest : "?") + (c.Newer ? " (есть новее)" : "") + (c.Error.Length > 0 ? ", ошибка: " + c.Error : ""));
            if (c.Error.Length > 0) SetMsg("Не удалось проверить обновления: " + c.Error, CWarn, 8);
            else if (c.Newer && (pg == null || pg.Kind == "settings" || pg.Kind == "hostOffline")) ShowSelfUpdateConfirm();
            else if (c.Newer) SetMsg("Вышла " + c.Latest + (gh ? " — нажми [G]" : " — нажми [U] в меню"), COk, 8);
            else SetMsg(gh ? "У тебя последняя версия с GitHub" : "У тебя последняя версия", COk, 5);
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
            bool friend = IsFriend(KnownRoot());
            if (friend) LW(p, "Это обновит только установщик; сборка (моды) останется прежней до обновления от хоста", CMuted);
            p.Data = Dict("current", c.Current, "latest", latest, "friend", friend);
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

        // ------------------------------------------------------------ a friend: «Обновиться от хоста»
        // the daemon (GAMMA Coop.exe --net): GET / POST /gc/local/team; -Simulate talks to the fake one
        string DaemonCall(string r, string method, string body)
        {
            if (daemonCallHook != null) return daemonCallHook(method, body);
            if (simulate) return body == null ? FakeD().Team() : FakeD().Post(Js.DeserializeObject(body) as Dictionary<string, object>);
            if (dcl == null) throw new Exception("Лаунчер не отвечает");
            dcl.Root = r;
            return dcl.Call(method, "/gc/local/team", body);
        }

        string DaemonHost(string r)
        {
            Dictionary<string, object> d = Js.DeserializeObject(DaemonCall(r, "GET", null)) as Dictionary<string, object>;
            return TStr(TObj(TGet(d, "me")), "host");
        }

        HostInfo DoProbe(string r) { return HostCheck.Probe(r, delegate () { return DaemonHost(r); }, Log); }

        void SetHost(HostInfo h)
        {
            hostInfo = h;
            hostState = h.Fail.Length > 0 ? h.Fail : "online";
            hostProbeAt = DateTime.UtcNow;
            hostVer++;
        }

        // the quiet look at the host: one at a time, in the background (-Simulate: right here)
        void StartHostProbe()
        {
            if (hostProbing) return;
            string r = KnownRoot();
            hostProbing = true; hostState = "checking"; hostProbeAt = DateTime.UtcNow; hostVer++;
            ThreadStart body = delegate ()
            {
                try { SetHost(DoProbe(r)); }
                catch (Exception e) { Log("Хост: проверка не вышла — " + e.Message); HostInfo off = new HostInfo(); off.Fail = "offline"; SetHost(off); }
                finally { hostProbing = false; }
            };
            if (simulate) { body(); return; }
            Thread th = new Thread(body);
            th.IsBackground = true;
            th.Start();
        }

        // the settings page: a look at the host again when the last one is older than a minute
        void HostProbeIfStale()
        {
            if (hostProbing || (DateTime.UtcNow - hostProbeAt).TotalSeconds < 60) return;
            StartHostProbe();
        }

        // is the host's build different from mine? (the hub banner; no disk reads: the installed id comes from the hub cache)
        bool HostNewerBanner()
        {
            HostInfo h = hostInfo;
            return (simulate ? simFriend : upFriend) && hostState == "online" && h != null && h.Fail.Length == 0 && !string.Equals(h.BuildId, hubBuildId, StringComparison.OrdinalIgnoreCase);
        }

        static string FmtWhen(string created)
        {
            DateTime t;
            if (DateTime.TryParse(created, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Inv);
            return created ?? "";
        }

        // [U] of a friend: ask the host which build it has, then offer the update / say that nothing is needed / say why the host is not reachable
        void FriendUpdate(string r)
        {
            if (r == null && !simulate) { SetMsg("Сначала установи игру", CWarn, 5); return; }
            RunJob("Ищу хост…", delegate (Job j)
            {
                j.Label = "спрашиваю у хоста, какая у него сборка"; j.Pct = -1;
                return DoProbe(r);
            }, delegate (Job j)
            {
                if (j.Err != null) { ErrorPage("Не получилось связаться с хостом", j.Err); return; }
                HostInfo h = j.Res as HostInfo;
                if (h == null) { ErrorPage("Не получилось связаться с хостом", "Нет ответа от проверки"); return; }
                SetHost(h);
                if (h.Fail.Length > 0) { ShowHostOffline(r, h.Fail == "noaddr"); return; }
                string mine = MyBuildId(r);
                if (mine.Length > 0 && string.Equals(mine, h.BuildId, StringComparison.OrdinalIgnoreCase)) ShowHostSame(mine, h.App);
                else ShowHostUpdate(r, h, mine);
            });
        }

        void ShowHostUpdate(string r, HostInfo h, string mine)
        {
            string when = FmtWhen(h.Created);
            Page p = NewPage("ОБНОВИТЬСЯ ОТ ХОСТА");
            p.Kind = "hostUpdate";
            LW(p, "У хоста новая сборка: id " + ShortId(h.BuildId) + (when.Length > 0 ? " от " + when : "") + (h.Source.Length > 0 ? ", с " + h.Source : "") + (h.App.Length > 0 ? ", установщик хоста " + h.App : "")
                + ". У тебя: " + (mine.Length > 0 ? ShortId(mine) : "нет") + ", установщик " + Coop.CurrentVersion + ".", CText);
            L(p, "", CText);
            LW(p, "Скачаю только отличающиеся файлы и сразу применю; моды, которых нет у хоста, уйдут в резерв как обычно.", CMuted);
            p.Data = Dict("host", ShortId(h.BuildId), "mine", ShortId(mine), "created", when, "source", h.Source, "hostApp", h.App, "app", Coop.CurrentVersion);
            p.Keys = "[Enter] Обновиться   [Esc] Назад";
            p.OnEnter = delegate (int i) { FriendDownload(r); };
            pg = p;
        }

        // my build is the host's: nothing to do (also what an automatic update from the host shows when there was nothing to change)
        void ShowHostSame(string id, string hostApp)
        {
            Page p = NewPage("СБОРКА ХОСТА");
            p.Kind = "info";
            LW(p, "У тебя сборка хоста (id " + ShortId(id) + "), установщик " + Coop.CurrentVersion, COk);
            if (!string.IsNullOrEmpty(hostApp) && hostApp != Coop.CurrentVersion) LW(p, "у хоста установщик " + hostApp + " — подтянется со следующей сборкой хоста", CMuted);
            p.Data = Dict("same", true, "host", ShortId(id));
            p.Keys = "[Enter] В меню";
            p.OnEnter = delegate (int i) { HubHome(); };
            pg = p;
        }

        void ShowHostOffline(string r, bool noaddr)
        {
            Page p = NewPage(noaddr ? "АДРЕС ХОСТА НЕИЗВЕСТЕН" : "ХОСТ НЕ В СЕТИ");
            p.Kind = "hostOffline";
            LW(p, noaddr ? "Не знаю адрес хоста: вступи в его команду ([T] Команда → код приглашения) или загрузи его сборку ([2])."
                : "Хост не в сети — попроси его открыть GAMMA Coop или запустить игру. Нужен Radmin VPN у обоих.", CWarn);
            p.Data = Dict("noaddr", noaddr, "primary", "R");
            p.Keys = "[R] Проверить снова   [G] Обновить установщик с GitHub   [Esc] Назад";
            p.Hot[ConsoleKey.R] = delegate () { FriendUpdate(r); };
            p.Hot[ConsoleKey.G] = delegate () { GitHubKey(); };
            pg = p;
        }

        // [Enter] on the offer: the daemon downloads the changed files, the window waits and mirrors its progress, then the usual load starts by itself and stays in the window
        void FriendDownload(string r)
        {
            RunJob("Скачиваю сборку с хоста…", delegate (Job j)
            {
                j.Label = "прошу лаунчер скачать"; j.Pct = -1;
                DaemonCall(r, "POST", "{\"action\":\"update\"}");
                int none = 0, bad = 0;
                while (true)
                {
                    if (j.Cancel) { SetMsg("Скачивание идёт дальше в фоне — его видно в «Команде»", CMuted, 8); return null; }
                    Dictionary<string, object> u = null;
                    try { u = TObj(TGet(Js.DeserializeObject(DaemonCall(r, "GET", null)) as Dictionary<string, object>, "update")); bad = 0; }
                    catch (Exception e) { if (++bad >= 6) throw new Exception(e.Message); }
                    string s = TStr(u, "state");
                    if (s == "done")
                    {
                        string zip = TStr(u, "zip");
                        if (zip.Length == 0) throw new Exception("Лаунчер сказал «готово», но не назвал файл сборки");
                        return zip;
                    }
                    if (s == "error") { string t = TStr(u, "text"); throw new Exception(t.Length > 0 ? t : "Лаунчер не смог скачать сборку у хоста"); }
                    if (u != null && s == "none" && ++none >= 10) throw new Exception("Лаунчер не начал скачивание");
                    if (s == "running")
                    {
                        none = 0;
                        string tx = TStr(u, "text");
                        if (tx.Length > 0) j.Label = tx;
                        double f = TDbl(u, "frac");
                        j.Pct = f > 0 && f <= 1 ? f : -1;
                    }
                    if (!simulate) Thread.Sleep(500);
                }
            }, delegate (Job j)
            {
                if (j.Err != null) { Log("Обновление от хоста: " + j.Err); ErrorPage("Не получилось обновиться от хоста", j.Err); return; }
                string zip = j.Res as string;
                if (zip == null) { HubHome(); return; }
                Log("Обновление от хоста: сборка скачана — " + zip);
                if (!simulate && !File.Exists(zip)) { ErrorPage("Не получилось обновиться от хоста", "Сборка скачалась, но я не вижу файл: " + zip); return; }
                teamLoadedZip = zip;
                loadAuto = true; hAutoStay = true;
                if (startLoadHook != null) startLoadHook(zip, r); else StartLoad(zip, r);
            });
        }

        // [G] of a friend: the app itself from GitHub (the build stays as it is)
        void GitHubKey()
        {
            SelfUpdate.CheckResult c = upCheck;
            if (c != null && c.Newer) { ShowSelfUpdateConfirm(); return; }
            if (simulate) { SetMsg("У тебя последняя версия с GitHub", COk, 5); return; }
            if (upExplicit == 1) { SetMsg("Проверка ещё идёт…", CMuted, 3); return; }
            upExplicit = 1; upGh = true;
            SetMsg("Проверяю обновления на GitHub…", CMuted, 10);
            Thread th = new Thread(delegate ()
            {
                try { upCheck = SelfUpdate.Check(appDir); }
                catch (Exception e) { upCheck = new SelfUpdate.CheckResult { Error = e.Message }; }
                upExplicit = 2;
            });
            th.IsBackground = true;
            th.Start();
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
            return "\"hubSelfUpdate\":\"" + ok + "\"," + RunA6Sim();
        }
    }
}
