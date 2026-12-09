using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using SD = System.Drawing;

namespace GammaCoop
{
    // one save: a base name with up to four files (.scop .scoc .dds .xrr_peers)
    public class SaveInfo
    {
        public string Base = "", Kind = "", KindLabel = "", Partners = "", Dds, Scop;
        public DateTime Time;
        public List<string> Files = new List<string>();
    }

    // one character = every save whose file name starts with the same name before the first " - "
    public class CharInfo
    {
        public string Name = "", Partners = "", Thumb;   // Thumb: file name inside the thumbnail cache, null = none
        public bool Unnamed;
        public DateTime Last;
        public List<SaveInfo> Saves = new List<SaveInfo>();   // newest first
        public int FileCount { get { int n = 0; foreach (SaveInfo s in Saves) n += s.Files.Count; return n; } }
    }

    // the saves of the game: reading, thumbnails, backup, delete. No UI here (the selftest and a scratch script call it directly).
    public static class Chars
    {
        public const string NoName = "Без имени";
        static readonly string[] Exts = { ".scop", ".scoc", ".dds", ".xrr_peers" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex ThumbRe = new Regex("^[0-9a-f]{40}\\.png\\z", RegexOptions.CultureInvariant);

        public static string SaveDir(string root) { return Path.Combine(root, @"ANOMALY\appdata\savedgames"); }

        // "katana_psych - quicksave_5" -> "katana_psych", kind "quicksave_5"; no " - " -> "Без имени", kind = the whole name
        public static string SplitName(string b, out string kind, out bool unnamed)
        {
            int i = b.IndexOf(" - ", StringComparison.Ordinal);
            string name = i > 0 ? b.Substring(0, i).Trim() : "";
            if (name.Length > 0) { kind = b.Substring(i + 3).Trim(); unnamed = false; return name; }
            kind = b; unnamed = true;
            return NoName;
        }

        public static string KindLabel(string kind)
        {
            string k = kind.Trim();
            if (k.Equals("quicksave", StringComparison.OrdinalIgnoreCase)) return "Быстрое";
            if (k.StartsWith("quicksave_", StringComparison.OrdinalIgnoreCase))
            {
                string n = k.Substring(10);
                bool digits = n.Length > 0;
                foreach (char c in n) if (c < '0' || c > '9') digits = false;
                if (digits) return "Быстрое " + n;
            }
            if (k.Equals("autosave", StringComparison.OrdinalIgnoreCase)) return "Автосохранение";
            if (k.Equals("sleep", StringComparison.OrdinalIgnoreCase)) return "Сон";
            if (k.Equals("DAO tempsave", StringComparison.OrdinalIgnoreCase)) return "Временное (DAO)";
            if (k.StartsWith("campfire", StringComparison.OrdinalIgnoreCase)) return "У костра";
            return kind;
        }

        // ------------------------------------------------------------ .xrr_peers: magic "XPRR", u32 version, u32 count, then the zero-terminated nick of the first peer
        public static bool ParsePeers(byte[] b, int n, out string first, out int count)
        {
            first = null; count = 0;
            if (b == null || n < 12 || b[0] != (byte)'X' || b[1] != (byte)'P' || b[2] != (byte)'R' || b[3] != (byte)'R') return false;
            uint c = BitConverter.ToUInt32(b, 8);
            if (c > 16) return false;
            if (c == 0) return true;
            int end = -1;
            for (int i = 12; i < n && i <= 12 + 64; i++) if (b[i] == 0) { end = i; break; }
            if (end <= 12) return false;   // empty, too long or cut off
            string s;
            try { s = new UTF8Encoding(false, true).GetString(b, 12, end - 12); }
            catch (Exception) { return false; }
            foreach (char ch in s) if (char.IsControl(ch)) return false;
            if (s.Trim().Length == 0) return false;
            first = s; count = (int)c;
            return true;
        }

        // "nick" / "nick и ещё N"; "" when the file is missing or unreadable
        public static string ReadPartners(string file)
        {
            try
            {
                if (file == null || !File.Exists(file)) return "";
                byte[] b = new byte[12 + 65];
                int n = 0;
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    while (n < b.Length) { int r = fs.Read(b, n, b.Length - n); if (r <= 0) break; n += r; }
                }
                string first; int count;
                if (!ParsePeers(b, n, out first, out count) || first == null) return "";
                return count > 1 ? first + " и ещё " + (count - 1) : first;
            }
            catch (Exception) { return ""; }
        }

        // ------------------------------------------------------------ the thumbnail: DDS (DXT1 / BC1) -> PNG in a cache folder
        static uint U32(byte[] d, int o) { return (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24)); }

        static void C565(int c, out int r, out int g, out int b)
        {
            int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
            r = (r5 << 3) | (r5 >> 2); g = (g6 << 2) | (g6 >> 4); b = (b5 << 3) | (b5 >> 2);
        }

        // bgra: w * h * 4 bytes. False for anything that is not a plain DXT1 file (or is cut off).
        public static bool DecodeDxt1(byte[] d, out int w, out int h, out byte[] bgra)
        {
            w = 0; h = 0; bgra = null;
            if (d == null || d.Length < 128) return false;
            if (d[0] != (byte)'D' || d[1] != (byte)'D' || d[2] != (byte)'S' || d[3] != (byte)' ') return false;
            if (U32(d, 4) != 124) return false;
            uint uh = U32(d, 12), uw = U32(d, 16);
            if (uw == 0 || uh == 0 || uw > 1024 || uh > 1024) return false;
            if ((U32(d, 80) & 4) == 0) return false;   // pixel format: FourCC
            if (d[84] != (byte)'D' || d[85] != (byte)'X' || d[86] != (byte)'T' || d[87] != (byte)'1') return false;
            int ww = (int)uw, hh = (int)uh, bx = (ww + 3) / 4, by = (hh + 3) / 4;
            if (d.Length < 128 + bx * by * 8) return false;
            byte[] px = new byte[ww * hh * 4];
            int[] cr = new int[4], cg = new int[4], cb = new int[4], ca = new int[4];
            for (int y = 0; y < by; y++)
                for (int x = 0; x < bx; x++)
                {
                    int p = 128 + (y * bx + x) * 8;
                    int c0 = d[p] | (d[p + 1] << 8), c1 = d[p + 2] | (d[p + 3] << 8);
                    C565(c0, out cr[0], out cg[0], out cb[0]);
                    C565(c1, out cr[1], out cg[1], out cb[1]);
                    ca[0] = 255; ca[1] = 255;
                    if (c0 > c1)
                    {
                        cr[2] = (2 * cr[0] + cr[1]) / 3; cg[2] = (2 * cg[0] + cg[1]) / 3; cb[2] = (2 * cb[0] + cb[1]) / 3;
                        cr[3] = (cr[0] + 2 * cr[1]) / 3; cg[3] = (cg[0] + 2 * cg[1]) / 3; cb[3] = (cb[0] + 2 * cb[1]) / 3;
                        ca[2] = 255; ca[3] = 255;
                    }
                    else
                    {
                        cr[2] = (cr[0] + cr[1]) / 2; cg[2] = (cg[0] + cg[1]) / 2; cb[2] = (cb[0] + cb[1]) / 2; ca[2] = 255;
                        cr[3] = 0; cg[3] = 0; cb[3] = 0; ca[3] = 0;   // 1-bit alpha: transparent black
                    }
                    uint idx = U32(d, p + 4);
                    for (int py = 0; py < 4; py++)
                        for (int pxl = 0; pxl < 4; pxl++)
                        {
                            int code = (int)((idx >> (2 * (py * 4 + pxl))) & 3);
                            int ix = x * 4 + pxl, iy = y * 4 + py;
                            if (ix >= ww || iy >= hh) continue;
                            int o = (iy * ww + ix) * 4;
                            px[o] = (byte)cb[code]; px[o + 1] = (byte)cg[code]; px[o + 2] = (byte)cr[code]; px[o + 3] = (byte)ca[code];
                        }
                }
            w = ww; h = hh; bgra = px;
            return true;
        }

