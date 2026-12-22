using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SmartClipboard
{
    /// <summary>Ikoner, farver og syntaksfarvning.</summary>
    public static class Look
    {
        // Tegnet i 24x24 med streg, så de er skarpe ved alle skaleringer.
        static readonly Dictionary<Kind, Geometry> Icons = new Dictionary<Kind, Geometry> {
            { Kind.Text, G("M4,6 H20 M4,12 H20 M4,18 H13") },
            { Kind.Ip, G("M9,3 H15 V8 H9 Z M3,16 H9 V21 H3 Z M15,16 H21 V21 H15 Z M12,8 V12 M6,16 V12 H18 V16") },
            { Kind.Mac, G("M7,7 H17 V17 H7 Z M10,3 V7 M14,3 V7 M10,17 V21 M14,17 V21 M3,10 H7 M3,14 H7 M17,10 H21 M17,14 H21") },
            { Kind.Url, G("M9.5,14.5 L14.5,9.5 M11,7 L13,5 A4.2,4.2 0 0 1 19,11 L17,13 M13,17 L11,19 A4.2,4.2 0 0 1 5,13 L7,11") },
            { Kind.Email, G("M3,6 H21 V18 H3 Z M3,7 L12,13.5 L21,7") },
            { Kind.Domain, G("M12,3 A9,9 0 1 1 11.99,3 Z M3,12 H21 M12,3 C6.5,8 6.5,16 12,21 M12,3 C17.5,8 17.5,16 12,21") },
            { Kind.Host, G("M3,4 H21 V16 H3 Z M8,20 H16 M12,16 V20") },
            { Kind.Path, G("M3,6 H9 L11,8.5 H21 V19 H3 Z") },
            { Kind.Guid, G("M9.5,4 L7.5,20 M16.5,4 L14.5,20 M4,9 H20 M3.5,15 H19.5") },
            { Kind.Secret, G("M5,11 H19 V20 H5 Z M8,11 V8 A4,4 0 0 1 16,8 V11") },
            { Kind.Command, G("M4,6 L10,12 L4,18 M12,18 H20") },
        };
        public static readonly Geometry Picture = G("M3,5 H21 V19 H3 Z M3,16 L8.5,11 L13,15 L16,12.5 L21,16.5 M15,9 H15.1"), Plus = G("M12,5 V19 M5,12 H19");
        public static readonly Geometry Note = G("M5,3 H15 L20,8 V21 H5 Z M15,3 V8 H20 M9,12.5 H16 M9,16.5 H14");
        static Geometry G(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
        public static Geometry Icon(Kind k) { return Icons[k]; }
        // CMD er C:\ og Linux er $, så de kan kendes fra PowerShells >_ på et øjeblik.
        static readonly Geometry CmdIcon = G("M9,8.6 A4,4.4 0 1 0 9,15.4 M12.6,9.6 V9.7 M12.6,14.6 V14.7 M16,6.5 L20.5,17.5"), ShellIcon = G("M16,8 C15.6,5.4 8.2,5.2 8.2,8.8 C8.2,12.4 16,11.4 16,15.2 C16,18.8 8.4,18.6 8,16 M12,3.4 V20.6");
        public static Geometry Icon(Kind k, string shell) { return k != Kind.Command || shell == CmdRef.Ps ? Icons[k] : shell == CmdRef.Cmd ? CmdIcon : ShellIcon; }
        public static Brush Ink(Kind k, string shell) { return k == Kind.Command && shell == CmdRef.Cmd ? Coral : Ink(k); }
        public static Brush Tint(Kind k, string shell) { return k == Kind.Command && shell == CmdRef.Cmd ? CoralT : Tint(k); }

        // Fire farver med betydning: blå netværk, grøn kommando, gul følsomt og stier, grå tekst.
        static readonly Brush Blue = B("#62B3FF"), Green = B("#6FDDB0"), Gold = B("#F4C56A"), Violet = B("#C3AEFF"), Grey = B("#A9BBD1"), Coral = B("#FF9F7F"),
            Dim = B("#7F95B0"), Fg = B("#EAF1FA"), FieldBg = B("#2E5C8F"), White = B("#FFFFFF");
        static readonly Brush BlueT = B("#2462B3FF"), GreenT = B("#226FDDB0"), GoldT = B("#24F4C56A"), VioletT = B("#26C3AEFF"), GreyT = B("#1FA9BBD1"), CoralT = B("#24FF9F7F");
        static Brush B(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

        public static Brush Ink(Kind k)
        {
            switch (k)
            {
                case Kind.Command: return Green; case Kind.Secret: case Kind.Path: return Gold;
                case Kind.Url: case Kind.Email: return Violet; case Kind.Text: case Kind.Guid: return Grey; default: return Blue;
            }
        }
        public static Brush Tint(Kind k)
        {
            var i = Ink(k);
            return i == Green ? GreenT : i == Gold ? GoldT : i == Violet ? VioletT : i == Grey ? GreyT : BlueT;
        }

        // ---------- Syntaksfarvning ----------

        enum T : byte { Plain, Dim, Command, Param, String, Variable, Field }
        const RegexOptions M = RegexOptions.Multiline;
        static readonly Regex
            CmdName = new Regex(@"(?:^|[|;&(={]|\b(?:sudo|then|do)\b)[ \t]*(?!\$)([A-Za-z][\w.\-]*)", M),
            Cmdlet = new Regex(@"(?<![\w\-.])[A-Za-z]+-[A-Z][A-Za-z0-9]+\b"),
            Param = new Regex(@"(?<=\s)--?[A-Za-z?][\w\-]*:?"),
            Slash = new Regex(@"(?<=\s)/[A-Za-z?][\w\-]*(?::[^\s]*)?(?=\s|$)", M),
            Var = new Regex(@"\$(?:\{[^}\r\n]+\}|[\w:]+)|%\w+%"),
            Op = new Regex(@"[|;&<>]+"),
            Str = new Regex("\"(?:[^\"`\\\\\r\n]|[`\\\\].)*\"|'[^'\r\n]*'"),
            Comment = new Regex(@"(?:^|(?<=\s))#.*$", M), CmdComment = new Regex(@"^\s*(?:rem\s|::).*$", M | RegexOptions.IgnoreCase);

        /// <summary>Viser teksten i feltet. Kommandoer farves, og felter som {bruger} fremhæves.</summary>
        public static void Paint(TextBlock box, string text, string shell, bool markFields)
        {
            var p = box.Inlines;
            p.Clear();
            bool cmd = !string.IsNullOrEmpty(shell) && shell != CmdRef.PlainText;
            if (text.Length > 8000 || !cmd && !markFields) Lines(p, text, null, null, false);
            else
            {
                var s = new T[text.Length];
                if (cmd)
                {
                    foreach (Match m in CmdName.Matches(text)) Set(s, m.Groups[1], T.Command);
                    if (shell == CmdRef.Ps) All(s, Cmdlet, text, T.Command);
                    All(s, Param, text, T.Param);
                    if (shell == CmdRef.Cmd) All(s, Slash, text, T.Param);
                    All(s, Op, text, T.Dim);
                    All(s, Var, text, T.Variable);
                    All(s, Str, text, T.String);
                    // En # inde i en streng er ikke en kommentar.
                    foreach (Match m in (shell == CmdRef.Cmd ? CmdComment : Comment).Matches(text)) if (s[m.Index] != T.String) Set(s, m, T.Dim);
                }
                if (markFields) foreach (var m in Fields.Hits(text)) Set(s, m, T.Field);
                for (int i = 0, j; i < text.Length; i = j)
                {
                    for (j = i + 1; j < text.Length && s[j] == s[i]; j++) { }
                    var t = s[i];
                    Lines(p, text.Substring(i, j - i), t == T.Command ? Green : t == T.Param ? Blue : t == T.String ? Gold : t == T.Variable ? Violet : t == T.Dim ? Dim : t == T.Field ? White : Fg,
                        t == T.Field ? FieldBg : null, t == T.Command);
                }
            }
        }
        static void All(T[] s, Regex r, string text, T t) { foreach (Match m in r.Matches(text)) Set(s, m, t); }
        static void Set(T[] s, Capture c, T t) { for (int i = c.Index; i < c.Index + c.Length; i++) s[i] = t; }

        static void Lines(InlineCollection p, string text, Brush ink, Brush back, bool bold)
        {
            var parts = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) p.Add(new LineBreak());
                if (parts[i].Length == 0) continue;
                var r = new Run(parts[i]);
                if (ink != null) r.Foreground = ink;
                if (back != null) r.Background = back;
                if (bold) r.FontWeight = FontWeights.SemiBold;
                p.Add(r);
            }
        }

        // ---------- Små byggeklodser ----------

        public static Border Key(string s)
        {
            return new Border
            {
                Style = (Style)Application.Current.Resources["KeyCap"],
                Child = new TextBlock { Text = s, FontSize = 11, Foreground = Grey }
            };
        }

        /// <summary>Skiftevis tast og forklaring.</summary>
        public static void KeyHints(Panel panel, params string[] pairs)
        {
            panel.Children.Clear();
            for (int i = 0; i < pairs.Length; i += 2)
            {
                panel.Children.Add(Key(pairs[i]));
                panel.Children.Add(new TextBlock { Text = pairs[i + 1], FontSize = 12, Foreground = Grey, Margin = new Thickness(6, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center });
            }
        }

        /// <summary>Kort åbning, som svar på genvejstasten. Følger Windows' indstilling for animationer.</summary>
        public static void Open(FrameworkElement e)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var move = new TranslateTransform();
            e.RenderTransform = move;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
        }
    }
}
