using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SmartClipboard
{
    public enum KeyLayout { Local, Us, Unicode }

    /// <summary>Ét tegn oversat til den fysiske tast, der skal trykkes.</summary>
    public struct Stroke { public ushort Scan; public bool Shift, AltGr; public char Char; }

    /// <summary>
    /// Skriver tekst som tastetryk til steder, hvor Ctrl+V ikke virker, fx konsoller til virtuelle maskiner.
    /// Sender rigtige tastekoder (scancodes), fordi konsoller sender dem videre til maskinen i den anden ende.
    /// </summary>
    public static class Typer
    {
        // Amerikansk tastatur: række for række, med første tasts kode.
        static readonly object[][] UsRows = {
            new object[] { 0x02, "1234567890-=", "!@#$%^&*()_+" }, new object[] { 0x10, "qwertyuiop[]", "QWERTYUIOP{}" },
            new object[] { 0x1E, "asdfghjkl;'`", "ASDFGHJKL:\"~" }, new object[] { 0x2B, "\\zxcvbnm,./", "|ZXCVBNM<>?" } };
        static readonly Dictionary<char, Stroke> Us = BuildUs();
        static Dictionary<char, Stroke> BuildUs()
        {
            var d = new Dictionary<char, Stroke>();
            foreach (var r in UsRows)
                for (int s = 1; s <= 2; s++)
                {
                    string keys = (string)r[s];
                    for (int i = 0; i < keys.Length; i++) d[keys[i]] = new Stroke { Scan = (ushort)((int)r[0] + i), Shift = s == 2, Char = keys[i] };
                }
            return d;
        }

        public static string Normalize(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n'); }

        /// <summary>Oversætter teksten. missing er de tegn, som tastaturet ikke har.</summary>
        public static List<Stroke> Plan(string text, KeyLayout layout, IntPtr hkl, out string missing)
        {
            var plan = new List<Stroke>(text.Length);
            var bad = new List<char>();
            foreach (char c in text)
            {
                Stroke s;
                bool dead = false;
                if (c == '\n') s = new Stroke { Scan = 0x1C, Char = c };
                else if (c == '\t') s = new Stroke { Scan = 0x0F, Char = c };
                else if (layout == KeyLayout.Unicode && !char.IsControl(c)) s = new Stroke { Char = c };
                else if (c == ' ') s = new Stroke { Scan = 0x39, Char = c };
                else if (layout == KeyLayout.Us ? !Us.TryGetValue(c, out s) : !Native.KeyFor(c, hkl, out s, out dead)) { if (!bad.Contains(c)) bad.Add(c); continue; }
                plan.Add(s);
                // På dansk venter fx ~ og ^ på næste tegn; et mellemrum giver tegnet alene.
                if (dead) plan.Add(new Stroke { Scan = 0x39, Char = ' ' });
            }
            missing = string.Join(" ", bad.Take(12));
            return plan;
        }

        static Session active;
        public static void Cancel() { if (active != null) active.Stop("Stoppet"); }
        public static void Start(App app, string text, bool secret)
        {
            if (active != null) active.Close();
            text = Normalize(text);
            if (text.Length > 0) active = new Session(app, text, secret);
        }

        sealed class Session
        {
            readonly App app;
            readonly string text;
            readonly Window w;
            readonly TextBlock state, warn;
            readonly RadioButton[] pick;
            readonly StackPanel layouts;
            readonly Button go, cancel;
            readonly DispatcherTimer poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
            bool approved, pressed, wasDown = true, done;
            DateTime start;
            volatile string stop;

            public Session(App app, string text, bool secret)
            {
                this.app = app; this.text = text;
                w = Ui.Load<Window>("Typing.xaml");
                state = w.Get<TextBlock>("State"); warn = w.Get<TextBlock>("Warn"); layouts = w.Get<StackPanel>("Layouts");
                go = w.Get<Button>("Go"); cancel = w.Get<Button>("Cancel");
                pick = new[] { w.Get<RadioButton>("LayLocal"), w.Get<RadioButton>("LayUs"), w.Get<RadioButton>("LayUnicode") };
                string line = text.Replace('\n', ' ');
                w.Get<TextBlock>("Preview").Text = secret ? "Skjult indhold" : line.Length > 200 ? line.Substring(0, 200) : line;

                approved = text.IndexOf('\n') < 0 && text.Length <= 500;
                pick[(int)app.Store.Cfg.TypeLayout].IsChecked = true;
                for (int i = 0; i < pick.Length; i++)
                {
                    int n = i;
                    pick[i].Checked += delegate
                    {
                        app.Store.Cfg.TypeLayout = (KeyLayout)n;
                        try { app.Store.SaveSettings(); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
                        Check();
                    };
                }
                go.Click += delegate { approved = true; Check(); };
                cancel.Click += delegate { Close(); };
                w.Closed += delegate { poll.Stop(); stop = stop ?? "Stoppet"; app.ReleaseEscape(); if (active == this) active = null; };
                poll.Tick += delegate { Poll(); };
                Native.DarkFrame(w, true);
                Native.NeverActivate(w);
                Native.PlaceCorner(w);
                app.CatchEscape();
                Check();
                w.Show();
                poll.Start();
            }

            KeyLayout Layout { get { return app.Store.Cfg.TypeLayout; } }
            public void Close() { if (!done) { done = true; w.Close(); } }
            public void Stop(string why) { stop = why; if (start == default(DateTime) || pressed) Close(); }

            /// <summary>Sandt når teksten kan skrives, og brugeren har set eventuelle advarsler.</summary>
            bool Check()
            {
                string missing;
                Plan(text, Layout, Native.LayoutOf(IntPtr.Zero), out missing);
                int lines = text.Split('\n').Length;
                bool ok = missing == "" && approved;
                warn.Text = missing != "" ? "Findes ikke på det valgte tastatur: " + missing
                    : approved ? "" : lines > 1 ? lines + " linjer. Hvert linjeskift bliver til Enter, så kommandoer kan køre med det samme."
                    : text.Length + " tegn. Det tager lidt tid at skrive.";
                warn.Show(warn.Text != "");
                go.Show(!approved && missing == "");
                state.Text = ok ? "Klik dér, hvor teksten skal skrives" : missing != "" ? "Vælg et andet tastatur" : "Vil du fortsætte?";
                return ok;
            }

            void Poll()
            {
                if (Native.KeyDown(0x1B)) { Stop("Stoppet"); return; }
                bool down = Native.KeyDown(0x01);
                if (!pressed)
                {
                    // Et nyt klik uden for vores egne vinduer vælger målet.
                    if (down && !wasDown && !Native.CursorOnOwnWindow() && Check()) { pressed = true; layouts.Show(false); start = DateTime.UtcNow.AddSeconds(2); }
                    wasDown = down;
                    return;
                }
                double left = (start - DateTime.UtcNow).TotalSeconds;
                state.Text = "Skriver om " + Math.Max(1, (int)Math.Ceiling(left)) + ". Esc stopper.";
                if (left > 0 || down) return;
                poll.Stop();
                pressed = false;
                var ignore = Run();
            }

            async Task Run()
            {
                IntPtr target = Native.GetForegroundWindow();
                string error = null, missing;
                var plan = Plan(text, Layout, Native.LayoutOf(target), out missing);
                if (target == IntPtr.Zero || Native.IsOwn(target)) error = "Der var ikke valgt noget vindue.";
                else if (missing != "") error = "Findes ikke på tastaturet: " + missing;
                else if (Native.BlockedByElevation(target)) error = "Vinduet kører som administrator. Windows tillader kun dette, hvis Smart Clipboard også gør.";
                else if (Layout != KeyLayout.Unicode && Native.CapsLock()) error = "Slå Caps Lock fra, og prøv igen.";
                int sent = 0;
                if (error == null)
                {
                    bool unicode = Layout == KeyLayout.Unicode;
                    IntPtr hkl = Native.LayoutOf(target);
                    int pause = app.Store.Cfg.TypeDelay;
                    var show = new Progress<int>(n => { if (!done && stop == null) state.Text = "Skriver " + n + " af " + plan.Count + ". Esc stopper."; });
                    error = await Task.Run(() =>
                    {
                        for (int i = 0; i < 100 && Native.ModifiersDown(); i++) Thread.Sleep(20);
                        foreach (var s in plan)
                        {
                            if (stop != null) return stop + " efter " + sent + " af " + plan.Count + " tegn.";
                            if (Native.KeyDown(0x1B)) return "Stoppet efter " + sent + " af " + plan.Count + " tegn.";
                            // Skifter fokus, må resten aldrig lande i et tilfældigt vindue.
                            if (Native.GetForegroundWindow() != target) return "Stoppet, fordi et andet vindue fik fokus. " + sent + " af " + plan.Count + " tegn blev sendt.";
                            if (!Native.Press(s, unicode && s.Scan == 0, Math.Min(pause, 10), hkl)) return "Windows afviste tastetrykket. " + sent + " af " + plan.Count + " tegn blev sendt.";
                            sent++;
                            if (sent % 5 == 0) ((IProgress<int>)show).Report(sent);
                            Thread.Sleep(pause);
                        }
                        return (string)null;
                    });
                }
                if (done) return;
                app.ReleaseEscape();
                stop = "slut";
                layouts.Show(false); go.Show(false);
                state.Text = error == null ? "Alle " + plan.Count + " tegn er sendt" : "Teksten blev ikke skrevet færdig";
                warn.Text = error ?? ""; warn.Show(error != null);
                cancel.Content = "Luk";
                await Task.Delay(error == null ? 1200 : 9000);
                Close();
            }
        }
    }
}
