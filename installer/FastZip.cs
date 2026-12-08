using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace GammaCoop
{
    // Own zip writer/reader for the host build: lets an unchanged file be copied from the previous zip without deflating it again.
    // Seekable output only: the local header is written first and CRC / sizes are patched in afterwards (no data descriptors).
    // Zip64 is used whenever a size / offset is over 4 GB or there are 65535+ entries.

    public class ZipOldEntry
    {
        public string Name;
        public ushort Method;
        public uint Crc;
        public long CSize, USize, Offset;   // Offset = local header
    }

    public static class Crc32
    {
        static readonly uint[] T = MakeTable();
        static uint[] MakeTable()
        {
            uint[] t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }
        // running value: start with 0, feed the previous result back in
        public static uint Update(uint crc, byte[] b, int off, int n)
        {
            uint c = ~crc;
            for (int i = off; i < off + n; i++) c = T[(c ^ b[i]) & 0xFF] ^ (c >> 8);
            return ~c;
        }
    }

    public static class FastZipReader
    {
        const long Max32 = 0xFFFFFFFFL;
        static ushort U16(byte[] b, int p) { return (ushort)(b[p] | (b[p + 1] << 8)); }
        static uint U32(byte[] b, int p) { return (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24)); }
        static long U64(byte[] b, int p) { return (long)(U32(b, p) | ((ulong)U32(b, p + 4) << 32)); }

        static byte[] ReadAt(Stream s, long pos, int n)
        {
            if (pos < 0 || pos + n > s.Length) throw new InvalidDataException("zip: выход за пределы файла");
            byte[] b = new byte[n];
            s.Position = pos;
            int got = 0;
            while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) throw new InvalidDataException("zip: файл оборван"); got += r; }
            return b;
        }

        // central directory of a zip: entry name -> info
        public static Dictionary<string, ZipOldEntry> ReadDirectory(Stream s)
        {
            long len = s.Length;
            int tail = (int)Math.Min(len, 65557);
            byte[] t = ReadAt(s, len - tail, tail);
            int p = -1;
            for (int i = tail - 22; i >= 0; i--) if (t[i] == 0x50 && t[i + 1] == 0x4b && t[i + 2] == 5 && t[i + 3] == 6) { p = i; break; }
            if (p < 0) throw new InvalidDataException("zip: нет записи конца архива");
            long total = U16(t, p + 10), cdSize = U32(t, p + 12), cdOff = U32(t, p + 16);
            if (total == 0xFFFF || cdSize == Max32 || cdOff == Max32)
            {
                byte[] l = ReadAt(s, len - tail + p - 20, 20);
                if (U32(l, 0) != 0x07064b50) throw new InvalidDataException("zip: нет zip64-указателя");
                byte[] r = ReadAt(s, U64(l, 8), 56);
                if (U32(r, 0) != 0x06064b50) throw new InvalidDataException("zip: нет zip64-записи конца");
                total = U64(r, 32); cdSize = U64(r, 40); cdOff = U64(r, 48);
            }
            byte[] cd = ReadAt(s, cdOff, (int)cdSize);
            Dictionary<string, ZipOldEntry> res = new Dictionary<string, ZipOldEntry>(StringComparer.Ordinal);
            Encoding cp437 = Encoding.GetEncoding(437);
            int q = 0;
            for (long n = 0; n < total; n++)
            {
                if (q + 46 > cd.Length || U32(cd, q) != 0x02014b50) throw new InvalidDataException("zip: сломан каталог");
                ushort flags = U16(cd, q + 8);
                ZipOldEntry e = new ZipOldEntry();
                e.Method = U16(cd, q + 10); e.Crc = U32(cd, q + 16);
                e.CSize = U32(cd, q + 20); e.USize = U32(cd, q + 24); e.Offset = U32(cd, q + 42);
                int nl = U16(cd, q + 28), el = U16(cd, q + 30), cl = U16(cd, q + 32);
                if (q + 46 + nl + el + cl > cd.Length) throw new InvalidDataException("zip: сломан каталог");
                e.Name = ((flags & 0x0800) != 0 ? Encoding.UTF8 : cp437).GetString(cd, q + 46, nl);
                int x = q + 46 + nl, xe = x + el;
                while (x + 4 <= xe)
                {
                    int id = U16(cd, x), sz = U16(cd, x + 2), k = x + 4;
                    if (id == 1)
                    {
                        if (e.USize == Max32 && k + 8 <= xe) { e.USize = U64(cd, k); k += 8; }
                        if (e.CSize == Max32 && k + 8 <= xe) { e.CSize = U64(cd, k); k += 8; }
                        if (e.Offset == Max32 && k + 8 <= xe) { e.Offset = U64(cd, k); k += 8; }
                    }
                    x += 4 + sz;
                }
                res[e.Name] = e;
                q += 46 + nl + el + cl;
            }
            return res;
        }

        // where the (still compressed) data of an entry starts: taken from the LOCAL header, its extra field can differ from the central one
        public static long DataStart(Stream s, ZipOldEntry e)
        {
            byte[] h = ReadAt(s, e.Offset, 30);
            if (U32(h, 0) != 0x04034b50) throw new InvalidDataException("zip: нет локального заголовка у " + e.Name);
            return e.Offset + 30 + U16(h, 26) + U16(h, 28);
        }
    }

    public class FastZipWriter : IDisposable
    {
        public static bool ForceZip64;   // tests only: write every entry the zip64 way

        class Rec
        {
            public byte[] Name;
            public ushort Method, Date, Time;
            public uint Crc;
            public long CSize, USize, Offset;
            public bool Z64;
        }

        const long Max32 = 0xFFFFFFFFL;
        readonly Stream s;
        readonly bool force;
        readonly List<Rec> recs = new List<Rec>();

        public FastZipWriter(Stream stream) { s = stream; force = ForceZip64; }

        public int Count { get { return recs.Count; } }

        Rec Start(string name, DateTime time, ushort method, bool z64)
        {
            Rec r = new Rec();
            r.Name = new UTF8Encoding(false).GetBytes(name);
            r.Method = method; r.Z64 = z64;
            if (time.Year < 1980 || time.Year > 2099) time = DateTime.Now;
            r.Date = (ushort)(((time.Year - 1980) << 9) | (time.Month << 5) | time.Day);
            r.Time = (ushort)((time.Hour << 11) | (time.Minute << 5) | (time.Second / 2));
            r.Offset = s.Position;
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            w.Write(0x04034b50); w.Write((ushort)(z64 ? 45 : 20)); w.Write((ushort)0x0800); w.Write(method); w.Write(r.Time); w.Write(r.Date);
            w.Write(0); w.Write(z64 ? 0xFFFFFFFFu : 0u); w.Write(z64 ? 0xFFFFFFFFu : 0u);
            w.Write((ushort)r.Name.Length); w.Write((ushort)(z64 ? 20 : 0));
            w.Write(r.Name);
            if (z64) { w.Write((ushort)1); w.Write((ushort)16); w.Write(0L); w.Write(0L); }
            w.Flush();
            s.Write(ms.GetBuffer(), 0, (int)ms.Length);
            return r;
        }

        void Finish(Rec r, uint crc, long csize, long usize)
        {
            r.Crc = crc; r.CSize = csize; r.USize = usize;
            long end = s.Position;
            BinaryWriter w = new BinaryWriter(s);
            s.Position = r.Offset + 14;
            w.Write(crc);
            if (r.Z64) { s.Position = r.Offset + 30 + r.Name.Length + 4; w.Write(usize); w.Write(csize); }
            else { w.Write((uint)csize); w.Write((uint)usize); }
            w.Flush();
            s.Position = end;
            recs.Add(r);
        }

        // reads the input once: deflates it into the zip while computing SHA-256 and CRC32
        Rec AddCore(string name, DateTime time, Stream input, Func<bool> aborted, out string sha, out long size)
        {
            long len = input.Length;
            ushort method = len == 0 ? (ushort)0 : (ushort)8;
            Rec r = Start(name, time, method, force || len >= 0xF0000000L);
            long dataStart = s.Position;
            uint crc = 0; size = 0;
            byte[] buf = new byte[81920];
            using (SHA256 h = SHA256.Create())
            {
                Stream o = method == 8 ? new DeflateStream(s, CompressionLevel.Optimal, true) : s;
                try
                {
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (aborted != null && aborted()) throw new OperationCanceledException();
                        h.TransformBlock(buf, 0, n, null, 0); crc = Crc32.Update(crc, buf, 0, n); o.Write(buf, 0, n); size += n;
                    }
                }
                finally { if (method == 8) o.Dispose(); }
                h.TransformFinalBlock(buf, 0, 0);
                sha = BitConverter.ToString(h.Hash).Replace("-", "").ToLowerInvariant();
            }
            Finish(r, crc, s.Position - dataStart, size);
            return r;
        }

        // a file from disk; returns its SHA-256 (lower-case hex) and the byte count
        public string AddFile(string name, string srcPath, DateTime time, Func<bool> aborted, out long size)
        {
            string sha;
            using (FileStream src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                AddCore(name, time, src, aborted, out sha, out size);
            return sha;
        }

        public void AddBytes(string name, byte[] data, DateTime time)
        {
            string sha; long size;
            AddCore(name, time, new MemoryStream(data), null, out sha, out size);
        }

        // the already compressed bytes of an entry of an older zip, as they are
        public void AddRaw(string name, ZipOldEntry e, Stream old, DateTime time, Func<bool> aborted)
        {
            Rec r = Start(name, time, e.Method, force || e.CSize >= Max32 || e.USize >= Max32);
            old.Position = FastZipReader.DataStart(old, e);
            byte[] buf = new byte[81920];
            long left = e.CSize;
            while (left > 0)
            {
                if (aborted != null && aborted()) throw new OperationCanceledException();
                int n = old.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) throw new InvalidDataException("zip: данные записи оборваны: " + e.Name);
                s.Write(buf, 0, n); left -= n;
            }
            Finish(r, e.Crc, e.CSize, e.USize);
        }

        // central directory + end record
        public void Finish()
        {
            long cdOff = s.Position;
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            foreach (Rec r in recs)
            {
                bool bigSize = r.Z64 || r.CSize >= Max32 || r.USize >= Max32;
                bool bigOff = force || r.Offset >= Max32;
                int el = (bigSize ? 16 : 0) + (bigOff ? 8 : 0);
                ushort ver = (ushort)(bigSize || bigOff ? 45 : 20);
                w.Write(0x02014b50); w.Write(ver); w.Write(ver); w.Write((ushort)0x0800); w.Write(r.Method); w.Write(r.Time); w.Write(r.Date);
                w.Write(r.Crc); w.Write(bigSize ? 0xFFFFFFFFu : (uint)r.CSize); w.Write(bigSize ? 0xFFFFFFFFu : (uint)r.USize);
                w.Write((ushort)r.Name.Length); w.Write((ushort)(el > 0 ? el + 4 : 0)); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0);
                w.Write(bigOff ? 0xFFFFFFFFu : (uint)r.Offset);
                w.Write(r.Name);
                if (el > 0)
                {
                    w.Write((ushort)1); w.Write((ushort)el);
                    if (bigSize) { w.Write(r.USize); w.Write(r.CSize); }
                    if (bigOff) w.Write(r.Offset);
                }
            }
            w.Flush();
            s.Write(ms.GetBuffer(), 0, (int)ms.Length);
            long cdSize = s.Position - cdOff;
            long n = recs.Count;
            bool z64 = force || n >= 0xFFFF || cdOff >= Max32 || cdSize >= Max32;
            ms = new MemoryStream();
            w = new BinaryWriter(ms);
            if (z64)
            {
                long z64Pos = s.Position;
                w.Write(0x06064b50); w.Write(44L); w.Write((ushort)45); w.Write((ushort)45); w.Write(0); w.Write(0); w.Write(n); w.Write(n); w.Write(cdSize); w.Write(cdOff);
                w.Write(0x07064b50); w.Write(0); w.Write(z64Pos); w.Write(1);
            }
            w.Write(0x06054b50); w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)Math.Min(n, 0xFFFFL)); w.Write((ushort)Math.Min(n, 0xFFFFL));
            w.Write(z64 ? 0xFFFFFFFFu : (uint)cdSize); w.Write(z64 ? 0xFFFFFFFFu : (uint)cdOff); w.Write((ushort)0);
            w.Flush();
            s.Write(ms.GetBuffer(), 0, (int)ms.Length);
            s.Flush();
        }

        public void Dispose() { s.Dispose(); }
    }
}
