using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BoonOverlay
{
    /// <summary>
    /// Extract only the required icons from the installed GUI.pkg so game art stays out of the distribution.
    /// Cache the extracted icons locally for later launches.
    /// </summary>
    public static class Art
    {
        static readonly Dictionary<string, ImageSource> images = new Dictionary<string, ImageSource>();
        public static bool Ready { get; private set; }
        /// <summary>True once loading has finished, even if some assets were unavailable.</summary>
        public static bool Done { get; private set; }
        public static ImageSource Get(string id) { lock (images) return images.TryGetValue(id, out var i) ? i : null; }

        sealed class Spot { public string Atlas; public int X, Y, W, H; }

        static readonly object once = new object();
        public static void Load(string gameRoot, Dictionary<string, string> icons)
        {
            lock (once) try { if (!Ready) LoadAll(gameRoot, icons); } finally { Done = true; }
        }

        static void LoadAll(string gameRoot, Dictionary<string, string> icons)
        {
            var pkg = new FileInfo(Path.Combine(gameRoot, "Content", "Packages", "1080p", "GUI.pkg"));
            // Refresh the cache after the game updates.
            var cache = Path.Combine(Path.GetDirectoryName(Watcher.LogFile), "art", pkg.Length + "-" + pkg.LastWriteTimeUtc.Ticks);
            var missing = icons.Where(i => !File.Exists(Path.Combine(cache, i.Key + ".png"))).ToDictionary(i => i.Key, i => i.Value);
            if (missing.Count > 0) { Directory.CreateDirectory(cache); Extract(pkg.FullName, missing, cache); }
            foreach (var id in icons.Keys)
            {
                var file = Path.Combine(cache, id + ".png");
                if (!File.Exists(file)) continue;
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(file); b.EndInit(); b.Freeze();
                lock (images) images[id] = b;
            }
            Ready = true;
        }

        static void Extract(string pkg, Dictionary<string, string> want, string folder)
        {
            var spots = Find(File.ReadAllBytes(pkg + "_manifest"), want);
            using (var f = new BinaryReader(File.OpenRead(pkg)))
            {
                f.ReadInt32();
                while (f.BaseStream.Position < f.BaseStream.Length)
                {
                    byte[] d;
                    if (f.ReadByte() != 0) { int n = Big(f.ReadBytes(4), 0); d = SaveReader.Unpack(f.ReadBytes(n), 0, n); }
                    else d = f.ReadBytes(32 << 20);
                    for (int p = 0; p < d.Length && d[p] == 0xAD;)
                    {
                        p++;
                        var name = Text(d, ref p); int size = Big(d, p); p += 4;
                        // The 10-byte XNB header precedes the format, width, height, mip count, and size. Format 28 is BC7.
                        if (BitConverter.ToInt32(d, p + 10) == 28)
                            foreach (var s in spots.Where(s => s.Value.Atlas == name))
                                Save(d, p + 30, BitConverter.ToInt32(d, p + 14), s.Value, Path.Combine(folder, s.Key + ".png"));
                        p += size;
                    }
                }
            }
        }

        static Dictionary<string, Spot> Find(byte[] m, Dictionary<string, string> want)
        {
            var found = new Dictionary<string, Spot>();
            int from = 0, to = 0;
            for (int p = 4; p < m.Length;)
            {
                int tag = m[p++];
                if (tag == 0xDE) { int n = Big(m, p); from = p + 4; to = p = from + n; }
                else if (tag == 0xDD)
                {
                    var atlas = Text(m, ref p);
                    // Scan the index as Latin-1 so character offsets match byte offsets.
                    var block = Latin.GetString(m, from, to - from);
                    foreach (var w in want)
                    {
                        int i = block.IndexOf((char)w.Value.Length + w.Value, StringComparison.Ordinal);
                        if (i < 0) continue;
                        int q = from + i + 1 + w.Value.Length;
                        var s = new Spot { Atlas = atlas, X = Big(m, q), Y = Big(m, q + 4), W = Big(m, q + 8), H = Big(m, q + 12) };
                        // Pick the smallest available copy that is large enough for the overlay.
                        if (!found.TryGetValue(w.Key, out var old) || (old.W < 80 ? s.W > old.W : s.W >= 80 && s.W < old.W)) found[w.Key] = s;
                    }
                }
                else if (tag == 0xAA) Text(m, ref p);
                else if (tag != 0xBE) break;
            }
            return found;
        }

        static readonly Encoding Latin = Encoding.GetEncoding(28591);
        static int Big(byte[] b, int p) => b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3];
        static string Text(byte[] b, ref int p)
        {
            int n = 0, shift = 0, c;
            do { c = b[p++]; n |= (c & 127) << shift; shift += 7; } while (c > 127);
            p += n; return Latin.GetString(b, p - n, n);
        }

        static void Save(byte[] d, int at, int width, Spot s, string file)
        {
            var px = new byte[s.W * s.H * 4]; var block = new byte[64];
            for (int by = s.Y / 4; by <= (s.Y + s.H - 1) / 4; by++)
                for (int bx = s.X / 4; bx <= (s.X + s.W - 1) / 4; bx++)
                {
                    Bc7.Decode(d, at + (by * ((width + 3) / 4) + bx) * 16, block);
                    for (int i = 0; i < 16; i++)
                    {
                        int x = bx * 4 + i % 4 - s.X, y = by * 4 + i / 4 - s.Y;
                        if (x < 0 || y < 0 || x >= s.W || y >= s.H) continue;
                        int o = (y * s.W + x) * 4;
                        px[o] = block[i * 4 + 2]; px[o + 1] = block[i * 4 + 1]; px[o + 2] = block[i * 4]; px[o + 3] = block[i * 4 + 3];
                    }
                }
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(s.W, s.H, 96, 96, PixelFormats.Bgra32, null, px, s.W * 4)));
            // Rename only after writing the entire image so an interruption cannot leave a partial cache entry.
            using (var o = File.Create(file + ".tmp")) png.Save(o);
            File.Delete(file); File.Move(file + ".tmp", file);
        }
    }

    /// <summary>BC7 decoder ported from iOrange's bcdec (MIT or public domain, https://github.com/iOrange/bcdec).</summary>
    static class Bc7
    {
        static readonly int[] Color = { 4, 6, 5, 7, 5, 7, 7, 5 }, Alpha = { 0, 0, 0, 0, 6, 8, 7, 5 };
        static readonly int[][] Weights = { null, null, new[] { 0, 21, 43, 64 }, new[] { 0, 9, 18, 27, 37, 46, 55, 64 },
            new[] { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 } };

        public static void Decode(byte[] src, int at, byte[] dst)
        {
            ulong low = BitConverter.ToUInt64(src, at), high = BitConverter.ToUInt64(src, at + 8);
            int Bits(int n)
            {
                if (n == 0) return 0;
                int v = (int)(low & ((1UL << n) - 1));
                low = low >> n | high << (64 - n); high >>= n;
                return v;
            }
            int mode = 0;
            while (mode < 8 && Bits(1) == 0) mode++;
            if (mode == 8) { Array.Clear(dst, 0, 64); return; }
            int parts = mode == 0 || mode == 2 ? 3 : mode == 1 || mode == 3 || mode == 7 ? 2 : 1;
            int partition = parts == 1 ? 0 : Bits(mode == 0 ? 4 : 6);
            int rotation = mode == 4 || mode == 5 ? Bits(2) : 0, select = mode == 4 ? Bits(1) : 0, ends = parts * 2;
            var e = new int[6, 4];
            for (int c = 0; c < 3; c++) for (int i = 0; i < ends; i++) e[i, c] = Bits(Color[mode]);
            if (Alpha[mode] > 0) for (int i = 0; i < ends; i++) e[i, 3] = Bits(Alpha[mode]);
            int extra = mode == 0 || mode == 1 || mode == 3 || mode == 6 || mode == 7 ? 1 : 0;
            if (extra == 1)
            {
                var p = new int[6];
                if (mode == 1) { p[0] = p[1] = Bits(1); p[2] = p[3] = Bits(1); }
                else for (int i = 0; i < ends; i++) p[i] = Bits(1);
                for (int i = 0; i < ends; i++) for (int c = 0; c < 4; c++) e[i, c] = e[i, c] << 1 | p[i];
            }
            for (int i = 0; i < ends; i++)
                for (int c = 0; c < 4; c++)
                {
                    int n = (c < 3 ? Color[mode] : Alpha[mode]) + extra;
                    if (c == 3 && Alpha[mode] == 0) { e[i, 3] = 255; continue; }
                    e[i, c] <<= 8 - n; e[i, c] |= e[i, c] >> n;
                }
            int b1 = mode == 0 || mode == 1 ? 3 : mode == 6 ? 4 : 2, b2 = mode == 4 ? 3 : mode == 5 ? 2 : 0;
            var first = new int[16];
            int Set(int i) => parts == 1 ? (i == 0 ? 128 : 0) : Sets[(parts - 2) * 1024 + partition * 16 + i];
            for (int i = 0; i < 16; i++) first[i] = Bits(b1 - (Set(i) >> 7));
            for (int i = 0; i < 16; i++)
            {
                int s = (Set(i) & 3) * 2;
                int color = Weights[b1][first[i]], alpha = color;
                if (b2 > 0)
                {
                    int second = Weights[b2][Bits(i == 0 ? b2 - 1 : b2)];
                    if (select == 0) alpha = second; else color = second;
                }
                for (int c = 0; c < 4; c++)
                {
                    int w = c < 3 ? color : alpha;
                    dst[i * 4 + c] = (byte)((e[s, c] * (64 - w) + e[s + 1, c] * w + 32) >> 6);
                }
                if (rotation > 0) { byte t = dst[i * 4 + 3]; dst[i * 4 + 3] = dst[i * 4 + rotation - 1]; dst[i * 4 + rotation - 1] = t; }
            }
        }

        // The low bits identify the subset. A value with bit 7 set uses one fewer index bit.
        static readonly byte[] Sets = {
            128,0,1,1,0,0,1,1,0,0,1,1,0,0,1,129,128,0,0,1,0,0,0,1,0,0,0,1,0,0,0,129,128,1,1,1,0,1,1,1,0,1,1,1,0,1,1,129,128,0,0,1,0,0,1,1,0,0,1,1,0,1,1,129,
            128,0,0,0,0,0,0,1,0,0,0,1,0,0,1,129,128,0,1,1,0,1,1,1,0,1,1,1,1,1,1,129,128,0,0,1,0,0,1,1,0,1,1,1,1,1,1,129,128,0,0,0,0,0,0,1,0,0,1,1,0,1,1,129,
            128,0,0,0,0,0,0,0,0,0,0,1,0,0,1,129,128,0,1,1,0,1,1,1,1,1,1,1,1,1,1,129,128,0,0,0,0,0,0,1,0,1,1,1,1,1,1,129,128,0,0,0,0,0,0,0,0,0,0,1,0,1,1,129,
            128,0,0,1,0,1,1,1,1,1,1,1,1,1,1,129,128,0,0,0,0,0,0,0,1,1,1,1,1,1,1,129,128,0,0,0,1,1,1,1,1,1,1,1,1,1,1,129,128,0,0,0,0,0,0,0,0,0,0,0,1,1,1,129,
            128,0,0,0,1,0,0,0,1,1,1,0,1,1,1,129,128,1,129,1,0,0,0,1,0,0,0,0,0,0,0,0,128,0,0,0,0,0,0,0,129,0,0,0,1,1,1,0,128,1,129,1,0,0,1,1,0,0,0,1,0,0,0,0,
            128,0,129,1,0,0,0,1,0,0,0,0,0,0,0,0,128,0,0,0,1,0,0,0,129,1,0,0,1,1,1,0,128,0,0,0,0,0,0,0,129,0,0,0,1,1,0,0,128,1,1,1,0,0,1,1,0,0,1,1,0,0,0,129,
            128,0,129,1,0,0,0,1,0,0,0,1,0,0,0,0,128,0,0,0,1,0,0,0,129,0,0,0,1,1,0,0,128,1,129,0,0,1,1,0,0,1,1,0,0,1,1,0,128,0,129,1,0,1,1,0,0,1,1,0,1,1,0,0,
            128,0,0,1,0,1,1,1,129,1,1,0,1,0,0,0,128,0,0,0,1,1,1,1,129,1,1,1,0,0,0,0,128,1,129,1,0,0,0,1,1,0,0,0,1,1,1,0,128,0,129,1,1,0,0,1,1,0,0,1,1,1,0,0,
            128,1,0,1,0,1,0,1,0,1,0,1,0,1,0,129,128,0,0,0,1,1,1,1,0,0,0,0,1,1,1,129,128,1,0,1,1,0,129,0,0,1,0,1,1,0,1,0,128,0,1,1,0,0,1,1,129,1,0,0,1,1,0,0,
            128,0,129,1,1,1,0,0,0,0,1,1,1,1,0,0,128,1,0,1,0,1,0,1,129,0,1,0,1,0,1,0,128,1,1,0,1,0,0,1,0,1,1,0,1,0,0,129,128,1,0,1,1,0,1,0,1,0,1,0,0,1,0,129,
            128,1,129,1,0,0,1,1,1,1,0,0,1,1,1,0,128,0,0,1,0,0,1,1,129,1,0,0,1,0,0,0,128,0,129,1,0,0,1,0,0,1,0,0,1,1,0,0,128,0,129,1,1,0,1,1,1,1,0,1,1,1,0,0,
            128,1,129,0,1,0,0,1,1,0,0,1,0,1,1,0,128,0,1,1,1,1,0,0,1,1,0,0,0,0,1,129,128,1,1,0,0,1,1,0,1,0,0,1,1,0,0,129,128,0,0,0,0,1,129,0,0,1,1,0,0,0,0,0,
            128,1,0,0,1,1,129,0,0,1,0,0,0,0,0,0,128,0,129,0,0,1,1,1,0,0,1,0,0,0,0,0,128,0,0,0,0,0,129,0,0,1,1,1,0,0,1,0,128,0,0,0,0,1,0,0,129,1,1,0,0,1,0,0,
            128,1,1,0,1,1,0,0,1,0,0,1,0,0,1,129,128,0,1,1,0,1,1,0,1,1,0,0,1,0,0,129,128,1,129,0,0,0,1,1,1,0,0,1,1,1,0,0,128,0,129,1,1,0,0,1,1,1,0,0,0,1,1,0,
            128,1,1,0,1,1,0,0,1,1,0,0,1,0,0,129,128,1,1,0,0,0,1,1,0,0,1,1,1,0,0,129,128,1,1,1,1,1,1,0,1,0,0,0,0,0,0,129,128,0,0,1,1,0,0,0,1,1,1,0,0,1,1,129,
            128,0,0,0,1,1,1,1,0,0,1,1,0,0,1,129,128,0,129,1,0,0,1,1,1,1,1,1,0,0,0,0,128,0,129,0,0,0,1,0,1,1,1,0,1,1,1,0,128,1,0,0,0,1,0,0,0,1,1,1,0,1,1,129,
            128,0,1,129,0,0,1,1,0,2,2,1,2,2,2,130,128,0,0,129,0,0,1,1,130,2,1,1,2,2,2,1,128,0,0,0,2,0,0,1,130,2,1,1,2,2,1,129,128,2,2,130,0,0,2,2,0,0,1,1,0,1,1,129,
            128,0,0,0,0,0,0,0,129,1,2,2,1,1,2,130,128,0,1,129,0,0,1,1,0,0,2,2,0,0,2,130,128,0,2,130,0,0,2,2,1,1,1,1,1,1,1,129,128,0,1,1,0,0,1,1,130,2,1,1,2,2,1,129,
            128,0,0,0,0,0,0,0,129,1,1,1,2,2,2,130,128,0,0,0,1,1,1,1,129,1,1,1,2,2,2,130,128,0,0,0,1,1,129,1,2,2,2,2,2,2,2,130,128,0,1,2,0,0,129,2,0,0,1,2,0,0,1,130,
            128,1,1,2,0,1,129,2,0,1,1,2,0,1,1,130,128,1,2,2,0,129,2,2,0,1,2,2,0,1,2,130,128,0,1,129,0,1,1,2,1,1,2,2,1,2,2,130,128,0,1,129,2,0,0,1,130,2,0,0,2,2,2,0,
            128,0,0,129,0,0,1,1,0,1,1,2,1,1,2,130,128,1,1,129,0,0,1,1,130,0,0,1,2,2,0,0,128,0,0,0,1,1,2,2,129,1,2,2,1,1,2,130,128,0,2,130,0,0,2,2,0,0,2,2,1,1,1,129,
            128,1,1,129,0,1,1,1,0,2,2,2,0,2,2,130,128,0,0,129,0,0,0,1,130,2,2,1,2,2,2,1,128,0,0,0,0,0,129,1,0,1,2,2,0,1,2,130,128,0,0,0,1,1,0,0,130,2,129,0,2,2,1,0,
            128,1,2,130,0,129,2,2,0,0,1,1,0,0,0,0,128,0,1,2,0,0,1,2,129,1,2,2,2,2,2,130,128,1,1,0,1,2,130,1,129,2,2,1,0,1,1,0,128,0,0,0,0,1,129,0,1,2,130,1,1,2,2,1,
            128,0,2,2,1,1,0,2,129,1,0,2,0,0,2,130,128,1,1,0,0,129,1,0,2,0,0,2,2,2,2,130,128,0,1,1,0,1,2,2,0,1,130,2,0,0,1,129,128,0,0,0,2,0,0,0,130,2,1,1,2,2,2,129,
            128,0,0,0,0,0,0,2,129,1,2,2,1,2,2,130,128,2,2,130,0,0,2,2,0,0,1,2,0,0,1,129,128,0,1,129,0,0,1,2,0,0,2,2,0,2,2,130,128,1,2,0,0,129,2,0,0,1,130,0,0,1,2,0,
            128,0,0,0,1,1,129,1,2,2,130,2,0,0,0,0,128,1,2,0,1,2,0,1,130,0,129,2,0,1,2,0,128,1,2,0,2,0,1,2,129,130,0,1,0,1,2,0,128,0,1,1,2,2,0,0,1,1,130,2,0,0,1,129,
            128,0,1,1,1,1,130,2,2,2,0,0,0,0,1,129,128,1,0,129,0,1,0,1,2,2,2,2,2,2,2,130,128,0,0,0,0,0,0,0,130,1,2,1,2,1,2,129,128,0,2,2,1,129,2,2,0,0,2,2,1,1,2,130,
            128,0,2,130,0,0,1,1,0,0,2,2,0,0,1,129,128,2,2,0,1,2,130,1,0,2,2,0,1,2,2,129,128,1,0,1,2,2,130,2,2,2,2,2,0,1,0,129,128,0,0,0,2,1,2,1,130,1,2,1,2,1,2,129,
            128,1,0,129,0,1,0,1,0,1,0,1,2,2,2,130,128,2,2,130,0,1,1,1,0,2,2,2,0,1,1,129,128,0,0,2,1,129,1,2,0,0,0,2,1,1,1,130,128,0,0,0,2,129,1,2,2,1,1,2,2,1,1,130,
            128,2,2,2,0,129,1,1,0,1,1,1,0,2,2,130,128,0,0,2,1,1,1,2,129,1,1,2,0,0,0,130,128,1,1,0,0,129,1,0,0,1,1,0,2,2,2,130,128,0,0,0,0,0,0,0,2,1,129,2,2,1,1,130,
            128,1,1,0,0,129,1,0,2,2,2,2,2,2,2,130,128,0,2,2,0,0,1,1,0,0,129,1,0,0,2,130,128,0,2,2,1,1,2,2,129,1,2,2,0,0,2,130,128,0,0,0,0,0,0,0,0,0,0,0,2,129,1,130,
            128,0,0,130,0,0,0,1,0,0,0,2,0,0,0,129,128,2,2,2,1,2,2,2,0,2,2,2,129,2,2,130,128,1,0,129,2,2,2,2,2,2,2,2,2,2,2,130,128,1,1,129,2,0,1,1,130,2,0,1,2,2,2,0,
        };
    }
}
