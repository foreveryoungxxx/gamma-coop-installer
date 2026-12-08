using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GammaCoop
{
    // "base from host": the CLI keeps the GAMMA repos as bare clones in GAMMA\downloads\<repo>.git and downloads ~6 GB from GitHub when
    // they are missing. Here: seed them from the official launcher's clone, or from a base file made by the host ([G]), before the CLI runs.
    public static partial class Coop
    {
        public const string BasePrefix = "GAMMA_Coop_base_";
        public const string BasePattern = BasePrefix + "*.zip";
        // the repos that are worth carrying in a file (the small ones are fine from GitHub)
        public static readonly string[] BigRepos = { "Stalker_GAMMA", "gamma_large_files_v2" };
        const string BaseEntry = "base.json";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string newFile, string existingFile, IntPtr security);

        static bool IsSha(string s) { return s != null && Regex.IsMatch(s, "^[0-9a-fA-F]{40}$"); }

        static string GbText(long b) { return (b / 1073741824.0).ToString("F1", CultureInfo.InvariantCulture); }

        // ------------------------------------------------------------ does a git folder contain a commit
        // gitDir = a bare repo folder or a .git folder. Loose object, or a pack index (v1 / v2), or objects\info\alternates (one level)
        public static bool HasObject(string gitDir, string sha)
        {
            if (!IsSha(sha) || gitDir == null) return false;
            sha = sha.ToLowerInvariant();
            try
            {
                string objs = System.IO.Path.Combine(gitDir, "objects");
                if (ObjDirHas(objs, sha)) return true;
                string alt = System.IO.Path.Combine(objs, @"info\alternates");
                if (File.Exists(alt))
                    foreach (string line in File.ReadAllLines(alt))
                    {
                        string a = line.Trim();
                        if (a.Length == 0 || a[0] == '#') continue;
                        a = a.Trim('"');
                        string ad = System.IO.Path.IsPathRooted(a) ? a : System.IO.Path.GetFullPath(System.IO.Path.Combine(objs, a));
                        if (ObjDirHas(ad, sha)) return true;
                    }
            }
            catch (Exception) { }
            return false;
        }

        static bool ObjDirHas(string objs, string sha)
        {
            if (!Directory.Exists(objs)) return false;
            if (File.Exists(System.IO.Path.Combine(objs, sha.Substring(0, 2) + "\\" + sha.Substring(2)))) return true;
            string pack = System.IO.Path.Combine(objs, "pack");
            if (!Directory.Exists(pack)) return false;
            byte[] want = new byte[20];
            for (int i = 0; i < 20; i++) want[i] = Convert.ToByte(sha.Substring(i * 2, 2), 16);
            foreach (string idx in Directory.GetFiles(pack, "*.idx"))
            {
                try
                {
                    using (FileStream fs = new FileStream(idx, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        if (IdxHas(fs, want)) return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        static bool ReadFull(Stream s, long pos, byte[] buf, int n)
        {
            s.Position = pos;
            int got = 0;
            while (got < n) { int r = s.Read(buf, got, n - got); if (r <= 0) return false; got += r; }
            return true;
        }

        // pack index: v2 = FF 74 4F 63, version 2, 256 x 4-byte fanout, N x 20-byte sorted names, ...; v1 = fanout, then N x (4-byte offset + 20-byte name)
        public static bool IdxHas(Stream s, byte[] sha)
        {
            byte[] hd = new byte[8];
            if (!ReadFull(s, 0, hd, 8)) return false;
            bool v2 = hd[0] == 0xFF && hd[1] == 0x74 && hd[2] == 0x4F && hd[3] == 0x63;
            if (v2 && !(hd[4] == 0 && hd[5] == 0 && hd[6] == 0 && hd[7] == 2)) return false;
            long fan = v2 ? 8 : 0;
            int b = sha[0];
            byte[] f4 = new byte[4];
            long lo = 0, hi;
            if (b > 0) { if (!ReadFull(s, fan + 4L * (b - 1), f4, 4)) return false; lo = Be32(f4); }
            if (!ReadFull(s, fan + 4L * b, f4, 4)) return false;
            hi = Be32(f4);
            long names = fan + 1024;
            int entry = v2 ? 20 : 24, skip = v2 ? 0 : 4;
            byte[] cur = new byte[20];
            while (lo < hi)
            {
                long mid = (lo + hi) / 2;
                if (!ReadFull(s, names + mid * entry + skip, cur, 20)) return false;
                int c = 0;
                for (int i = 0; i < 20 && c == 0; i++) c = cur[i].CompareTo(sha[i]);
                if (c == 0) return true;
                if (c < 0) lo = mid + 1; else hi = mid;
            }
            return false;
        }

        static long Be32(byte[] b) { return ((long)b[0] << 24) | ((long)b[1] << 16) | ((long)b[2] << 8) | b[3]; }

        // ------------------------------------------------------------ files of a git folder
        class BaseFile { public string Rel, Full; public long Size; }

        // everything a bare copy needs: no index, locks, logs, FETCH_HEAD / ORIG_HEAD, half-written packs
        static List<BaseFile> GitFiles(string gitDir, out long total)
        {
            string g = System.IO.Path.GetFullPath(gitDir).TrimEnd('\\');
            List<BaseFile> r = new List<BaseFile>();
            total = 0;
            foreach (string f in Directory.GetFiles(g, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(g.Length + 1);
                string low = rel.ToLowerInvariant();
                if (low == "index" || low == "fetch_head" || low == "orig_head" || low.EndsWith(".lock") || low.StartsWith(@"logs\") || low.StartsWith(@"objects\pack\tmp_")) continue;
                BaseFile x = new BaseFile();
                x.Rel = rel; x.Full = f;
                try { x.Size = new FileInfo(f).Length; } catch (Exception) { continue; }
                total += x.Size;
                r.Add(x);
            }
            return r;
        }

        // the config of a non-bare clone with core.bare = true (other lines are kept)
        public static string BareConfigText(string cfg)
        {
            string[] lines = (cfg ?? "").Replace("\r\n", "\n").Split('\n');
            List<string> r = new List<string>();
            bool inCore = false, done = false, seenCore = false;
            foreach (string line in lines)
            {
                string t = line.Trim();
                if (t.StartsWith("["))
                {
                    if (inCore && !done) { r.Add("\tbare = true"); done = true; }
                    inCore = t.ToLowerInvariant().StartsWith("[core]");
                    if (inCore) seenCore = true;
                    r.Add(line);
                    continue;
                }
                if (inCore && Regex.IsMatch(t, @"^bare\s*=", RegexOptions.IgnoreCase))
                {
                    if (!done) { r.Add("\tbare = true"); done = true; }
                    continue;
                }
                r.Add(line);
            }
            if (inCore && !done) r.Add("\tbare = true");
            if (!seenCore) { r.Add("[core]"); r.Add("\tbare = true"); }
            return string.Join("\n", r.ToArray());
        }

        // progress by bytes, at most 4 times a second
        class BaseTick
        {
            public long Done, Total;
            public string Label;
            Action<double, string> prog;
            Stopwatch sw = Stopwatch.StartNew();
            long last = -1000;
            public BaseTick(Action<double, string> p, long total, string label) { prog = p; Total = total; Label = label; }
            public void Add(long n) { Done += n; Push(false); }
            public void Push(bool force)
            {
                if (prog == null) return;
                if (!force && sw.ElapsedMilliseconds - last < 250) return;
                last = sw.ElapsedMilliseconds;
                prog(Total > 0 ? Math.Min(1.0, (double)Done / Total) : 1.0, Label + ": " + GbText(Done) + " из " + GbText(Total) + " ГБ");
            }
        }

        // false = stopped
        static bool CopyStream(Stream src, Stream dst, byte[] buf, BaseTick t, Func<bool> aborted)
        {
            int n;
            while ((n = src.Read(buf, 0, buf.Length)) > 0)
            {
                if (aborted != null && aborted()) return false;
                dst.Write(buf, 0, n);
                t.Add(n);
            }
            return true;
        }

        // the half-made folder is only renamed to the real name when it is complete; the old folder is renamed, never deleted
        static void PutInPlace(string part, string dest, Action<string> log)
        {
            if (Directory.Exists(dest))
            {
                string old = dest + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                Directory.Move(dest, old);
                if (log != null) log("Прежняя база переименована (удалится, когда новая проверена): " + old);
            }
            Directory.Move(part, dest);
        }

        static string FreshPartial(string destGit)
        {
            string parent = System.IO.Path.GetDirectoryName(destGit);
            Directory.CreateDirectory(parent);
            string part = destGit + ".partial";
            if (Directory.Exists(part)) Safety.DeleteDir(parent, part, false);
            return part;
        }

        // bare copy of srcGit (a .git folder) at destGit; pack files are hard links when both are on one volume. false = stopped (the .partial folder stays)
        static bool SeedBare(string srcGit, string destGit, string label, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string part = FreshPartial(destGit);
            long total;
            List<BaseFile> files = GitFiles(srcGit, out total);
            bool link = string.Equals(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(srcGit)), System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(destGit)), StringComparison.OrdinalIgnoreCase);
            BaseTick t = new BaseTick(prog, total, label);
            byte[] buf = new byte[1048576];
            bool hasCfg = false;
            int linked = 0;
            foreach (BaseFile f in files)
            {
                if (aborted != null && aborted()) return false;
                string dest = System.IO.Path.Combine(part, f.Rel);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                if (f.Rel == "config")
                {
                    File.WriteAllText(dest, BareConfigText(File.ReadAllText(f.Full)), new UTF8Encoding(false));
                    hasCfg = true;
                    t.Add(f.Size);
                }
                else if (link && f.Rel.StartsWith(@"objects\pack\", StringComparison.OrdinalIgnoreCase) && CreateHardLink(dest, f.Full, IntPtr.Zero))
                {
                    linked++;
                    t.Add(f.Size);
                }
                else
                {
                    using (FileStream s = new FileStream(f.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (FileStream d = new FileStream(dest, FileMode.Create, FileAccess.Write))
                        if (!CopyStream(s, d, buf, t, aborted)) return false;
                    try { File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(f.Full)); } catch (Exception) { }
                }
            }
            if (!hasCfg) File.WriteAllText(System.IO.Path.Combine(part, "config"), "[core]\n\trepositoryformatversion = 0\n\tbare = true\n", new UTF8Encoding(false));
            t.Push(true);
            PutInPlace(part, destGit, log);
            if (log != null) log("База " + label + ": " + files.Count + " файлов, " + GbText(total) + " ГБ" + (linked > 0 ? " (пакеты " + linked + " — ссылками, места почти не занимают)" : ""));
            return true;
        }

        // false = stopped or the file does not have that repo
        static bool ExtractBase(string zipPath, string repo, string sha, string destGit, string label, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string part = FreshPartial(destGit);
            using (ZipArchive z = ZipFile.OpenRead(zipPath))
            {
                string pre = "downloads/" + repo + ".git/";
                List<ZipArchiveEntry> es = new List<ZipArchiveEntry>();
                long total = 0;
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    if (e.FullName.Length <= pre.Length || e.FullName.EndsWith("/") || !e.FullName.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) continue;
                    Dest(part, e.FullName.Substring(pre.Length));   // zip-slip check before anything is written
                    es.Add(e); total += e.Length;
                }
                if (es.Count == 0) return false;
                BaseTick t = new BaseTick(prog, total, label);
                byte[] buf = new byte[1048576];
                Directory.CreateDirectory(part);
                foreach (ZipArchiveEntry e in es)
                {
                    if (aborted != null && aborted()) return false;
                    string dest = Dest(part, e.FullName.Substring(pre.Length));
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                    using (Stream s = e.Open())
                    using (FileStream d = new FileStream(dest, FileMode.Create, FileAccess.Write))
                        if (!CopyStream(s, d, buf, t, aborted)) return false;
                }
                t.Push(true);
            }
            if (!HasObject(part, sha))
            {
                Safety.DeleteDir(System.IO.Path.GetDirectoryName(destGit), part, false);
                throw new Exception("в файле базы нет нужного коммита " + sha.Substring(0, 7));
            }
            PutInPlace(part, destGit, log);
            return true;
        }

        // ------------------------------------------------------------ base file: reading
        // repo -> commit listed in base.json of a base file; null when it is not a base file
        public static Dictionary<string, string> ProbeBase(string zipPath)
        {
            try
            {
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                {
                    ZipArchiveEntry e = z.GetEntry(BaseEntry);
                    if (e == null) return null;
                    string txt;
                    using (StreamReader sr = new StreamReader(e.Open(), Encoding.UTF8)) txt = sr.ReadToEnd();
                    Dictionary<string, object> d = Ser().DeserializeObject(txt) as Dictionary<string, object>;
                    Dictionary<string, object> rd = d != null && d.ContainsKey("repos") ? d["repos"] as Dictionary<string, object> : null;
                    if (rd == null) return null;
                    Dictionary<string, string> r = new Dictionary<string, string>();
                    foreach (KeyValuePair<string, object> kv in rd) if (kv.Value != null && IsSha(kv.Value.ToString())) r[kv.Key] = kv.Value.ToString().ToLowerInvariant();
                    return r;
                }
            }
            catch (Exception) { return null; }
        }

        // the first of the found files {path, where} (newest first) that has at least one of the target commits; null when none
        public static string PickBaseZip(IList<string[]> found, IDictionary<string, string> target)
        {
            if (found == null || target == null) return null;
            foreach (string[] x in found)
            {
                Dictionary<string, string> pr = ProbeBase(x[0]);
                if (pr == null) continue;
                foreach (KeyValuePair<string, string> kv in target)
                {
                    string z;
                    if (pr.TryGetValue(kv.Key, out z) && string.Equals(z, kv.Value, StringComparison.OrdinalIgnoreCase)) return x[0];
                }
            }
            return null;
        }

        // where the base of one repo would come from, nothing is copied: have = GAMMA\downloads already has the commit, own = the official
        // launcher's clone has it, zip = the base file has it, net = GitHub
        static string BaseWhere(string gamma, string repo, string sha, Dictionary<string, string> zipRepos)
        {
            string dest = System.IO.Path.Combine(gamma, @"downloads\" + repo + ".git");
            if (Directory.Exists(dest) && HasObject(dest, sha)) return "have";
            if (HasObject(System.IO.Path.Combine(gamma, @".Grok's Modpack Installer\resources\" + repo + @"\.git"), sha)) return "own";
            string z;
            if (zipRepos != null && zipRepos.TryGetValue(repo, out z) && string.Equals(z, sha, StringComparison.OrdinalIgnoreCase)) return "zip";
            return "net";
        }

        static string BaseSummary(List<string> have, List<string> own, List<string> zip, List<string> net)
        {
            List<string> parts = new List<string>();
            if (have.Count > 0) parts.Add("уже есть у тебя: " + string.Join(", ", have.ToArray()));
            if (own.Count > 0) parts.Add("беру из твоей установки G.A.M.M.A., без интернета: " + string.Join(", ", own.ToArray()));
            if (zip.Count > 0) parts.Add("беру из файла базы хоста: " + string.Join(", ", zip.ToArray()));
            if (net.Count > 0)
            {
                bool big = false;
                foreach (string n in net) if (Array.IndexOf(BigRepos, n) >= 0) big = true;
                parts.Add("придётся качать с GitHub: " + string.Join(", ", net.ToArray())
                    + (big ? " — около 5–6 ГБ, может идти часами. Быстрее попросить у хоста файл базы (у хоста клавиша [G])" : " (немного)"));
            }
            return parts.Count == 0 ? "База G.A.M.M.A.: ничего готовить не нужно" : "База G.A.M.M.A. — " + string.Join("; ", parts.ToArray());
        }

        // one line for the diff screen: where the base of the given repos will come from (nothing is copied)
        public static string BaseHint(string root, IDictionary<string, string> target, IList<string> repos, string baseZip)
        {
            string gamma = System.IO.Path.Combine(root, "GAMMA");
            Dictionary<string, string> zr = baseZip != null ? ProbeBase(baseZip) : null;
            List<string> have = new List<string>(), own = new List<string>(), zip = new List<string>(), net = new List<string>();
            foreach (string repo in repos)
            {
                string sha;
                if (!target.TryGetValue(repo, out sha) || !IsSha(sha)) continue;
                string w = BaseWhere(gamma, repo, sha, zr);
                (w == "have" ? have : w == "own" ? own : w == "zip" ? zip : net).Add(repo);
            }
            if (have.Count + own.Count + zip.Count + net.Count == 0) return "";
            return BaseSummary(have, own, zip, net) + (zip.Count > 0 ? " (" + System.IO.Path.GetFileName(baseZip) + ")" : "");
        }

        // ------------------------------------------------------------ friend: get the base in place before the CLI runs
        // target = repo -> commit the CLI is going to extract. baseZip may be null. Returns a short Russian summary.
        // A stop (aborted() = true) leaves a *.partial folder and returns early; the real <repo>.git is never left half-made.
        public static string PrepareBase(string root, IDictionary<string, string> target, string baseZip, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            string gamma = System.IO.Path.Combine(root, "GAMMA");
            string dl = System.IO.Path.Combine(gamma, "downloads");
            string res = System.IO.Path.Combine(gamma, @".Grok's Modpack Installer\resources");
            Dictionary<string, string> zr = baseZip != null ? ProbeBase(baseZip) : null;
            List<string> have = new List<string>(), own = new List<string>(), zip = new List<string>(), net = new List<string>();
            foreach (KeyValuePair<string, string> kv in target)
            {
                string repo = kv.Key, sha = kv.Value;
                if (!ValidName(repo) || !IsSha(sha)) continue;
                sha = sha.ToLowerInvariant();
                if (aborted != null && aborted()) break;
                try { FixMarker(gamma, dl, repo, log); }
                catch (Exception e) { if (log != null) log("Метка установленной версии " + repo + " не записана: " + e.Message); }
                string dest = System.IO.Path.Combine(dl, repo + ".git");
                string w = BaseWhere(gamma, repo, sha, zr);
                try
                {
                    if (w == "own")
                    {
                        if (log != null) log("База " + repo + ": беру из твоей установки GAMMA — без интернета");
                        if (SeedBare(System.IO.Path.Combine(res, repo + @"\.git"), dest, "База G.A.M.M.A.: " + repo, log, prog, aborted)) { if (HasObject(dest, sha)) { own.Add(repo); continue; } w = "net"; }
                        else break;
                    }
                    if (w == "zip")
                    {
                        if (log != null) log("База " + repo + ": беру из файла базы хоста " + baseZip);
                        if (ExtractBase(baseZip, repo, sha, dest, "База G.A.M.M.A.: " + repo, log, prog, aborted)) { zip.Add(repo); continue; }
                        if (aborted != null && aborted()) break;
                        w = "net";
                    }
                }
                catch (Exception e)
                {
                    if (log != null) log("База " + repo + ": не получилось подготовить (" + e.Message + ")");
                    w = "net";
                }
                if (w == "have") { have.Add(repo); if (log != null) log("База " + repo + ": коммит " + sha.Substring(0, 7) + " уже есть в GAMMA\\downloads"); }
                else net.Add(repo);
            }
            // the new base is in place and has the needed commit: the renamed previous copies (several GB each) are no longer needed
            List<string> done = new List<string>(have); done.AddRange(own); done.AddRange(zip);
            foreach (string repo in done) DropOld(dl, repo, log);
            string sum = BaseSummary(have, own, zip, net);
            if (log != null) log(sum);
            return sum;
        }

        // deletes GAMMA\downloads\<repo>.git.old-* folders left by PutInPlace (hard-linked pack files only lose one link)
        static void DropOld(string dl, string repo, Action<string> log)
        {
            try
            {
                if (!Directory.Exists(dl)) return;
                foreach (string d in Directory.GetDirectories(dl, repo + ".git.old-*"))
                {
                    try { Safety.DeleteDir(dl, d); if (log != null) log("Удалена прежняя копия базы: " + d); }
                    catch (Exception e) { if (log != null) log("Прежняя копия базы не удалена (" + d + "): " + e.Message); }
                }
            }
            catch (Exception) { }
        }

        // the CLI's marker must say what is really extracted now (the official launcher may have put newer files there)
        static void FixMarker(string gamma, string dl, string repo, Action<string> log)
        {
            DateTime ta;
            string a = AppliedCommit(gamma, repo, out ta);
            string inst = InstalledCommit(gamma, repo);
            if (inst == null || inst == a) return;
            Directory.CreateDirectory(dl);
            File.WriteAllText(System.IO.Path.Combine(dl, repo + ".applied-commit"), inst, Encoding.ASCII);
            if (log != null) log("Метка установленной версии " + repo + ": было " + (a ?? "нет") + ", записал " + inst);
        }

        // ------------------------------------------------------------ host: the base file ([G])
        // {repo, commit, folder to take it from or "" when it is nowhere}
        public static List<string[]> BasePlan(string root)
        {
            string gamma = System.IO.Path.Combine(root, "GAMMA");
            Dictionary<string, string> commits = GammaCommits(gamma, null);
            List<string[]> r = new List<string[]>();
            foreach (string repo in BigRepos)
            {
                string sha, src = "";
                if (!commits.TryGetValue(repo, out sha)) { r.Add(new string[] { repo, "", "" }); continue; }
                string a = System.IO.Path.Combine(gamma, @"downloads\" + repo + ".git");
                string b = System.IO.Path.Combine(gamma, @".Grok's Modpack Installer\resources\" + repo + @"\.git");
                if (Directory.Exists(a) && HasObject(a, sha)) src = a;
                else if (HasObject(b, sha)) src = b;
                r.Add(new string[] { repo, sha, src });
            }
            return r;
        }

        // writes <outDir>\GAMMA_Coop_base_<7 of gamma_large_files_v2>.zip; returns {path, size in bytes, notes}; null = stopped (nothing is left behind).
        // Game files are only read.
        public static string[] BuildBase(string root, string outDir, Action<string> log, Action<double, string> prog, Func<bool> aborted)
        {
            List<string[]> plan = BasePlan(root);
            List<string> notes = new List<string>();
            string nameSha = null;
            List<string[]> use = new List<string[]>();
            foreach (string[] p in plan)
            {
                if (p[2].Length == 0) { notes.Add(p[0] + ": " + (p[1].Length == 0 ? "версия не определена" : "коммита " + p[1].Substring(0, 7) + " нет ни в GAMMA\\downloads, ни у лаунчера") + " — пропущен"); continue; }
                use.Add(p);
                if (p[0] == "gamma_large_files_v2") nameSha = p[1];
            }
            if (use.Count == 0) throw new Exception("Нечего класть в файл базы: ни Stalker_GAMMA, ни gamma_large_files_v2 не найдены в GAMMA\\downloads или в папке лаунчера.");
            if (nameSha == null) nameSha = use[0][1];
            Directory.CreateDirectory(outDir);
            string outFull = System.IO.Path.GetFullPath(outDir);
            string outZip = System.IO.Path.Combine(outFull, BasePrefix + nameSha.Substring(0, 7) + ".zip");
            string tmp = outZip + ".part";
            if (File.Exists(tmp)) Safety.DeleteFile(outFull, tmp, false);

            List<List<BaseFile>> lists = new List<List<BaseFile>>();
            long grand = 0;
            foreach (string[] u in use)
            {
                long tot;
                lists.Add(GitFiles(u[2], out tot));
                grand += tot;
                if (log != null) log("База " + u[0] + ": " + u[1].Substring(0, 7) + ", " + GbText(tot) + " ГБ из " + u[2]);
            }
            try
            {
                DriveInfo di = new DriveInfo(System.IO.Path.GetPathRoot(outFull));
                if (di.AvailableFreeSpace < grand + 67108864L)
                    throw new Exception("Не хватает места на диске " + di.Name + ": нужно около " + GbText(grand) + " ГБ, свободно " + GbText(di.AvailableFreeSpace) + " ГБ.");
            }
            catch (ArgumentException) { }
            catch (IOException) { }

            BaseTick t = new BaseTick(prog, grand, "пакую базу G.A.M.M.A.");
            byte[] buf = new byte[1048576];
            bool stopped = false;
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite))
                using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    Dictionary<string, object> bj = new Dictionary<string, object>();
                    Dictionary<string, object> rd = new Dictionary<string, object>();
                    foreach (string[] u in use) rd[u[0]] = u[1];
                    bj["repos"] = rd;
                    bj["created"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                    ZipArchiveEntry be = z.CreateEntry(BaseEntry, CompressionLevel.Optimal);
                    using (Stream o = be.Open()) { byte[] bb = new UTF8Encoding(false).GetBytes(Ser().Serialize(bj)); o.Write(bb, 0, bb.Length); }
                    for (int i = 0; i < use.Count && !stopped; i++)
                    {
                        foreach (BaseFile f in lists[i])
                        {
                            if (aborted != null && aborted()) { stopped = true; break; }
                            // packs are already compressed: stored as they are
                            ZipArchiveEntry e = z.CreateEntry("downloads/" + use[i][0] + ".git/" + f.Rel.Replace('\\', '/'), CompressionLevel.NoCompression);
                            DateTime lw = File.GetLastWriteTime(f.Full);
                            if (lw.Year < 1980 || lw.Year > 2099) lw = DateTime.Now;
                            e.LastWriteTime = lw;
                            using (Stream o = e.Open())
                            {
                                if (f.Rel == "config")
                                {
                                    byte[] cb = new UTF8Encoding(false).GetBytes(BareConfigText(File.ReadAllText(f.Full)));
                                    o.Write(cb, 0, cb.Length);
                                    t.Add(f.Size);
                                }
                                else
                                {
                                    using (FileStream src = new FileStream(f.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                        if (!CopyStream(src, o, buf, t, aborted)) { stopped = true; break; }
                                }
                            }
                        }
                    }
                }
                if (stopped)
                {
                    try { Safety.DeleteFile(outFull, tmp, false); } catch (Exception) { }
                    return null;
                }
                if (File.Exists(outZip)) Safety.DeleteFile(outFull, outZip, false);
                File.Move(tmp, outZip);
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) Safety.DeleteFile(outFull, tmp, false); } catch (Exception) { }
                throw;
            }
            t.Push(true);
            return new string[] { outZip, new FileInfo(outZip).Length.ToString(CultureInfo.InvariantCulture), string.Join("; ", notes.ToArray()) };
        }

        // ------------------------------------------------------------ firewall rule for the proximity voice helper (UDP 27016)
        public const string VoiceFwRule = "GAMMA Coop Voice";
        public static readonly List<string> SimFwCommands = new List<string>();   // -Simulate: the netsh commands that would have run
        static readonly object fwLock = new object();

        public static string VoiceExe(string root) { return System.IO.Path.Combine(root, @"GAMMA\mods\GAMMA Coop - Proximity Voice\voice\CoopVoice.exe"); }

        public static string VoiceFwAddArgs(string exe)
        {
            return "advfirewall firewall add rule name=\"" + VoiceFwRule + "\" dir=in action=allow program=\"" + exe + "\" protocol=udp enable=yes profile=any";
        }

        static int Netsh(string args, out string output)
        {
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo("netsh.exe", args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
            try { psi.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch (Exception) { }
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
            {
                output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        // inbound UDP 27016 for CoopVoice.exe; only when the exe exists; idempotent (rule already points at this exe = nothing to do). Needs admin (the hub has it). Never throws.
        public static void EnsureVoiceFirewall(string root, bool sim, Action<string> log)
        {
            try
            {
                string exe = VoiceExe(root);
                if (!File.Exists(exe)) return;
                string add = VoiceFwAddArgs(exe);
                lock (fwLock)
                {
                    if (sim) { SimFwCommands.Add("netsh " + add); log("Голосовой чат: (симуляция) netsh " + add); return; }
                    string o;
                    int c = Netsh("advfirewall firewall show rule name=\"" + VoiceFwRule + "\" verbose", out o);
                    if (c == 0 && o.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0) { log("Голосовой чат: правило брандмауэра уже есть"); return; }
                    if (c == 0) Netsh("advfirewall firewall delete rule name=\"" + VoiceFwRule + "\"", out o);
                    c = Netsh(add, out o);
                    log("Голосовой чат: правило брандмауэра, код " + c + (c != 0 ? " " + o.Trim() : ""));
                }
            }
            catch (Exception e) { log("Голосовой чат: брандмауэр: " + e.Message); }
        }
    }
}
