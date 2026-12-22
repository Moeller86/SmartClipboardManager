using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace SmartClipboard
{
    /// <summary>Udfyldningsfelter i gemte tekster: {bruger} eller med standardværdi {server=srv01}.</summary>
    public static class Fields
    {
        // Ikke ${x}, @{x} og %{x}, som er almindelig PowerShell- og shell-syntaks.
        static readonly Regex Rx = new Regex(@"(?<![$@%{])\{(?!(?:return|exit|break|continue|throw|pause)\})(\p{L}[\p{L}0-9 _\-]{0,30})(?:=([^{}\r\n]{0,200}))?\}(?!\})");
        static readonly Regex Cmdlet = new Regex(@"^[A-Za-z]+-[A-Z][A-Za-z0-9]+\z"); // {Get-Date} er en scriptblok
        static readonly Regex Sensitive = new Regex("kode|password|passwd|pwd|secret|hemmelig|token|pinkode", RegexOptions.IgnoreCase);

        // Sidst brugte værdier, så samme bruger ikke skal skrives igen. Kun i hukommelsen.
        static readonly Dictionary<string, string> Last = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);

        public sealed class Field { public string Name, Default; }

        public static IEnumerable<Match> Hits(string text) { return Rx.Matches(text).Cast<Match>().Where(m => !Cmdlet.IsMatch(m.Groups[1].Value)); }

        public static List<Field> In(string text)
        {
            return Hits(text).GroupBy(m => m.Groups[1].Value.Trim(), StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new Field { Name = g.Key, Default = g.Select(m => m.Groups[2].Value).FirstOrDefault(v => v != "") ?? "" }).ToList();
        }
        public static bool IsSensitive(string name) { return Sensitive.IsMatch(name); }

        /// <summary>Indsætter værdierne og sætter anførselstegn efter reglerne i den pågældende kommandolinje.</summary>
        public static string Fill(string text, string shell, IDictionary<string, string> values)
        {
            var sb = new StringBuilder();
            char quote = '\0';
            int pos = 0;
            foreach (var m in Hits(text))
            {
                quote = QuoteAfter(text, pos, m.Index, quote, shell);
                sb.Append(text, pos, m.Index - pos);
                int end = m.Index + m.Length;
                bool alone = (m.Index == 0 || " \t\r\n=(,:".IndexOf(text[m.Index - 1]) >= 0) && (end == text.Length || " \t\r\n),;|".IndexOf(text[end]) >= 0);
                string v;
                sb.Append(values.TryGetValue(m.Groups[1].Value.Trim(), out v) ? Escape(v, shell, quote, alone) : m.Value);
                pos = end;
            }
            return sb.Append(text, pos, text.Length - pos).ToString();
        }

        static char QuoteAfter(string s, int from, int to, char q, string shell)
        {
            if (shell != CmdRef.Ps && shell != CmdRef.Cmd && shell != CmdRef.Other) return '\0';
            char esc = shell == CmdRef.Ps ? '`' : shell == CmdRef.Other ? '\\' : '\0';
            for (int i = from; i < to; i++)
            {
                char c = s[i];
                if (c == esc && q != '\'') { i++; continue; }
                if (q != '\0') { if (c == q) q = '\0'; }
                else if (c == '"' || c == '\'' && shell != CmdRef.Cmd) q = c;
            }
            return q;
        }

        static string Escape(string v, string shell, char quote, bool alone)
        {
            bool ready = v.Length > 1 && (v[0] == '"' || v[0] == '\'') && v[v.Length - 1] == v[0]; // brugeren har selv sat dem
            if (shell == CmdRef.Ps)
            {
                if (quote == '\'') return v.Replace("'", "''");
                if (quote == '"') return Regex.Replace(v, "[`\"$]", "`$0");
                return alone && !ready && Regex.IsMatch(v, @"[\s;|&<>(){}""'`#]") ? "'" + v.Replace("'", "''") + "'" : v;
            }
            if (shell == CmdRef.Cmd)
                return quote == '\0' && alone && !ready && Regex.IsMatch(v, @"[\s&|<>^(),;=]") ? "\"" + v + "\"" : v;
            if (shell == CmdRef.Other)
            {
                if (quote == '\'') return v.Replace("'", "'\\''");
                if (quote == '"') return Regex.Replace(v, "[\\\\\"$`]", "\\$0");
                return alone && !ready && Regex.IsMatch(v, @"[\s;|&<>(){}""'`#\\!*?$]") ? "'" + v.Replace("'", "'\\''") + "'" : v;
            }
            return v;
        }

        /// <summary>Spørger efter værdierne. Returnerer null hvis brugeren fortryder.</summary>
        public static string Ask(ClipItem it, Window owner, bool insert, out bool secret, string verb = null)
        {
            secret = false;
            string text = it.Insert, shell = it.Kind == Kind.Command ? it.Shell : "";
            var fields = In(text);
            var w = Ui.Load<Window>("Fields.xaml");
            Native.DarkFrame(w, false);
            w.Title = string.IsNullOrEmpty(it.Title) ? "Udfyld" : it.Title;
            w.Height = Math.Min(660, 236 + 66 * fields.Count);
            var list = w.Get<StackPanel>("List"); var preview = w.Get<TextBlock>("Preview"); var ok = w.Get<Button>("Ok");
            ok.Content = insert ? "Indsæt" : "Kopiér";
            if (verb != null) ok.Content = verb;
            w.Get<Button>("Raw").Content = verb != null ? "Brug uændret" : insert ? "Indsæt uændret" : "Kopiér uændret";

            var boxes = new Dictionary<string, TextBox>(StringComparer.CurrentCultureIgnoreCase);
            Func<Dictionary<string, string>> values = () => boxes.ToDictionary(b => b.Key, b => b.Value.Text.Trim(), StringComparer.CurrentCultureIgnoreCase);
            Action update = () =>
            {
                var v = values();
                Look.Paint(preview, Fill(text, shell, v.Where(x => x.Value != "").ToDictionary(x => x.Key, x => x.Value, StringComparer.CurrentCultureIgnoreCase)), shell, true);
                ok.IsEnabled = v.Values.All(x => x != ""); // et tomt felt kan gøre fx en sletning langt bredere end tænkt
            };
            foreach (var f in fields)
            {
                string start;
                if (!Last.TryGetValue(f.Name, out start)) start = f.Default;
                var box = new TextBox { Text = start, Margin = new Thickness(0, 5, 0, 12) };
                System.Windows.Automation.AutomationProperties.SetName(box, f.Name);
                box.GotKeyboardFocus += delegate { box.SelectAll(); };
                list.Children.Add(new TextBlock { Text = char.ToUpper(f.Name[0]) + f.Name.Substring(1), FontSize = 13 });
                list.Children.Add(box);
                boxes[f.Name] = box;
                box.TextChanged += delegate { update(); };
            }
            update();

            string result = null;
            bool hide = false;
            ok.Click += delegate
            {
                var v = values();
                foreach (var x in v) if (IsSensitive(x.Key)) hide = true; else Last[x.Key] = x.Value;
                result = Fill(text, shell, v);
                w.DialogResult = true;
            };
            w.Get<Button>("Raw").Click += delegate { result = text; w.DialogResult = true; };
            w.Loaded += delegate
            {
                w.Activate();
                (boxes.Values.FirstOrDefault(b => b.Text == "") ?? boxes.Values.First()).Focus();
            };
            if (owner != null) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else { w.Topmost = true; Native.PlaceAtCursor(w); }
            w.ShowDialog();
            secret = hide;
            return result;
        }
    }
}
