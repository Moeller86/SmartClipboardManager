using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SmartClipboard
{
    /// <summary>QR-kode efter ISO 18004, version 1 til 40, tekst som UTF-8. Laves på pc'en uden net.</summary>
    public sealed class Qr
    {
        // Rækker: fejlretning L og M. Pladser: version 1 til 40.
        static readonly int[][] EccPer = {
            new[] { 7,10,15,20,26,18,20,24,30,18,20,24,26,30,22,24,28,30,28,28,28,28,30,30,26,28,30,30,30,30,30,30,30,30,30,30,30,30,30,30 },
            new[] { 10,16,26,18,24,16,18,22,22,26,30,22,22,24,24,28,28,26,26,26,26,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28 } };
        static readonly int[][] BlockCount = {
            new[] { 1,1,1,1,1,2,2,2,2,4,4,4,4,4,6,6,6,6,7,8,8,9,9,10,12,12,12,13,14,15,16,17,18,19,19,20,21,22,24,25 },
            new[] { 1,1,1,2,2,4,4,4,5,5,5,8,9,9,10,10,11,13,14,16,17,17,18,20,21,23,25,26,28,29,31,33,35,37,38,40,43,45,47,49 } };

        public readonly int Size, Version;
        readonly bool[,] dark, fixedCell; // [y, x]
        readonly int level;

        /// <summary>Den mindst mulige kode, eller null hvis teksten er for lang.</summary>
        public static Qr Of(string text, int maxVersion = 40)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            foreach (int level in new[] { 1, 0 }) // helst M; L kun når teksten ellers ikke kan være der
                for (int v = 1; v <= maxVersion; v++)
                    if (4 + (v < 10 ? 8 : 16) + data.Length * 8 <= DataBytes(v, level) * 8) return new Qr(data, v, level);
            return null;
        }

        static int RawBits(int v)
        {
            int r = (16 * v + 128) * v + 64;
            if (v >= 2) { int n = v / 7 + 2; r -= (25 * n - 10) * n - 55; if (v >= 7) r -= 36; }
            return r;
        }
        static int DataBytes(int v, int level) { return RawBits(v) / 8 - EccPer[level][v - 1] * BlockCount[level][v - 1]; }

        Qr(byte[] text, int v, int level)
        {
            Version = v; this.level = level; Size = v * 4 + 17;
            dark = new bool[Size, Size]; fixedCell = new bool[Size, Size];

            var bits = new List<bool>();
            Action<int, int> put = (value, count) => { for (int i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) != 0); };
            put(4, 4); put(text.Length, v < 10 ? 8 : 16);
            foreach (byte b in text) put(b, 8);
            int room = DataBytes(v, level) * 8;
            put(0, Math.Min(4, room - bits.Count)); put(0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < room; pad ^= 0xEC ^ 0x11) put(pad, 8);
            var data = new byte[room / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i >> 3] |= (byte)(0x80 >> (i & 7));

            Patterns();
            Place(Interleave(data));
            int best = 0; long low = long.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                Mask(m); Format(m);
                long p = Penalty();
                if (p < low) { low = p; best = m; }
                Mask(m); // samme maske igen fjerner den
            }
            Mask(best); Format(best);
        }

        public bool Dark(int x, int y) { return x >= 0 && y >= 0 && x < Size && y < Size && dark[y, x]; }

        void Set(int x, int y, bool on) { dark[y, x] = on; fixedCell[y, x] = true; }

        void Patterns()
        {
            for (int i = 0; i < Size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            foreach (var c in new[] { new[] { 3, 3 }, new[] { Size - 4, 3 }, new[] { 3, Size - 4 } })
                for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++)
                {
                    int x = c[0] + dx, y = c[1] + dy, d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (x >= 0 && y >= 0 && x < Size && y < Size) Set(x, y, d != 2 && d != 4);
                }
            int[] at = Alignment();
            for (int i = 0; i < at.Length; i++) for (int j = 0; j < at.Length; j++)
            {
                if (i == 0 && j == 0 || i == 0 && j == at.Length - 1 || i == at.Length - 1 && j == 0) continue;
                for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) Set(at[i] + dx, at[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
            Format(0); // reserverer pladsen
            if (Version < 7) return;
            int rem = Version;
            for (int i = 0; i < 12; i++) rem = rem << 1 ^ (rem >> 11) * 0x1F25;
            int info = Version << 12 | rem;
            for (int i = 0; i < 18; i++)
            {
                bool on = (info >> i & 1) != 0; int a = Size - 11 + i % 3, b = i / 3;
                Set(a, b, on); Set(b, a, on);
            }
        }
        int[] Alignment()
        {
            if (Version == 1) return new int[0];
            int n = Version / 7 + 2, step = Version == 32 ? 26 : (Version * 4 + n * 2 + 1) / (n * 2 - 2) * 2;
            var r = new int[n];
            r[0] = 6;
            for (int i = n - 1, p = Size - 7; i > 0; i--, p -= step) r[i] = p;
            return r;
        }

        void Format(int mask)
        {
            int data = (level == 0 ? 1 : 0) << 3 | mask, rem = data;
            for (int i = 0; i < 10; i++) rem = rem << 1 ^ (rem >> 9) * 0x537;
            int bits = (data << 10 | rem) ^ 0x5412;
            Func<int, bool> on = i => (bits >> i & 1) != 0;
            for (int i = 0; i <= 5; i++) Set(8, i, on(i));
            Set(8, 7, on(6)); Set(8, 8, on(7)); Set(7, 8, on(8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, on(i));
            for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, on(i));
            for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, on(i));
            Set(8, Size - 8, true);
        }

        byte[] Interleave(byte[] data)
        {
            int blocks = BlockCount[level][Version - 1], ecc = EccPer[level][Version - 1], raw = RawBits(Version) / 8, shorts = blocks - raw % blocks, shortLen = raw / blocks;
            byte[] div = Divisor(ecc);
            var all = new List<byte[]>(); var sums = new List<byte[]>();
            for (int i = 0, k = 0; i < blocks; i++)
            {
                var d = data.Skip(k).Take(shortLen - ecc + (i < shorts ? 0 : 1)).ToArray();
                k += d.Length; all.Add(d); sums.Add(Remainder(d, div));
            }
            var r = new List<byte>();
            for (int i = 0; i <= shortLen - ecc; i++) foreach (var d in all) if (i < d.Length) r.Add(d[i]);
            for (int i = 0; i < ecc; i++) foreach (var e in sums) r.Add(e[i]);
            return r.ToArray();
        }

        void Place(byte[] all)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int v = 0; v < Size; v++) for (int j = 0; j < 2; j++)
                {
                    int x = right - j; bool up = (right + 1 & 2) == 0; int y = up ? Size - 1 - v : v;
                    if (fixedCell[y, x] || i >= all.Length * 8) continue;
                    dark[y, x] = (all[i >> 3] >> (7 - (i & 7)) & 1) != 0; i++;
                }
            }
        }

        void Mask(int m)
        {
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
            {
                if (fixedCell[y, x]) continue;
                bool flip = m == 0 ? (x + y) % 2 == 0 : m == 1 ? y % 2 == 0 : m == 2 ? x % 3 == 0 : m == 3 ? (x + y) % 3 == 0 : m == 4 ? (x / 3 + y / 2) % 2 == 0
                    : m == 5 ? x * y % 2 + x * y % 3 == 0 : m == 6 ? (x * y % 2 + x * y % 3) % 2 == 0 : ((x + y) % 2 + x * y % 3) % 2 == 0;
                dark[y, x] ^= flip;
            }
        }

        long Penalty()
        {
            long p = 0; int on = 0;
            for (int dir = 0; dir < 2; dir++) for (int a = 0; a < Size; a++)
            {
                int run = 0, window = 0; bool last = false;
                for (int b = 0; b < Size; b++)
                {
                    bool c = dir == 0 ? dark[a, b] : dark[b, a];
                    if (b > 0 && c == last) { run++; if (run == 5) p += 3; else if (run > 5) p++; } else run = 1;
                    last = c;
                    window = (window << 1 | (c ? 1 : 0)) & 0x7FF;
                    if (b >= 10 && (window == 0x05D || window == 0x5D0)) p += 40; // ligner et hjørnemærke
                    if (dir == 0 && c) on++;
                }
            }
            for (int y = 0; y < Size - 1; y++) for (int x = 0; x < Size - 1; x++)
                if (dark[y, x] == dark[y, x + 1] && dark[y, x] == dark[y + 1, x] && dark[y, x] == dark[y + 1, x + 1]) p += 3;
            return p + Math.Abs(on * 20 - Size * Size * 10) / (Size * Size) * 10;
        }

        static byte Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (y >> i & 1) * x; }
            return (byte)z;
        }
        static byte[] Divisor(int degree)
        {
            var r = new byte[degree]; r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++) { r[j] = Mul(r[j], root); if (j + 1 < degree) r[j] ^= r[j + 1]; }
                root = Mul(root, 2);
            }
            return r;
        }
        static byte[] Remainder(byte[] data, byte[] div)
        {
            var r = new byte[div.Length];
            foreach (byte b in data)
            {
                int f = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1); r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= Mul(div[i], f);
            }
            return r;
        }

        /// <summary>Et billede med hvid kant på fire felter, som kameraet skal bruge for at finde koden.</summary>
        public BitmapSource Image(int target)
        {
            int n = Size + 8, k = Math.Max(2, target / n), w = n * k;
            var px = new byte[w * w];
            for (int y = 0; y < w; y++) for (int x = 0; x < w; x++) px[y * w + x] = (byte)(Dark(x / k - 4, y / k - 4) ? 0 : 255);
            var b = BitmapSource.Create(w, w, 96, 96, PixelFormats.Gray8, null, px, w);
            b.Freeze();
            return b;
        }
    }

    /// <summary>Vinduet "Vis på mobil".</summary>
    public static class PhoneDialog
    {
        /// <summary>Over cirka version 25 bliver felterne så små, at mange kameraer ikke kan læse dem på en skærm.</summary>
        const int MaxVersion = 25;

        public static void Show(App app, Window owner, string text, bool secret)
        {
            var w = Ui.Load<Window>("Phone.xaml");
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            if (owner != null) w.Owner = owner;
            else { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Topmost = true; Native.PlaceAtCursor(w); }
            text = text.Trim();
            var code = text == "" ? null : Qr.Of(text, MaxVersion);
            bool link = Detector.Detect(text) == Kind.Url;
            var help = w.Get<TextBlock>("Help"); var warn = w.Get<TextBlock>("Warn");
            if (code != null) { bool big = code.Version > 13; w.Get<Image>("Code").Source = code.Image(big ? 520 : 400); if (big) w.Width = 610; }
            w.Get<Border>("Frame").Show(code != null);
            help.Text = code != null ? "Åbn kameraet på mobilen, og peg på koden. " + (link ? "Tryk på linket, der dukker op." : "Teksten vises på mobilen, hvor du kan kopiere den.") + " Intet sendes over nettet."
                : text == "" ? "Der er ingen tekst at vise." : "Teksten er for lang til en kode, som et kamera kan læse. Der er plads til cirka 1.000 tegn.";
            warn.Text = "Det ligner en adgangskode. Alle, der kan se skærmen, kan scanne den.";
            warn.Show(secret && code != null);
            // Vinduet tilpasser sig indholdet og må først aktiveres, når det er vist.
            w.ContentRendered += delegate { w.Activate(); w.Get<Button>("Ok").Focus(); if (owner == null) Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(w).Handle); };
            w.ShowDialog();
        }
    }
}
