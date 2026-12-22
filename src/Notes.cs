using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SmartClipboard
{
    [DataContract]
    public sealed class Note
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Text = "";
        [DataMember] public string Heading = "";  // null i noter fra før 0.24
        [DataMember] public DateTime Created = DateTime.UtcNow;
        [DataMember] public DateTime Changed = DateTime.UtcNow;

        public bool Named { get { return !string.IsNullOrWhiteSpace(Heading); } }
        public bool Empty { get { return string.IsNullOrWhiteSpace(Text) && !Named; } }
        /// <summary>Overskriften. Er der ingen, bruges første linje, og den næste vises under den i listen.</summary>
        public string Title { get { return Named ? Heading.Trim() : Line(0) ?? "Ny note"; } }
        public string Second { get { return Line(Named ? 0 : 1); } }
        /// <summary>Det, der kopieres og indsættes: teksten uden overskriften.</summary>
        public string Body { get { return string.IsNullOrWhiteSpace(Text) ? Title : Text; } }
        string Line(int n)
        {
            string s = Text.Split('\n').Select(x => x.Trim()).Where(x => x != "").Skip(n).FirstOrDefault();
            return s == null || s.Length <= 200 ? s : s.Substring(0, 200);
        }
    }

    /// <summary>Generelle noter til sig selv. Krypteret som resten, og slettes aldrig af sig selv.</summary>
    public sealed class NoteStore
    {
        readonly string file;
        readonly List<Note> all = new List<Note>();
        bool dirty;
        /// <summary>Der er noget, som skal gemmes med Flush.</summary>
        public event Action Pending;
        public string LoadProblem { get; private set; }
        public bool Loaded { get; private set; }
        /// <summary>Noterne er ændret fra en anden pc.</summary>
        public event Action Replaced;

        public NoteStore(string folder)
        {
            file = Path.Combine(folder, "noter.dat");
            if (!File.Exists(file)) return;
            try { all.AddRange(Store.Decrypt<List<Note>>(File.ReadAllBytes(file)).Where(n => n != null && n.Text != null)); foreach (var n in all) n.Heading = n.Heading ?? ""; Loaded = true; }
            catch (Exception)
            {
                string bad = Path.Combine(folder, "noter-ulaeselig-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dat");
                try { File.Move(file, bad); LoadProblem = "Noterne kunne ikke læses. Filen er beholdt som " + Path.GetFileName(bad) + "."; }
                catch (IOException) { LoadProblem = "Noterne kunne ikke læses."; }
            }
        }

        /// <summary>Senest rettede øverst.</summary>
        public List<Note> Search(string q)
        {
            var words = (q ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return all.Where(n => words.All(w => n.Text.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0 || n.Heading.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0)).OrderByDescending(n => n.Changed).ToList();
        }
        public Note Add(string text) { var n = new Note { Text = text }; all.Add(n); Touch(); return n; }
        public void Set(Note n, string text) { Set(n, n.Heading, text); }
        public void Set(Note n, string heading, string text) { if (n.Text == text && n.Heading == heading) return; if (!all.Contains(n)) all.Add(n); n.Text = text; n.Heading = heading; n.Changed = DateTime.UtcNow; Touch(); }
        public void Remove(Note n) { if (all.Remove(n)) Touch(); }
        public void DropEmpty(Note except) { if (all.RemoveAll(n => n != except && n.Empty) > 0) Touch(); }

        public List<Note> Snapshot() { return Store.FromJson<List<Note>>(Store.ToJson(all.Where(n => !n.Empty).ToList())); }
        /// <summary>Sætter alle noter. Dem, der findes, rettes på stedet. En ny, tom note, der er ved at blive skrevet, bliver.</summary>
        public void Replace(List<Note> to)
        {
            if (Merge.J(Snapshot()) == Merge.J(to)) return;
            var next = to.Select(n =>
            {
                var o = all.FirstOrDefault(x => x.Id == n.Id);
                if (o == null) return n;
                o.Text = n.Text; o.Heading = n.Heading ?? ""; o.Created = n.Created; o.Changed = n.Changed;
                return o;
            }).ToList();
            next.AddRange(all.Where(n => n.Empty && !next.Contains(n)));
            all.Clear(); all.AddRange(next);
            Touch();
            var r = Replaced; if (r != null) r();
        }
        public bool Has(Note n) { return all.Contains(n); }

        void Touch() { dirty = true; var p = Pending; if (p != null) p(); }
        public void Flush()
        {
            if (!dirty) return;
            Store.WriteAtomic(file, Store.Encrypt(all.Where(n => !n.Empty).ToList()));
            dirty = false;
        }
    }

    /// <summary>En note i en liste. Bruger samme "Row"-skabelon som historikken.</summary>
    public sealed class NoteRow
    {
        public Note Item { get; private set; }
        public string Preview { get; private set; }
        public string Sub { get; private set; }
        public string Age { get; private set; }
        public string Badge { get { return null; } }
        public bool Mono { get { return false; } }
        public bool Fav { get { return false; } }
        public bool CanDelete { get { return false; } }
        public bool CanRun { get { return false; } }
        public Geometry Icon { get; private set; }
        public Brush Ink { get { return Look.Ink(Item == null ? Kind.Command : Kind.Path); } }
        public Brush Tint { get { return Look.Tint(Item == null ? Kind.Command : Kind.Path); } }

        public NoteRow(Note n) { Item = n; Preview = n.Title; Sub = n.Second; Age = Row.AgeOf(n.Changed); Icon = Look.Note; }
        NoteRow() { }
        public static NoteRow New(string text) { return new NoteRow { Preview = "Gem \"" + text + "\"", Sub = "Ny note", Icon = Look.Plus }; }
        public override string ToString() { return Preview + ", " + Sub; }
    }

    /// <summary>Fanen Noter i hovedvinduet. Teksten gemmes, mens der skrives.</summary>
    public sealed class NotePanel
    {
        readonly App app;
        readonly Window win;
        readonly ListBox list;
        readonly TextBox query, text, head;
        readonly TextBlock meta, empty;
        readonly FrameworkElement detail, emptyBox;
        readonly DispatcherTimer relist = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        Note open;
        bool loading;

        public NotePanel(App app, Window win, Action<string> flash)
        {
            this.app = app; this.win = win;
            list = win.Get<ListBox>("NoteList"); query = win.Get<TextBox>("Query"); text = win.Get<TextBox>("NoteText"); head = win.Get<TextBox>("NoteHead");
            meta = win.Get<TextBlock>("NoteMeta"); empty = win.Get<TextBlock>("NoteEmpty"); detail = win.Get<FrameworkElement>("NoteDetail"); emptyBox = win.Get<FrameworkElement>("NoteEmptyBox");
            list.SelectionChanged += delegate { if (!loading && list.SelectedItem != null) Load(((NoteRow)list.SelectedItem).Item); };
            query.TextChanged += delegate { if (Active) Refresh(null); };
            TextChangedEventHandler typed = delegate
            {
                win.Get<TextBlock>("NoteHeadHint").Show(head.Text == "");
                if (loading || open == null) return;
                app.Notes.Set(open, head.Text, text.Text);
                ShowMeta();
                relist.Stop(); relist.Start();
            };
            text.TextChanged += typed; head.TextChanged += typed;
            head.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Down) { text.Focus(); e.Handled = true; } };
            win.Get<Button>("NoteSave").Click += delegate { Save(flash); };
            win.PreviewKeyDown += (s, e) => { if (Active && e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Save(flash); e.Handled = true; } };
            relist.Tick += delegate { relist.Stop(); if (Active && query.Text == "") Fill(open); }; // under en søgning skal noten ikke forsvinde, mens den rettes
            app.Notes.Replaced += delegate
            {
                if (open != null && !app.Notes.Has(open)) open = null;
                if (!Active) { if (open == null) Load(null); return; }
                if (open != null && head.Text != open.Heading) { loading = true; head.Text = open.Heading; loading = false; }
                if (open != null && text.Text != open.Text) { int at = text.CaretIndex; loading = true; text.Text = open.Text; loading = false; text.CaretIndex = Math.Min(at, open.Text.Length); }
                Refresh(open);
            };
            win.Activated += delegate { if (Active) Refresh(open); }; // noten kan være rettet i hurtigvisningen imens
            win.Get<Button>("NoteNew").Click += delegate { New(); };
            win.Get<Button>("NoteCopy").Click += delegate { if (open != null && !open.Empty) flash(app.Copy(open.Body, false) ? "Note kopieret" : "Kunne ikke kopiere. Prøv igen."); };
            win.Get<Button>("NotePhone").Click += delegate { if (open != null) PhoneDialog.Show(app, win, open.Body, false); };
            win.Get<Button>("NoteDelete").Click += delegate
            {
                if (open == null) return;
                if (!open.Empty && MessageBox.Show(win, "Slet noten \"" + open.Title + "\"? Det kan ikke fortrydes.", "Slet note", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
                app.Notes.Remove(open); open = null;
                Refresh(null);
            };
        }

        public bool Active { get { return win.IsVisible && win.Get<RadioButton>("TabNote").IsChecked == true; } }

        public void New()
        {
            if (query.Text != "") query.Text = "";
            app.Notes.DropEmpty(null);
            Refresh(app.Notes.Add(""));
            head.Focus();
        }

        /// <summary>Noten gemmes også af sig selv, men knappen skriver den til disken med det samme og siger til.</summary>
        void Save(Action<string> flash)
        {
            if (open == null) return;
            if (open.Empty) { flash("Skriv en overskrift eller noget tekst først"); return; }
            if (app.SaveNotes()) flash("Note gemt");
            relist.Stop(); if (query.Text == "") Fill(open);
        }

        /// <summary>En tom note, man har forladt, bliver ikke liggende.</summary>
        public void Leave() { app.Notes.DropEmpty(null); if (open != null && open.Empty) open = null; }

        public void Refresh(Note select)
        {
            Fill(select ?? open);
            var r = list.SelectedItem as NoteRow;
            if (r == null || r.Item != open || text.Text != open.Text || head.Text != open.Heading) Load(r == null ? null : r.Item);
            detail.Visibility = open == null ? Visibility.Hidden : Visibility.Visible;
        }

        void Fill(Note select)
        {
            var rows = app.Notes.Search(query.Text).Select(n => new NoteRow(n)).ToList();
            loading = true;
            list.ItemsSource = rows;
            list.SelectedIndex = rows.Count == 0 ? -1 : Math.Max(0, rows.FindIndex(r => r.Item == select));
            loading = false;
            emptyBox.Show(rows.Count == 0);
            empty.Text = query.Text != "" ? "Ingen noter matcher \"" + query.Text + "\"." : "Skriv noter til dig selv her. De gemmes, mens du skriver.";
        }

        void Load(Note n)
        {
            if (open != null && open != n && open.Empty) { app.Notes.Remove(open); relist.Start(); }
            open = n;
            loading = true; text.Text = n == null ? "" : n.Text; head.Text = n == null ? "" : n.Heading; loading = false;
            text.IsUndoEnabled = false; text.IsUndoEnabled = true; head.IsUndoEnabled = false; head.IsUndoEnabled = true; // Ctrl+Z må ikke hente den forrige note
            text.ScrollToHome();
            detail.Visibility = n == null ? Visibility.Hidden : Visibility.Visible;
            ShowMeta();
        }
        void ShowMeta()
        {
            if (open != null) meta.Text = "Oprettet " + open.Created.ToLocalTime().ToString("d. MMMM yyyy", new System.Globalization.CultureInfo("da-DK")) + ". Gemmes automatisk.";
        }
    }
}