        public static void SavePng(byte[] bgra, int w, int h, string file)
        {
            using (SD.Bitmap bmp = new SD.Bitmap(w, h, SD.Imaging.PixelFormat.Format32bppArgb))
            {
                SD.Imaging.BitmapData bd = bmp.LockBits(new SD.Rectangle(0, 0, w, h), SD.Imaging.ImageLockMode.WriteOnly, SD.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), w * 4);
                }
                finally { bmp.UnlockBits(bd); }
                bmp.Save(file, SD.Imaging.ImageFormat.Png);
            }
        }

        public static string ThumbName(string path, long ticks, long size)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant() + "|" + ticks.ToString(Inv) + "|" + size.ToString(Inv)));
                StringBuilder sb = new StringBuilder();
                foreach (byte x in h) sb.Append(x.ToString("x2", Inv));
                return sb.Append(".png").ToString();
            }
        }

        // the cache file name of a .dds (made now if it is not there yet); null = no thumbnail (other format, broken, unreadable)
        public static string ThumbFor(string dds, string thumbDir)
        {
            try
            {
                FileInfo fi = new FileInfo(dds);
                if (!fi.Exists || fi.Length > 1024 * 1024) return null;
                string name = ThumbName(fi.FullName, fi.LastWriteTimeUtc.Ticks, fi.Length);
                string path = Path.Combine(thumbDir, name);
                if (File.Exists(path)) return name;
                int w, h; byte[] px;
                byte[] data;
                using (FileStream fs = new FileStream(dds, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    data = new byte[fs.Length];
                    int n = 0;
                    while (n < data.Length) { int r = fs.Read(data, n, data.Length - n); if (r <= 0) break; n += r; }
                }
                if (!DecodeDxt1(data, out w, out h, out px)) return null;
                Directory.CreateDirectory(thumbDir);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { SavePng(px, w, h, tmp); File.Move(tmp, path); }
                catch (Exception) { try { File.Delete(tmp); } catch (Exception) { } if (!File.Exists(path)) return null; }
                return name;
            }
            catch (Exception) { return null; }
        }

        // the page asks for https://saves.gammacoop.example/<name>: only a name of our own shape that exists in the cache is served
        public static string ThumbPath(string thumbDir, string name)
        {
            if (name == null || !ThumbRe.IsMatch(name)) return null;
            string p = Path.Combine(thumbDir, name);
            return File.Exists(p) ? p : null;
        }

        // best effort: cache files nobody asked for in 30 days go away
        public static void ThumbClean(string thumbDir)
        {
            try
            {
                if (!Directory.Exists(thumbDir)) return;
                foreach (string f in Directory.GetFiles(thumbDir, "*.png"))
                {
                    try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(30)) File.Delete(f); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ scan
        // characters newest first; an empty list when there is no folder or no .scop in it. Reads and decodes: never call it on the UI thread.
        public static List<CharInfo> Scan(string dir, string thumbDir)
        {
            List<CharInfo> res = new List<CharInfo>();
            if (!Directory.Exists(dir)) return res;
            Dictionary<string, CharInfo> map = new Dictionary<string, CharInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(dir, "*.scop"))
            {
                if (!f.EndsWith(".scop", StringComparison.OrdinalIgnoreCase)) continue;
                string b = Path.GetFileNameWithoutExtension(f), kind;
                bool unnamed;
                string name = SplitName(b, out kind, out unnamed);
                SaveInfo s = new SaveInfo { Base = b, Kind = kind, KindLabel = KindLabel(kind), Scop = f, Time = File.GetLastWriteTime(f) };
                foreach (string e in Exts)
                {
                    string x = Path.Combine(dir, b + e);
                    if (File.Exists(x)) s.Files.Add(x);
                }
                string dds = Path.Combine(dir, b + ".dds");
                if (File.Exists(dds)) s.Dds = dds;
                s.Partners = ReadPartners(Path.Combine(dir, b + ".xrr_peers"));
                CharInfo c;
                if (!map.TryGetValue(name, out c)) { c = new CharInfo { Name = name, Unnamed = unnamed }; map[name] = c; res.Add(c); }
                c.Saves.Add(s);
            }
            foreach (CharInfo c in res)
            {
                c.Saves.Sort(delegate (SaveInfo a, SaveInfo b) { int r = b.Time.CompareTo(a.Time); return r != 0 ? r : string.Compare(a.Base, b.Base, StringComparison.OrdinalIgnoreCase); });
                c.Last = c.Saves[0].Time;
                c.Partners = c.Saves[0].Partners;
                if (c.Saves[0].Dds != null) c.Thumb = ThumbFor(c.Saves[0].Dds, thumbDir);
            }
            res.Sort(delegate (CharInfo a, CharInfo b) { int r = b.Last.CompareTo(a.Last); return r != 0 ? r : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return res;
        }

        // ------------------------------------------------------------ backup / delete
        public static string SafeName(CharInfo c)
        {
            if (c.Unnamed) return "unnamed";
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();
            foreach (char ch in c.Name) sb.Append(Array.IndexOf(bad, ch) >= 0 ? '_' : ch);
            string s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length > 60) s = s.Substring(0, 60).TrimEnd();
            return s.Length == 0 ? "unnamed" : s;
        }

        // every file of every save of the character, flat, into <root>\GAMMA Coop\saves_backup\<name>_<time>.zip; the zip is read back and counted. Throws with a Russian text.
        public static string Backup(string root, CharInfo c, DateTime now)
        {
            int total = c.FileCount;
            if (total == 0) throw new Exception("у этого персонажа нет файлов");
            string zip, tmp = null;
            try
            {
                string dir = Path.Combine(root, @"GAMMA Coop\saves_backup");
                Directory.CreateDirectory(dir);
                string stem = SafeName(c) + "_" + now.ToString("yyyyMMdd-HHmmss", Inv);
                zip = Path.Combine(dir, stem + ".zip");
                for (int n = 2; File.Exists(zip); n++) zip = Path.Combine(dir, stem + "_" + n + ".zip");
                tmp = zip + ".part";
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    foreach (SaveInfo s in c.Saves)
                        foreach (string f in s.Files)
                        {
                            ZipArchiveEntry e = za.CreateEntry(Path.GetFileName(f), CompressionLevel.Fastest);
                            using (Stream o = e.Open())
                            using (FileStream i = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) i.CopyTo(o);
                        }
                }
                using (ZipArchive chk = ZipFile.OpenRead(tmp)) { if (chk.Entries.Count != total) throw new Exception("в копии не все файлы"); }
                File.Move(tmp, zip);
            }
            catch (Exception e)
            {
                if (tmp != null) { try { File.Delete(tmp); } catch (Exception) { } }
                throw new Exception("не получилось записать копию (" + e.Message + ")");
            }
            return zip;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ShOp64 { public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags; public int aborted; public IntPtr names; public string title; }
        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        struct ShOp32 { public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags; public int aborted; public IntPtr names; public string title; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int ShFileOp64(ref ShOp64 op);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int ShFileOp32(ref ShOp32 op);

        // all files in one go into the Recycle Bin (FO_DELETE + FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI)
        static int Recycle(List<string> files)
        {
            string from = string.Join("\0", files.ToArray()) + "\0";   // the marshaller adds the second zero
            const ushort flags = 0x40 | 0x10 | 0x4 | 0x400;
            if (IntPtr.Size == 8)
            {
                ShOp64 op = new ShOp64 { wFunc = 3, pFrom = from, fFlags = flags };
                int r = ShFileOp64(ref op);
                return r != 0 ? r : op.aborted;
            }
            else
            {
                ShOp32 op = new ShOp32 { wFunc = 3, pFrom = from, fFlags = flags };
                int r = ShFileOp32(ref op);
                return r != 0 ? r : op.aborted;
            }
        }

        // toRecycleBin = false: plain delete (the simulation, inside its own temp folder)
        public static void DeleteFiles(List<string> files, bool toRecycleBin)
        {
            if (files.Count == 0) return;
            if (toRecycleBin)
            {
                int r = Recycle(files);
                foreach (string f in files)
                    if (File.Exists(f)) throw new Exception("не все файлы ушли в Корзину (код " + r + ")");
                return;
            }
            foreach (string f in files) File.Delete(f);
        }

        // ------------------------------------------------------------ a generated DXT1 .dds (the simulation and the selftest)
        public static byte[] MakeDds(int w, int h, byte[] blocks)
        {
            byte[] d = new byte[128 + blocks.Length];
            Encoding.ASCII.GetBytes("DDS ").CopyTo(d, 0);
            Action<int, uint> put = delegate (int o, uint v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); d[o + 2] = (byte)(v >> 16); d[o + 3] = (byte)(v >> 24); };
            put(4, 124); put(8, 0x81007); put(12, (uint)h); put(16, (uint)w); put(20, (uint)blocks.Length); put(28, 1);
            put(76, 32); put(80, 4); Encoding.ASCII.GetBytes("DXT1").CopyTo(d, 84); put(108, 0x1000);
            blocks.CopyTo(d, 128);
            return d;
        }

        // 128x128 colour field: the hue moves with the block, "seed" picks the base colour
        public static byte[] MakeDemoDds(int seed)
        {
            int bx = 32, by = 32;
            byte[] blocks = new byte[bx * by * 8];
            byte[] pat = { 0xE4, 0xB1, 0x1B, 0x4E };
            for (int y = 0; y < by; y++)
                for (int x = 0; x < bx; x++)
                {
                    int r = 50 + x * 5 + seed * 20, g = 70 + y * 4 + seed * 35, b = 110 + (x + y) * 2 - seed * 25;
                    r = Math.Min(255, r); g = Math.Min(255, g); b = Math.Max(40, Math.Min(255, b));
                    int c0 = ((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3);
                    int c1 = (((r / 3) >> 3) << 11) | (((g / 3) >> 2) << 5) | ((b / 3) >> 3);
                    int p = (y * bx + x) * 8;
                    blocks[p] = (byte)c0; blocks[p + 1] = (byte)(c0 >> 8); blocks[p + 2] = (byte)c1; blocks[p + 3] = (byte)(c1 >> 8);
                    for (int k = 0; k < 4; k++) blocks[p + 4 + k] = pat[(k + x + y) & 3];
                }
            return MakeDds(128, 128, blocks);
        }

        public static byte[] MakePeers(int count, string first)
        {
            List<byte> l = new List<byte>();
            l.AddRange(Encoding.ASCII.GetBytes("XPRR"));
            l.AddRange(BitConverter.GetBytes((uint)19));
            l.AddRange(BitConverter.GetBytes((uint)count));
            l.AddRange(Encoding.UTF8.GetBytes(first));
            l.Add(0);
            for (int i = 0; i < 40; i++) l.Add((byte)(i * 7));   // the peer id and its gear: not read
            return l.ToArray();
        }
    }

    // hub page [C] «Мои персонажи»
    public partial class App
    {
        const string SavesBase = "https://saves.gammacoop.example/";
        const string CharsHint = "Сейвы общие для всех профилей Mod Organizer";
        const string CharsFriendHint = "В коопе мир и сейвы хранятся у хоста — здесь только твои одиночные сейвы";

        class CharScan { public string Root; public List<CharInfo> List; public bool Friend; public string Err; }

        volatile CharScan charScan;                   // the last finished scan (the page and the snapshot read only this)
        int charVer, charGen, charBuilt;              // charVer grows when a scan finished; charGen numbers the scans (only the newest publishes)
        string charOpen, charSelName;                 // the expanded character, the selected one (kept over rescans)
        List<string> charNames = new List<string>();
        bool charCleaned;
        string simCharsRoot;                          // -Simulate: a fake game folder with saves
        bool simCharsNoGame, simCharsFriend;          // -Simulate switches: no game folder / friend mode

        static string Plural(int n, string one, string few, string many)
        {
            int a = Math.Abs(n) % 100, b = a % 10;
            if (a > 10 && a < 20) return many;
            if (b == 1) return one;
            if (b >= 2 && b <= 4) return few;
            return many;
        }

        static string CharCount(int n) { return n + " " + Plural(n, "сейв", "сейва", "сейвов"); }

        string ThumbDir()
        {
            if (simulate && simCharsRoot != null) return Path.Combine(simCharsRoot, "_thumbs");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GAMMA Coop\thumbs");
        }

        string CharsRoot()
        {
            string r = KnownRoot();
            if (r == null && simulate && !simCharsNoGame)
            {
                if (simCharsRoot == null)
                {
                    simCharsRoot = Path.Combine(Path.GetTempPath(), "gc_media_chars_" + Guid.NewGuid().ToString("N"));
                    MakeCharsRoot(simCharsRoot);
                    string tmpRoot = simCharsRoot;
                    AppDomain.CurrentDomain.ProcessExit += delegate (object s, EventArgs ev) { try { Directory.Delete(tmpRoot, true); } catch (Exception) { } };
                }
                r = simCharsRoot;
            }
            return r;
        }

        void StartChars() { ShowChars(CharsRoot(), false); }

        // a scan on a background thread (inline in the headless run); the result replaces charScan and bumps charVer
        void StartCharScan(string r)
        {
            if (r == null) return;
            int gen = Interlocked.Increment(ref charGen);
            string dir = Chars.SaveDir(r), td = ThumbDir();
            bool clean = !charCleaned;
            charCleaned = true;
            ThreadStart body = delegate ()
            {
                CharScan s = new CharScan { Root = r, List = new List<CharInfo>() };
                try
                {
                    if (clean) Chars.ThumbClean(td);
                    s.Friend = simulate ? simCharsFriend : (upFriend || SelfUpdate.ShouldUseHost(r));
                    s.List = Chars.Scan(dir, td);
                }
                catch (Exception e) { s.Err = e.Message; Log("Сейвы: " + e.Message); }
                if (gen != Thread.VolatileRead(ref charGen)) return;   // a newer scan is on its way
                charScan = s;
                Interlocked.Increment(ref charVer);
            };
            if (syncJobs) { body(); return; }
            Thread th = new Thread(body);
            th.IsBackground = true;
            th.Start();
        }

        void ShowChars(string r, bool keep)
        {
            if (!keep) { charOpen = null; charSelName = null; }
            Page p = NewPage("МОИ ПЕРСОНАЖИ");
            p.Kind = "chars";
            charBuilt = -1;
            p.Tick = delegate ()
            {
                if (p.Items != null && p.Sel >= 0 && p.Sel < charNames.Count) charSelName = charNames[p.Sel];
                if (Thread.VolatileRead(ref charVer) != charBuilt) BuildChars(p, r);
            };
            pg = p;
            StartCharScan(r);
            BuildChars(p, r);
        }

        void BuildChars(Page p, string r)
        {
            CharScan sc = charScan;
            charBuilt = Thread.VolatileRead(ref charVer);
            List<CharInfo> list = sc != null && sc.Root == r ? sc.List : null;
            bool friend = sc != null && sc.Root == r && sc.Friend;
            p.Lines.Clear(); p.Cols.Clear(); p.WText.Clear(); p.WCols.Clear(); p.Hot.Clear();
            bool rebuilt = p.Items != null;   // a page that was built before: its Sel is the user's choice (a new page takes charSelName)
            p.Items = null; p.Detail = null; p.OnEnter = null;
            if (rebuilt && p.Sel >= 0 && p.Sel < charNames.Count) charSelName = charNames[p.Sel];
            charNames = new List<string>();
            string state, msgText = null;
            if (r == null) { state = "nogame"; msgText = "Сначала установи игру"; }
            else if (list == null) { state = "loading"; msgText = "Читаю сейвы…"; }
            else if (list.Count == 0) { state = "empty"; msgText = "Сейвов пока нет — они появятся после первой игры"; }
            else state = "list";
            LW(p, CharsHint, CMuted);
            if (friend) LW(p, CharsFriendHint, CWarn);
            if (msgText != null) LW(p, msgText, CText);
            List<object> cl = new List<object>();
            if (state != "list")
            {
                p.Sel = 0; p.Scroll = 0;
                p.Keys = state == "nogame" ? "[Esc] Назад" : "[R] Обновить   [Esc] Назад";
                if (state != "nogame") p.Hot[ConsoleKey.R] = delegate () { StartCharScan(r); SetMsg("Читаю сейвы…", CMuted, 2); };
            }
            else
            {
                p.Items = new List<string>();
                int idx = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    CharInfo c = list[i];
                    string when = c.Last.ToString("dd.MM.yyyy HH:mm", Inv);
                    p.Items.Add(c.Name + "  ·  " + CharCount(c.Saves.Count) + "  ·  " + when);
                    charNames.Add(c.Name);
                    if (charSelName != null && c.Name == charSelName) idx = i;
                    List<object> sv = new List<object>();
                    foreach (SaveInfo s in c.Saves) sv.Add(Dict("kind", s.KindLabel, "when", s.Time.ToString("dd.MM.yyyy HH:mm", Inv), "partners", s.Partners));
                    cl.Add(Dict("name", c.Name, "unnamed", c.Unnamed, "count", CharCount(c.Saves.Count), "last", when, "partners", c.Partners,
                        "thumb", c.Thumb != null ? SavesBase + c.Thumb : null, "open", charOpen == c.Name, "saves", sv));
                }
                p.Sel = idx >= 0 ? idx : Math.Max(0, Math.Min(p.Sel, list.Count - 1));
                charSelName = list[p.Sel].Name;
                p.Detail = delegate (int i)
                {
                    List<string> d = new List<string>();
                    if (i < 0 || i >= list.Count) return d;
                    CharInfo c = list[i];
                    d.Add("последняя игра: " + c.Last.ToString("dd.MM.yyyy HH:mm", Inv) + (c.Partners.Length > 0 ? "   Играли вместе: " + c.Partners : ""));
                    if (charOpen == c.Name)
                        foreach (SaveInfo s in c.Saves) d.Add("  " + s.KindLabel + " · " + s.Time.ToString("dd.MM.yyyy HH:mm", Inv) + (s.Partners.Length > 0 ? " · " + s.Partners : ""));
                    return d;
                };
                p.OnEnter = delegate (int i)
                {
                    if (i < 0 || i >= list.Count) return;
                    charOpen = charOpen == list[i].Name ? null : list[i].Name;
                    BuildChars(p, r);
                };
                p.Hot[ConsoleKey.O] = delegate () { if (p.Sel >= 0 && p.Sel < list.Count) ShowInFolder(list[p.Sel].Saves[0].Scop); };
                p.Hot[ConsoleKey.B] = delegate () { if (p.Sel >= 0 && p.Sel < list.Count) CharBackup(r, list[p.Sel]); };
                p.Hot[ConsoleKey.Delete] = delegate () { if (p.Sel >= 0 && p.Sel < list.Count) CharDelete(r, list[p.Sel]); };
                p.Hot[ConsoleKey.R] = delegate () { StartCharScan(r); SetMsg("Читаю сейвы…", CMuted, 2); };
                p.Keys = "[Enter] Сейвы  [O] Открыть папку  [B] Резервная копия  [Del] Удалить…  [R] Обновить  [Esc] Назад";
            }
            p.Data = Dict("state", state, "msg", msgText, "hint", CharsHint, "friend", friend, "friendHint", CharsFriendHint, "dir", r != null ? Chars.SaveDir(r) : "", "chars", cl);
        }

        void CharBackup(string r, CharInfo c)
        {
            charSelName = c.Name;
            RunJob("Копирую сейвы «" + c.Name + "» в архив…", delegate (Job j) { return Chars.Backup(r, c, DateTime.Now); }, delegate (Job j)
            {
                ShowChars(r, true);
                if (j.Err != null) SetMsg("Копия не получилась: " + j.Err, CBad, 10);
                else SetMsg("Копия готова: " + (string)j.Res, COk, 12);
            });
        }

        void CharDelete(string r, CharInfo c)
        {
            if (Mover.Running(r).Count > 0) { SetMsg("Сначала закрой игру", CWarn, 6); return; }
            charSelName = c.Name;
            int nf = c.FileCount;
            string text = "Удалить персонажа «" + c.Name + "»: " + CharCount(c.Saves.Count) + " (" + nf + " " + Plural(nf, "файл", "файла", "файлов") + ")? Сначала сделаю резервную копию, потом файлы уйдут в Корзину.";
            ShowConfirm("УДАЛИТЬ ПЕРСОНАЖА", text, "Удалить", "chars", delegate () { CharDeleteGo(r, c); }, delegate () { ShowChars(r, true); });
        }

        void CharDeleteGo(string r, CharInfo c)
        {
            if (Mover.Running(r).Count > 0) { ShowChars(r, true); SetMsg("Сначала закрой игру", CWarn, 6); return; }
            bool bin = !simulate;
            RunJob("Удаляю «" + c.Name + "»: сначала копия…", delegate (Job j)
            {
                string zip;
                try { zip = Chars.Backup(r, c, DateTime.Now); }
                catch (Exception e) { throw new Exception("копия не получилась, ничего не удалено — " + e.Message); }
                if (j.Cancel) throw new Exception("отменено после копии, файлы не тронуты");
                if (Mover.Running(r).Count > 0) throw new Exception("Сначала закрой игру. Копия сделана (" + zip + "), файлы не тронуты");
                List<string> files = new List<string>();
                foreach (SaveInfo s in c.Saves) files.AddRange(s.Files);
                try { Chars.DeleteFiles(files, bin); }
                catch (Exception e) { throw new Exception("копия есть (" + zip + "), но файлы удалились не все — " + e.Message); }
                return zip;
            }, delegate (Job j)
            {
                charScan = null;
                ShowChars(r, true);
                if (j.Err != null) SetMsg("Не удалил: " + j.Err, CBad, 12);
                else SetMsg("Удалено в Корзину, копия: " + (string)j.Res, COk, 14);
            });
        }

        // ------------------------------------------------------------ -Simulate: a fake game folder with saves
        static void MakeSave(string dir, string b, DateTime t, byte[] dds, byte[] peers)
        {
            File.WriteAllBytes(Path.Combine(dir, b + ".scop"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            File.WriteAllBytes(Path.Combine(dir, b + ".scoc"), new byte[] { 9, 8, 7, 6 });
            if (dds != null) File.WriteAllBytes(Path.Combine(dir, b + ".dds"), dds);
            if (peers != null) File.WriteAllBytes(Path.Combine(dir, b + ".xrr_peers"), peers);
            foreach (string e in new string[] { ".scop", ".scoc", ".dds", ".xrr_peers" })
            {
                string f = Path.Combine(dir, b + e);
                if (File.Exists(f)) File.SetLastWriteTime(f, t);
            }
        }

        static void MakeCharsRoot(string d)
        {
            DateTime now = DateTime.Now;
            string sd = Path.Combine(d, @"ANOMALY\appdata\savedgames");
            Directory.CreateDirectory(sd);
            byte[] junk = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            byte[] badMagic = Chars.MakePeers(1, "foreveryoung"); badMagic[0] = (byte)'Y';
            byte[] cut = Chars.MakePeers(1, "foreveryoung"); Array.Resize(ref cut, 17);   // the nick has no end
            // katana_psych: 5 saves, the newest has one partner
            MakeSave(sd, "katana_psych - quicksave_5", now.AddMinutes(-5), Chars.MakeDemoDds(0), Chars.MakePeers(1, "foreveryoung"));
            MakeSave(sd, "katana_psych - quicksave_4", now.AddHours(-2), junk, Chars.MakePeers(1, "foreveryoung"));
            MakeSave(sd, "katana_psych - autosave", now.AddHours(-3), Chars.MakeDemoDds(1), null);
            MakeSave(sd, "katana_psych - sleep", now.AddDays(-1), Chars.MakeDemoDds(2), Chars.MakePeers(2, "foreveryoung"));
            MakeSave(sd, "katana_psych - DAO tempsave", now.AddDays(-2), null, null);
            // a second hero: two partners
            MakeSave(sd, "Волк - autosave", now.AddHours(-1), Chars.MakeDemoDds(3), Chars.MakePeers(2, "Лис"));
            MakeSave(sd, "Волк - quicksave", now.AddHours(-30), Chars.MakeDemoDds(1), null);
            // a hero with one campfire save
            MakeSave(sd, "Тихий - campfire_cordon", now.AddDays(-1.5), Chars.MakeDemoDds(2), null);
            // saves made by hand in the menu: no character
            MakeSave(sd, "111", now.AddDays(-3), null, badMagic);
            MakeSave(sd, "dooxoti", now.AddDays(-4), junk, cut);
            // not saves
            File.WriteAllText(Path.Combine(sd, "discord_rpc.json"), "{}");
            File.WriteAllText(Path.Combine(sd, "gc_stats.json"), "{}");
            File.WriteAllText(Path.Combine(sd, "dotify_now.txt"), "x");
        }

        // selftest: returns "True" or "FAIL: names of the checks that failed"
        string RunCharsSim()
        {
            List<string> bad = new List<string>();
            Action<string, bool> chk = delegate (string n, bool ok) { if (!ok) bad.Add(n); };
            Action<string> em = ViewCheck;
            string oldRoot = simCharsRoot, tmp = Path.Combine(Path.GetTempPath(), "gc_media_chars_" + Guid.NewGuid().ToString("N"));
            Func<string, List<string>> oldRun = Mover.Running;
            bool oldSync = syncJobs;
            try
            {
                MakeCharsRoot(tmp);
                simCharsRoot = tmp;
                syncJobs = true;
                string sd = Chars.SaveDir(tmp), td = Path.Combine(tmp, "_thumbs");
                Mover.Running = delegate (string rr) { return new List<string>(); };

                // grouping, kind labels, sort order
                List<CharInfo> l = Chars.Scan(sd, td);
                chk("count", l.Count == 4);
                chk("order", l.Count == 4 && l[0].Name == "katana_psych" && l[1].Name == "Волк" && l[2].Name == "Тихий" && l[3].Name == Chars.NoName);
                chk("counts", l.Count == 4 && l[0].Saves.Count == 5 && l[1].Saves.Count == 2 && l[2].Saves.Count == 1 && l[3].Saves.Count == 2);
                string kinds = "";
                if (l.Count == 4) foreach (SaveInfo s in l[0].Saves) kinds += s.KindLabel + "|";
                chk("kinds", kinds == "Быстрое 5|Быстрое 4|Автосохранение|Сон|Временное (DAO)|");
                chk("kindCampfire", l.Count == 4 && l[2].Saves[0].KindLabel == "У костра");
                chk("kindOther", Chars.KindLabel("quicksave") == "Быстрое" && Chars.KindLabel("quicksave_x") == "quicksave_x" && Chars.KindLabel("foo") == "foo" && l.Count == 4 && l[1].Saves[1].KindLabel == "Быстрое");
                chk("unnamed", l.Count == 4 && l[3].Unnamed && l[3].Saves[0].Kind == "111" && l[3].Saves[1].Kind == "dooxoti" && l[3].Saves[0].KindLabel == "111");
                string k2; bool u2;
                chk("split", Chars.SplitName("a - b - c", out k2, out u2) == "a" && k2 == "b - c" && !u2 && Chars.SplitName(" - x", out k2, out u2) == Chars.NoName && u2);
                chk("files", l.Count == 4 && l[0].FileCount == 17 && l[3].FileCount == 7);

                // partners
                chk("peers1", l.Count == 4 && l[0].Partners == "foreveryoung" && l[0].Saves[3].Partners == "foreveryoung и ещё 1");
                chk("peers2", l.Count == 4 && l[1].Partners == "Лис и ещё 1" && l[1].Saves[1].Partners == "");
                chk("peersBad", l.Count == 4 && l[3].Partners == "" && l[3].Saves[1].Partners == "");
                string f1 = null; int c1 = 0;
                Func<byte[], bool> pp = delegate (byte[] b0) { return Chars.ParsePeers(b0, b0.Length, out f1, out c1); };
                bool pe = pp(Chars.MakePeers(1, "ник")) && f1 == "ник" && c1 == 1;
                pe = pe && !pp(Chars.MakePeers(17, "a")) && pp(Chars.MakePeers(0, "a")) && f1 == null;
                pe = pe && !pp(Chars.MakePeers(1, "a\u0001b")) && !pp(Chars.MakePeers(1, new string('x', 70))) && !pp(new byte[] { 1, 2, 3 });
                chk("peersParse", pe && Chars.ReadPartners(Path.Combine(sd, "nothing.xrr_peers")) == "");

                // DXT1: known blocks, exact colours
                byte[] blk = { 0x00, 0xF8, 0x1F, 0x00, 0xE4, 0, 0, 0 };   // c0 = red, c1 = blue (c0 > c1): 4 colours, row 0 = c0 c1 c2 c3
                int w, h; byte[] px;
                bool dOk = Chars.DecodeDxt1(Chars.MakeDds(4, 4, blk), out w, out h, out px) && w == 4 && h == 4
                    && px[0] == 0 && px[1] == 0 && px[2] == 255 && px[3] == 255          // p0 red
                    && px[4] == 255 && px[5] == 0 && px[6] == 0 && px[7] == 255          // p1 blue
                    && px[8] == 85 && px[9] == 0 && px[10] == 170 && px[11] == 255       // p2 (2*red + blue) / 3
                    && px[12] == 170 && px[13] == 0 && px[14] == 85 && px[15] == 255;    // p3 (red + 2*blue) / 3
                byte[] blk2 = { 0x1F, 0x00, 0x00, 0xF8, 0xE4, 0, 0, 0 };  // c0 = blue < c1 = red: 3 colours + transparent
                bool dOk2 = Chars.DecodeDxt1(Chars.MakeDds(4, 4, blk2), out w, out h, out px) && px[8] == 127 && px[9] == 0 && px[10] == 127 && px[11] == 255 && px[15] == 0 && px[12] == 0;
                byte[] notDxt = Chars.MakeDds(4, 4, blk); notDxt[87] = (byte)'5';   // DXT5
                byte[] shortDds = new byte[200];
                chk("dxt1", dOk && dOk2 && !Chars.DecodeDxt1(notDxt, out w, out h, out px) && !Chars.DecodeDxt1(new byte[] { 1, 2, 3 }, out w, out h, out px)
                    && !Chars.DecodeDxt1(Chars.MakeDds(128, 128, new byte[16]), out w, out h, out px) && !Chars.DecodeDxt1(shortDds, out w, out h, out px));

                // PNG + cache + route
                string th = l.Count == 4 ? l[0].Thumb : null, thFile = th == null ? null : Path.Combine(td, th);
                bool png = false;
                if (thFile != null && File.Exists(thFile))
                {
                    byte[] pb = File.ReadAllBytes(thFile);
                    png = pb.Length > 100 && pb[0] == 0x89 && pb[1] == 0x50 && pb[2] == 0x4E && pb[3] == 0x47;
                    using (SD.Bitmap bm = new SD.Bitmap(thFile)) png = png && bm.Width == 128 && bm.Height == 128;
                }
                chk("thumb", png && l[1].Thumb != null && l[2].Thumb != null);
                chk("thumbNone", l.Count == 4 && l[3].Thumb == null && Chars.ThumbFor(Path.Combine(sd, "katana_psych - quicksave_4.dds"), td) == null && Chars.ThumbFor(Path.Combine(sd, "nothing.dds"), td) == null);
                DateTime w1 = thFile != null && File.Exists(thFile) ? File.GetLastWriteTimeUtc(thFile) : DateTime.MinValue;
                System.Threading.Thread.Sleep(30);
                List<CharInfo> l2 = Chars.Scan(sd, td);
                chk("thumbCache", l2.Count == 4 && l2[0].Thumb == th && File.GetLastWriteTimeUtc(thFile) == w1);
                chk("route", th != null && Chars.ThumbPath(td, th) == thFile && Chars.ThumbPath(td, "..\\" + th) == null && Chars.ThumbPath(td, th.ToUpperInvariant()) == null
                    && Chars.ThumbPath(td, "abc.png") == null && Chars.ThumbPath(td, new string('a', 40) + ".png") == null && Chars.ThumbPath(td, th + "x") == null
                    && Chars.ThumbPath(td, "") == null && Chars.ThumbPath(td, null) == null && Chars.ThumbPath(td, th.Substring(0, 39) + "g.png") == null
                    && Chars.ThumbPath(td, "x/" + th) == null && Chars.ThumbPath(td, Chars.ThumbName("zz", 1, 1)) == null);
                // the cache cleanup: a 40-day-old file goes, a fresh one stays
                string oldPng = Path.Combine(td, new string('b', 40) + ".png");
                File.WriteAllBytes(oldPng, new byte[] { 1 });
                File.SetLastWriteTimeUtc(oldPng, DateTime.UtcNow.AddDays(-40));
                Chars.ThumbClean(td);
                chk("thumbClean", !File.Exists(oldPng) && thFile != null && File.Exists(thFile));

                // the page
                screen = 3; pg = null; msg = null; charScan = null;
                HubKey(Key(ConsoleKey.C, 'c')); em("hub: [C] characters");
                Dictionary<string, object> pdata = pg != null ? pg.Data : null;
                List<object> cl = pdata == null ? null : pdata["chars"] as List<object>;
                chk("page", pg != null && pg.Kind == "chars" && pg.Items != null && pg.Items.Count == 4 && cl != null && cl.Count == 4 && (string)pdata["state"] == "list");
                Dictionary<string, object> c0 = cl != null && cl.Count > 0 ? cl[0] as Dictionary<string, object> : null;
                chk("pageData", c0 != null && (string)c0["name"] == "katana_psych" && (string)c0["count"] == "5 сейвов" && ((string)c0["thumb"]).StartsWith(SavesBase) && (string)c0["partners"] == "foreveryoung" && !(bool)c0["open"]
                    && pg.Lines.Count == 1 && pg.Lines[0] == CharsHint);
                HubKey(Key(ConsoleKey.Enter, '\r')); em("hub: [C] characters, expanded");
                cl = pg.Data["chars"] as List<object>;
                c0 = cl[0] as Dictionary<string, object>;
                chk("expand", (bool)c0["open"] && ((List<object>)c0["saves"]).Count == 5 && pg.Detail(0).Count == 6);
                HubKey(Key(ConsoleKey.DownArrow, '\0'));
                HubKey(Key(ConsoleKey.Enter, '\r'));
                cl = pg.Data["chars"] as List<object>;
                chk("expandOne", !(bool)((Dictionary<string, object>)cl[0])["open"] && (bool)((Dictionary<string, object>)cl[1])["open"] && pg.Sel == 1);
                HubKey(Key(ConsoleKey.Enter, '\r'));
                chk("collapse", !(bool)((Dictionary<string, object>)((List<object>)pg.Data["chars"])[1])["open"]);
                HubKey(Key(ConsoleKey.UpArrow, '\0'));
                simOpened.Clear();
                HubKey(Key(ConsoleKey.O, 'o'));
                chk("openFolder", simOpened.Count == 1 && simOpened[0].StartsWith("select:") && simOpened[0].EndsWith("katana_psych - quicksave_5.scop"));

                // backup refused: the backup folder is a file
                string coop = Path.Combine(tmp, "GAMMA Coop");
                Directory.CreateDirectory(coop);
                string bk = Path.Combine(coop, "saves_backup");
                File.WriteAllText(bk, "block");
                HubKey(Key(ConsoleKey.DownArrow, '\0')); HubKey(Key(ConsoleKey.DownArrow, '\0'));   // «Тихий»
                HubKey(Key(ConsoleKey.B, 'b')); em("hub: [C] characters, backup failed");
                chk("backupFail", pg != null && pg.Kind == "chars" && msg != null && msg.StartsWith("Копия не получилась") && !Directory.Exists(bk));
                chk("selKept", pg != null && pg.Sel == 2);
                chk("plural", CharCount(1) == "1 сейв" && CharCount(2) == "2 сейва" && CharCount(5) == "5 сейвов" && CharCount(11) == "11 сейвов" && CharCount(21) == "21 сейв" && CharCount(0) == "0 сейвов");
                HubKey(Key(ConsoleKey.Delete, '\0'));
                chk("confirmShown", pg != null && pg.Kind == "confirm");
                HubKey(Key(ConsoleKey.Enter, '\r')); em("hub: [C] characters, delete without backup");
                chk("deleteNoBackup", pg != null && pg.Kind == "chars" && msg != null && msg.Contains("ничего не удалено") && File.Exists(Path.Combine(sd, "Тихий - campfire_cordon.scop")) && File.Exists(Path.Combine(sd, "Тихий - campfire_cordon.dds")));
                File.Delete(bk);

                // backup of a character
                HubKey(Key(ConsoleKey.UpArrow, '\0')); HubKey(Key(ConsoleKey.UpArrow, '\0'));
                HubKey(Key(ConsoleKey.B, 'b')); em("hub: [C] characters, backup done");
                string[] zips = Directory.Exists(bk) ? Directory.GetFiles(bk, "katana_psych_*.zip") : new string[0];
                int ents = -1; bool flat = false;
                if (zips.Length == 1)
                    using (ZipArchive za = ZipFile.OpenRead(zips[0]))
                    {
                        ents = za.Entries.Count; flat = true;
                        foreach (ZipArchiveEntry en in za.Entries) if (en.FullName.IndexOf('/') >= 0 || en.FullName.IndexOf('\\') >= 0) flat = false;
                    }
                chk("backup", zips.Length == 1 && ents == l[0].FileCount && flat && msg != null && msg.StartsWith("Копия готова: ") && msg.Contains(zips[0]) && pg != null && pg.Kind == "chars");
                chk("backupKeep", File.Exists(Path.Combine(sd, "katana_psych - quicksave_5.scop")));
                chk("safeName", Chars.SafeName(new CharInfo { Name = "a:b?c" }) == "a_b_c" && Chars.SafeName(new CharInfo { Name = Chars.NoName, Unnamed = true }) == "unnamed" && Chars.SafeName(new CharInfo { Name = "..." }) == "unnamed");

                // delete refused while the game runs
                Mover.Running = delegate (string rr) { return new List<string> { "AnomalyDX11AVX.exe" }; };
                msg = null;
                HubKey(Key(ConsoleKey.Delete, '\0')); em("hub: [C] characters, delete refused");
                chk("deleteRunning", pg != null && pg.Kind == "chars" && msg == "Сначала закрой игру" && File.Exists(Path.Combine(sd, "katana_psych - quicksave_5.scop")));
                Mover.Running = delegate (string rr) { return new List<string>(); };

                // delete: confirm text, backup first, files gone, list refreshed
                int filesBefore = l[0].FileCount;
                HubKey(Key(ConsoleKey.Delete, '\0')); em("hub: [C] confirm delete");
                chk("confirmText", pg != null && pg.Kind == "confirm" && pg.Lines.Count > 0 && pg.WText[0] == "Удалить персонажа «katana_psych»: 5 сейвов (" + filesBefore + " файлов)? Сначала сделаю резервную копию, потом файлы уйдут в Корзину."
                    && pg.Keys.Contains("[Enter] Удалить"));
                HubKey(Key(ConsoleKey.Escape, (char)27));
                chk("confirmEsc", pg != null && pg.Kind == "chars" && File.Exists(Path.Combine(sd, "katana_psych - quicksave_5.scop")));
                HubKey(Key(ConsoleKey.Delete, '\0'));
                HubKey(Key(ConsoleKey.Enter, '\r')); em("hub: [C] characters, deleted");
                string[] zips2 = Directory.GetFiles(bk, "katana_psych_*.zip");
                bool gone = true;
                foreach (string f in Directory.GetFiles(sd)) if (Path.GetFileName(f).StartsWith("katana_psych")) gone = false;
                chk("deleted", gone && zips2.Length == 2 && msg != null && msg.StartsWith("Удалено в Корзину, копия: ") && pg != null && pg.Kind == "chars" && pg.Items != null && pg.Items.Count == 3 && pg.Items[0].StartsWith("Волк"));
                int ents2 = -1;
                foreach (string z in zips2) using (ZipArchive za = ZipFile.OpenRead(z)) if (za.Entries.Count == filesBefore) ents2 = za.Entries.Count;
                chk("deletedBackup", ents2 == filesBefore);
                chk("othersKept", File.Exists(Path.Combine(sd, "Волк - autosave.scop")) && File.Exists(Path.Combine(sd, "111.scop")) && File.Exists(Path.Combine(sd, "discord_rpc.json")));

                // friend hint, empty states
                simCharsFriend = true;
                HubKey(Key(ConsoleKey.R, 'r')); PumpHub(); em("hub: [C] characters, friend");
                chk("friendHint", pg != null && pg.Kind == "chars" && (bool)pg.Data["friend"] && pg.Lines.Contains(CharsFriendHint) && pg.Lines[0] == CharsHint);
                simCharsFriend = false;
                HubKey(Key(ConsoleKey.R, 'r')); PumpHub();
                chk("noFriendHint", !(bool)pg.Data["friend"] && !pg.Lines.Contains(CharsFriendHint));
                HubKey(Key(ConsoleKey.Escape, (char)27));
                foreach (string f in Directory.GetFiles(sd, "*.scop")) File.Delete(f);   // only loose files left
                HubKey(Key(ConsoleKey.C, 'c')); em("hub: [C] characters, no saves");
                chk("emptyNoScop", pg != null && pg.Kind == "chars" && (string)pg.Data["state"] == "empty" && pg.Items == null && pg.WText.Contains("Сейвов пока нет — они появятся после первой игры"));
                HubKey(Key(ConsoleKey.Escape, (char)27));
                Directory.Delete(sd, true);
                HubKey(Key(ConsoleKey.C, 'c'));
                chk("emptyNoDir", pg != null && (string)pg.Data["state"] == "empty");
                HubKey(Key(ConsoleKey.Escape, (char)27));
                simCharsNoGame = true;
                HubKey(Key(ConsoleKey.C, 'c')); em("hub: [C] characters, no game");
                chk("noGame", pg != null && pg.Kind == "chars" && (string)pg.Data["state"] == "nogame" && pg.WText.Contains("Сначала установи игру") && pg.Items == null);
                HubKey(Key(ConsoleKey.Escape, (char)27));
                chk("backHome", pg == null);
            }
            catch (Exception ex) { bad.Add("исключение: " + ex.Message + " @" + ex.StackTrace.Split('\n')[0].Trim()); }
            finally
            {
                Mover.Running = oldRun;
                simCharsNoGame = false; simCharsFriend = false;
                simCharsRoot = oldRoot; charScan = null; charOpen = null; charSelName = null;
                syncJobs = oldSync;
                try { Directory.Delete(tmp, true); } catch (Exception) { }
                screen = 3; pg = null; msg = null;
            }
            return bad.Count == 0 ? "True" : "FAIL: " + string.Join(", ", bad.ToArray());
        }
    }
}
