using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace SmartClipboard
{
    /// <summary>
    /// Kører en kommando i et nyt PowerShell- eller CMD-vindue, som bliver stående. Brugeren ser altid hele kommandoen først.
    /// Den gives åbent på kommandolinjen, så antivirus og logning kan se den. Kun hele scripts lægges i en midlertidig fil.
    /// </summary>
    public static class Runner
    {
        public static bool Can(Kind kind, string shell) { return kind == Kind.Command && (shell == CmdRef.Ps || shell == CmdRef.Cmd); }

        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.Multiline;
        static readonly KeyValuePair<Regex, string>[] Risks =
        {
            R(@"\b(iex|Invoke-Expression|mshta|bitsadmin|DownloadString|DownloadFile|FromBase64String)\b|certutil\b.*-urlcache|\s-e(nc|ncodedcommand)?\s+[A-Za-z0-9+/=]{16,}", "Henter eller kører kode, du ikke kan se her. Det er en udbredt svindelmetode at få folk til at kopiere sådan en kommando."),
            R(@"\b(Format-Volume|Clear-Disk|Initialize-Disk|Remove-Partition|diskpart)\b|^\s*format\s+[a-z]:", "Kan slette en hel disk."),
            R(@"\bRemove-Item\b|(^|[|;&({]\s*)(rm|ri|del|erase|rd|rmdir)\s", "Sletter filer eller mapper."),
            R(@"\bRemove-(?!Item\b)[A-Za-z]+|\breg(\.exe)?\s+delete\b|\bnet\s+user\b.*\s/delete\b|\bvssadmin\b.*\bdelete\b", "Fjerner noget, som måske ikke kan hentes igen."),
            R(@"\b(Stop-Computer|Restart-Computer|shutdown|logoff)\b", "Slukker, genstarter eller logger af."),
            R(@"\b(Set-MpPreference|Add-MpPreference|bcdedit)\b|\bDisable-[A-Za-z]+|\badvfirewall\b.*\boff\b", "Slår noget fra eller ændrer sikkerheden i Windows."),
            R(@"[\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]|\S[ \t]{40,}\S", "Indeholder skjulte tegn eller lange mellemrum, som kan skjule en del af kommandoen."),
        };
        static KeyValuePair<Regex, string> R(string p, string why) { return new KeyValuePair<Regex, string>(new Regex(p, I), why); }
        public static List<string> Warnings(string text) { return Risks.Where(r => r.Key.IsMatch(text)).Select(r => r.Value).ToList(); }

        /// <summary>Teksten som den køres. Er asFile sand, er det et helt script, som skal ligge i en fil for at virke.</summary>
        public static string Prepare(string text, string shell, out bool asFile, out string problem)
        {
            problem = null; asFile = false;
            if (CmdRef.HasPrompt(text)) text = CmdRef.StripPrompt(text);
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (text.IndexOf('\0') >= 0) { problem = "Teksten indeholder ugyldige tegn."; return null; }
            if (shell == CmdRef.Ps) { asFile = text.Length > 15000 || Regex.IsMatch(text, @"\$PSScriptRoot|\$MyInvocation|^\s*#Requires\s", I); return text; }
            // CMD tager kun én linje. Få enkle kommandoer sættes sammen; resten er et script.
            var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l != "" && !Regex.IsMatch(l, @"^(@?rem(\s|$)|::)", I)).ToList();
            if (lines.Count == 0) { problem = "Der er ingen kommando at køre."; return null; }
            string one = string.Join(" & ", lines);
            asFile = lines.Count > 1 && (lines.Count > 5 || lines.Any(l => l.StartsWith(":") || l.StartsWith("@") || l.EndsWith("^") || l.EndsWith("(") || l.StartsWith(")") || Regex.IsMatch(l, @"\b(goto|setlocal|set|for|if)\b|%%|%~", I))) || one.Length > 7500;
            return asFile ? text : one;
        }

        static string Temp { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartClipboard", "scripts"); } }
        /// <summary>Lægger scriptet i en midlertidig fil. Den slettes, næste gang programmet starter efter et døgn.</summary>
        public static string ToFile(string text, string shell, string folder = null)
        {
            folder = folder ?? Temp;
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "script-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + Extension(shell));
            Save(file, shell == CmdRef.Cmd ? "@chcp 65001 >nul\n" + text : text, shell);
            return file;
        }
        public static string Extension(string shell) { return shell == CmdRef.Ps ? ".ps1" : shell == CmdRef.Cmd ? ".cmd" : shell == CmdRef.Other ? ".sh" : ".txt"; }
        /// <summary>PowerShell 5 kræver et mærke forrest for at læse æ, ø og å rigtigt. CMD og Linux kan ikke lide det.</summary>
        public static void Save(string file, string text, string shell)
        {
            text = text.Replace("\r\n", "\n");
            File.WriteAllText(file, shell == CmdRef.Other ? text : text.Replace("\n", "\r\n"), new UTF8Encoding(shell == CmdRef.Ps));
        }
        /// <summary>Læser en fil. Uden mærke forrest prøves UTF-8, og ellers den gamle Windows-tegntabel.</summary>
        public static string Read(string file)
        {
            byte[] b = File.ReadAllBytes(file);
            try { using (var r = new StreamReader(new MemoryStream(b), new UTF8Encoding(false, true), true)) return r.ReadToEnd(); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(b); }
        }
        public static void CleanUp()
        {
            try { foreach (var f in new DirectoryInfo(Temp).GetFiles("script-*")) if (DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(1)) f.Delete(); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public static ProcessStartInfo StartInfo(string prepared, string shell, bool admin, string file = null)
        {
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System); // altid det rigtige program, aldrig et fra PATH
            // RemoteSigned gælder kun dette vindue. Har virksomheden sat en strammere politik, vinder den.
            var p = shell == CmdRef.Ps
                ? new ProcessStartInfo(Path.Combine(sys, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoLogo -NoExit " + (!string.IsNullOrEmpty(file) ? "-ExecutionPolicy RemoteSigned -File " + Quote(file) : "-Command " + Quote(prepared)))
                : new ProcessStartInfo(Path.Combine(sys, "cmd.exe"), "/s /k \"" + (!string.IsNullOrEmpty(file) ? "\"" + file + "\"" : prepared) + "\""); // med /s fjernes kun det yderste sæt anførselstegn
            p.UseShellExecute = true;
            p.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (admin) p.Verb = "runas";
            return p;
        }

        /// <summary>Ét argument efter Windows' regler, så anførselstegn og skråstreger når uændret frem.</summary>
        public static string Quote(string s)
        {
            var b = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return b.Append('\\', slashes * 2).Append('"').ToString();
        }

        /// <summary>Viser kommandoen og kører den, hvis brugeren vælger det.</summary>
        public static void Ask(App app, Window owner, ClipItem it, string text)
        {
            var w = Ui.Load<Window>("Run.xaml");
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            if (owner != null) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Topmost = true; Native.PlaceAtCursor(w); }
            var run = w.Get<Button>("Run"); var admin = w.Get<Button>("Admin"); var err = w.Get<TextBlock>("Error"); var cancel = w.Get<Button>("Cancel");
            string problem; bool asFile; string ready = Prepare(text, it.Shell, out asFile, out problem);
            int count = (ready ?? text).Split('\n').Length;
            w.Title = "Kør i " + (it.Shell == CmdRef.Ps ? "PowerShell" : "CMD") + (count > 1 ? ", " + count + " linjer" : "");
            if (count > 10) { w.Width = 820; w.Height = 620; }
            Look.Paint(w.Get<TextBlock>("Command"), ready ?? text, it.Shell, false);

            var from = w.Get<TextBlock>("From");
            from.Text = it.Shared != null ? "Fra Fælles. " + it.Shared.History : it.Kept ? "Gemt af dig." : "Kopieret tekst. Kør kun kommandoer fra et sted, du stoler på.";
            var warnings = Warnings(text);
            var list = w.Get<StackPanel>("Warnings");
            foreach (string s in warnings) list.Children.Add(new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = (System.Windows.Media.Brush)Application.Current.Resources["Amber"], Margin = new Thickness(0, 8, 0, 0) });
            if (problem != null) { err.Text = problem; err.Show(true); run.IsEnabled = admin.IsEnabled = false; }
            // Ved en advarsel skal der klikkes; Enter må ikke være nok.
            run.IsDefault = warnings.Count == 0;

            Action<bool> go = elevated =>
            {
                try { using (Process.Start(StartInfo(ready, it.Shell, elevated, asFile ? ToFile(ready, it.Shell) : null))) { } w.DialogResult = true; }
                catch (Win32Exception ex) { if (ex.NativeErrorCode != 1223) { err.Text = "Kunne ikke starte. " + ex.Message; err.Show(true); } } // 1223: brugeren sagde nej til administrator
                catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException) { err.Text = "Kunne ikke starte. " + ex.Message; err.Show(true); }
            };
            run.Click += delegate { go(false); };
            admin.Click += delegate { go(true); };
            w.Loaded += delegate { w.Activate(); (run.IsDefault && run.IsEnabled ? run : cancel).Focus(); };
            if (owner == null) w.ContentRendered += delegate { Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(w).Handle); };
            w.ShowDialog();
        }
    }
}
