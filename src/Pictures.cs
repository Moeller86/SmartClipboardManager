using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SmartClipboard
{
    /// <summary>Billeder til kundemapperne: hent, formindsk, vis.</summary>
    public static class Pictures
    {
        const int MaxSide = 2560;
        public const string FileFilter = "Billeder|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.heic;*.webp|Alle filer|*.*";
        static readonly HashSet<string> Ext = new HashSet<string>(".png .jpg .jpeg .bmp .gif .tif .tiff .heic .webp".Split(' '), StringComparer.OrdinalIgnoreCase);
        public static bool IsPicture(string file) { return Ext.Contains(System.IO.Path.GetExtension(file)); }

        public static bool OnClipboard()
        {
            try { return Clipboard.ContainsImage() || Clipboard.ContainsData("PNG") || Files().Count > 0; }
            catch (System.Runtime.InteropServices.COMException) { return false; }
        }
        static List<string> Files()
        {
            return Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList().Cast<string>().Where(IsPicture).ToList() : new List<string>();
        }

        static bool Unreadable(Exception ex)
        {
            return ex is System.Runtime.InteropServices.COMException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException
                || ex is FileFormatException || ex is ArgumentException || ex is OverflowException || ex is InvalidOperationException;
        }

        /// <summary>
        /// Lille udgave til visning og en kort beskrivelse. Billedet er null, hvis det ikke kan læses.
        /// Springer den endelige komprimering over, så popuppen ikke skal vente på den.
        /// </summary>
        public static BitmapSource ClipboardThumb(int side, out string about)
        {
            about = "";
            try
            {
                BitmapSource s = null;
                int turn = 1;
                var png = Clipboard.ContainsData("PNG") ? Clipboard.GetData("PNG") as Stream : null;
                if (png != null) { var ms = new MemoryStream(); png.CopyTo(ms); s = Decode(ms.ToArray()); }
                else if (Clipboard.ContainsImage()) s = Clipboard.GetImage();
                if (s == null)
                {
                    var f = Files();
                    if (f.Count == 0) return null;
                    about = System.IO.Path.GetFileName(f[0]) + (f.Count > 1 ? " (den første af " + f.Count + ")" : "");
                    if (new FileInfo(f[0]).Length > 60 * 1024 * 1024) return null;
                    byte[] b = File.ReadAllBytes(f[0]);
                    s = Decode(b); turn = Orientation(b);
                }
                bool swap = turn == 6 || turn == 8;
                about += (about == "" ? "" : ", ") + (swap ? s.PixelHeight : s.PixelWidth) + " × " + (swap ? s.PixelWidth : s.PixelHeight);
                double k = Math.Min(1, (double)side / Math.Max(s.PixelWidth, s.PixelHeight));
                var t = new TransformGroup();
                t.Children.Add(new ScaleTransform(k, k));
                if (turn == 3 || swap) t.Children.Add(new RotateTransform(turn == 3 ? 180 : turn == 6 ? 90 : 270));
                s = new CachedBitmap(new FormatConvertedBitmap(new TransformedBitmap(s, t), PixelFormats.Bgr24, null, 0), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                s.Freeze();
                return s;
            }
            catch (Exception ex) when (Unreadable(ex)) { return null; }
        }

        /// <summary>Billedet på udklipsholderen, eller null.</summary>
        public static byte[] FromClipboard()
        {
            try
            {
                var png = Clipboard.ContainsData("PNG") ? Clipboard.GetData("PNG") as Stream : null;
                if (png != null) { var ms = new MemoryStream(); png.CopyTo(ms); return Prepare(Decode(ms.ToArray())); }
                var img = Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
                if (img != null) return Prepare(img);
                var f = Files();
                return f.Count > 0 ? FromFile(f[0]) : null;
            }
            catch (Exception ex) when (Unreadable(ex)) { return null; }
        }

        public static byte[] FromFile(string file)
        {
            if (new FileInfo(file).Length > 60 * 1024 * 1024) throw new InvalidOperationException("Billedet er for stort.");
            try { byte[] b = File.ReadAllBytes(file); return Prepare(Decode(b), Orientation(b)); }
            catch (Exception ex) when (ex is NotSupportedException || ex is FileFormatException || ex is ArgumentException || ex is OverflowException || ex is System.Runtime.InteropServices.COMException)
            { throw new InvalidOperationException("Windows kan ikke læse dette billedformat. Gem det som JPG eller PNG, og prøv igen."); }
        }

        static BitmapSource Decode(byte[] b)
        {
            return BitmapDecoder.Create(new MemoryStream(b), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        }

        /// <summary>EXIF-feltet 0x0112 i en JPEG. 1 betyder, at billedet vender rigtigt.</summary>
        static int Orientation(byte[] b)
        {
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return 1;
            for (int i = 2; i + 4 < b.Length && b[i] == 0xFF && b[i + 1] != 0xDA;)
            {
                int len = b[i + 2] << 8 | b[i + 3], t = i + 10; // t er starten på TIFF-delen
                if (b[i + 1] == 0xE1 && len > 16 && i + 2 + len <= b.Length && b[i + 4] == 'E' && b[i + 5] == 'x' && b[i + 6] == 'i' && b[i + 7] == 'f')
                {
                    bool le = b[t] == 'I';
                    Func<int, int> u16 = p => p + 1 >= b.Length || p < 0 ? 0 : le ? b[p] | b[p + 1] << 8 : b[p] << 8 | b[p + 1];
                    int ifd = t + (le ? u16(t + 4) : u16(t + 6)), n = u16(ifd);
                    for (int k = 0; k < n && k < 200; k++) if (u16(ifd + 2 + k * 12) == 0x112) return u16(ifd + 2 + k * 12 + 8);
                    return 1;
                }
                if (len < 2) return 1;
                i += 2 + len;
            }
            return 1;
        }

        /// <summary>Formindsker og gemmer på ny. Dermed forsvinder også skjulte data som GPS-position.</summary>
        static byte[] Prepare(BitmapSource s, int orientation = 1)
        {
            double k = (double)MaxSide / Math.Max(s.PixelWidth, s.PixelHeight);
            if (k < 1) s = new TransformedBitmap(s, new ScaleTransform(k, k));
            s = new FormatConvertedBitmap(s, PixelFormats.Bgr24, null, 0); // skærmklip kan have ugyldig gennemsigtighed
            int w = s.PixelWidth, h = s.PixelHeight, stride = (w * 3 + 3) & ~3;
            var px = new byte[stride * h];
            s.CopyPixels(px, stride, 0);
            // Telefoner gemmer ofte billedet på siden med besked om at vende det.
            if (orientation == 3 || orientation == 6 || orientation == 8) px = Turn(px, ref w, ref h, ref stride, orientation);
            var clean = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, px, stride);
            byte[] png = Encode(new PngBitmapEncoder(), clean);
            if (png.Length < 1500 * 1024) return png;
            byte[] jpg = Encode(new JpegBitmapEncoder { QualityLevel = 88 }, clean);
            return jpg.Length < png.Length ? jpg : png;
        }
        static byte[] Turn(byte[] px, ref int w, ref int h, ref int stride, int o)
        {
            int nw = o == 3 ? w : h, nh = o == 3 ? h : w, ns = (nw * 3 + 3) & ~3;
            var r = new byte[ns * nh];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int tx = o == 6 ? h - 1 - y : o == 8 ? y : w - 1 - x, ty = o == 6 ? x : o == 8 ? w - 1 - x : h - 1 - y;
                    int a = y * stride + x * 3, b = ty * ns + tx * 3;
                    r[b] = px[a]; r[b + 1] = px[a + 1]; r[b + 2] = px[a + 2];
                }
            w = nw; h = nh; stride = ns;
            return r;
        }
        static byte[] Encode(BitmapEncoder e, BitmapSource s)
        {
            e.Frames.Add(BitmapFrame.Create(s));
            using (var ms = new MemoryStream()) { e.Save(ms); return ms.ToArray(); }
        }

        /// <summary>Bredde og højde læst direkte i filen.</summary>
        public static bool Size(byte[] b, out int w, out int h, out bool png)
        {
            w = h = 0; png = b.Length > 24 && b[0] == 0x89 && b[1] == 0x50;
            if (png) { w = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19]; h = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]; return w > 0 && h > 0; }
            for (int i = 2; i + 9 < b.Length && b[i] == 0xFF;)
            {
                int m = b[i + 1];
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC) { h = b[i + 5] << 8 | b[i + 6]; w = b[i + 7] << 8 | b[i + 8]; return w > 0 && h > 0; }
                i += 2 + (b[i + 2] << 8 | b[i + 3]);
            }
            return false;
        }

        public static BitmapSource Thumb(byte[] b, int width)
        {
            var i = new BitmapImage();
            i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.StreamSource = new MemoryStream(b);
            if (width > 0) i.DecodePixelWidth = width;
            i.EndInit(); i.Freeze();
            return i;
        }
    }

    /// <summary>
    /// Kundemappen som RTF, Words eget format på udklipsholderen. Billederne ligger inde i teksten,
    /// så der ikke skal skrives ukrypterede filer til disken undervejs.
    /// </summary>
    public static class Rtf
    {
        const int Label = 2300, Wide = 8800; // twips; 8800 er ca. 15,5 cm

        public static byte[] Build(Customer c, Func<string, byte[]> image)
        {
            var s = new StringBuilder(@"{\rtf1\ansi\ansicpg1252\deff0\uc1{\fonttbl{\f0\fswiss Calibri;}}{\colortbl;\red191\green191\blue191;\red89\green89\blue89;}");
            s.Append(@"{\stylesheet{\s0\f0\fs22 Normal;}{\s2\sb240\sa80\keepn\outlinelevel1\b\f0\fs28 heading 2;}}\f0\fs22 ");
            foreach (var g in c.Topics)
            {
                s.Append(@"\pard\plain\s2\sb240\sa80\keepn\outlinelevel1\b\f0\fs28 "); Text(s, g.Key == "" ? "Andet" : g.Key); s.Append(@"\par").Append('\n');
                foreach (var f in g.Where(x => x.Image == null))
                {
                    s.Append(@"\trowd\trgaph100\trleft0");
                    Cell(s, Label); Cell(s, Wide);
                    s.Append(@"\pard\plain\intbl\sb40\sa40\f0\fs22\b "); Text(s, f.Label);
                    s.Append(@"\b0\cell\pard\plain\intbl\sb40\sa40\f0\fs22 "); Text(s, f.Value); s.Append(@"\cell\row").Append('\n');
                }
                foreach (var f in g.Where(x => x.Image != null))
                {
                    byte[] b = image(f.Image);
                    int w, h; bool png;
                    if (b == null || !Pictures.Size(b, out w, out h, out png)) continue;
                    double k = Math.Min(1, Math.Min((double)Wide / (w * 15), 11000.0 / (h * 15)));
                    s.Append(@"\pard\plain\sb160\sa40\keepn\f0\fs22 {\pict").Append(png ? @"\pngblip" : @"\jpegblip")
                     .Append(@"\picw").Append(w).Append(@"\pich").Append(h).Append(@"\picwgoal").Append((int)(w * 15 * k)).Append(@"\pichgoal").Append((int)(h * 15 * k)).Append('\n');
                    Hex(s, b);
                    s.Append(@"}\par\pard\plain\sa120\i\cf2\f0\fs20 "); Text(s, f.Label); s.Append(@"\par").Append('\n');
                }
            }
            if (c.NoteToWord && !string.IsNullOrWhiteSpace(c.Note))
            {
                s.Append(@"\pard\plain\s2\sb240\sa80\keepn\outlinelevel1\b\f0\fs28 Noter\par").Append('\n');
                s.Append(@"\pard\plain\sa80\f0\fs22 "); Text(s, c.Note.Trim()); s.Append(@"\par").Append('\n');
            }
            s.Append(@"\pard\plain\f0\fs22\par}");
            return Encoding.ASCII.GetBytes(s.ToString() + "\0");
        }

        static void Cell(StringBuilder s, int right)
        {
            foreach (string side in new[] { "t", "l", "b", "r" }) s.Append(@"\clbrdr").Append(side).Append(@"\brdrs\brdrw10\brdrcf1");
            s.Append(@"\cellx").Append(right);
        }
        static void Text(StringBuilder s, string t)
        {
            foreach (char ch in t.Replace("\r\n", "\n").Replace('\r', '\n'))
            {
                if (ch == '\\' || ch == '{' || ch == '}') s.Append('\\').Append(ch);
                else if (ch == '\n') s.Append(@"\line ");
                else if (ch == '\t') s.Append(@"\tab ");
                else if (ch >= ' ' && ch < 127) s.Append(ch);
                else if (ch > 127) s.Append(@"\u").Append((int)(short)ch).Append('?');
            }
        }
        static void Hex(StringBuilder s, byte[] b)
        {
            const string d = "0123456789abcdef";
            for (int i = 0; i < b.Length; i++) { s.Append(d[b[i] >> 4]).Append(d[b[i] & 15]); if (i % 64 == 63) s.Append('\n'); }
        }
    }
}
