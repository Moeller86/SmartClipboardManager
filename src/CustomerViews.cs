using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SmartClipboard
{
    /// <summary>En kunde eller en af dens oplysninger i en liste. Bruger samme "Row"-skabelon som historikken.</summary>
    public sealed class CustomerRow
    {
        public Customer Item { get; private set; }
        public Customer Customer { get { return Item; } }
        public Fact Fact { get; private set; }
        /// <summary>Kundens note. Den ligger ikke blandt oplysningerne.</summary>
        public bool IsNote { get; private set; }
        public string Preview { get; private set; }
        public string Sub { get; private set; }
        public string Age { get; private set; }
        public string Badge { get; private set; }
        public bool Mono { get { return false; } }
        public bool Fav { get { return false; } }
        public bool CanDelete { get { return false; } }
        public bool CanRun { get { return false; } }
        public Geometry Icon { get; private set; }
        public Brush Ink { get; private set; }
        public Brush Tint { get; private set; }

        CustomerRow(Geometry icon, Kind color) { Icon = icon; Ink = Look.Ink(color); Tint = Look.Tint(color); }

        public CustomerRow(Customer c) : this(Look.Icon(Kind.Path), c.Done.HasValue ? Kind.Command : Kind.Ip)
        {
            Item = c; Preview = c.Name; Age = Row.AgeOf(c.Used);
            Sub = CustomerPanel.StatusOf(c);
            Badge = c.Done.HasValue ? "Færdig" : null;
        }

        public CustomerRow(Customer c, Fact f, bool withName) : this(f.Image != null ? Look.Picture : !c.Facts.Contains(f) ? Look.Note : Look.Icon(KindOf(f)), !c.Facts.Contains(f) ? Kind.Path : f.Image != null ? Kind.Url : KindOf(f))
        {
            Item = c; Fact = f; IsNote = !c.Facts.Contains(f); Preview = f.Label; Age = Row.AgeOf(f.Added);
            string v = f.Image != null ? "Billede" : f.Hidden ? "••••••••" : f.Value.Split('\n')[0].Trim();
            Sub = withName ? c.Name + ": " + v : v;
            Badge = f.Topic.Trim() == "" ? null : f.Topic.Trim();
        }
        static Kind KindOf(Fact f) { return f.Hidden ? Kind.Secret : Detector.Detect(f.Value); }

        /// <summary>Linjen, der opretter en ny kunde.</summary>
        public static CustomerRow New(string name) { return new CustomerRow(Look.Plus, Kind.Command) { Preview = "Opret \"" + name + "\"", Sub = "Ny kunde" }; }
        public override string ToString() { return Preview + ", " + Sub; }
    }

    /// <summary>En kundes oplysninger som kort, ét pr. emne. Bruges i hovedvinduet og i hurtigvisningen.</summary>
    public sealed class FactCards
    {
        readonly App app;
        readonly StackPanel body;
        readonly Func<Window> owner;
        readonly Action<string> flash;
        readonly Action<Customer, Fact> edit;
        readonly bool keys;
        readonly HashSet<Fact> shown = new HashSet<Fact>(); // skjulte værdier, der er vist lige nu
        public bool MenuOpen { get; private set; }
        public event Action MenuClosed;

        /// <param name="keys">Om knapperne kan få fokus med Tab.</param>
        public FactCards(App app, StackPanel body, Func<Window> owner, Action<string> flash, Action<Customer, Fact> edit, bool keys)
        { this.app = app; this.body = body; this.owner = owner; this.flash = flash; this.edit = edit; this.keys = keys; }

        public void HideAll() { shown.Clear(); }
        public void Clear() { body.Children.Clear(); }
        public void Show(Customer c)
        {
            body.Children.Clear();
            foreach (var g in c.Topics)
            {
                body.Children.Add(new TextBlock { Text = g.Key == "" ? "Andet" : g.Key, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 16, 0, 7) });
                var rows = new StackPanel();
                foreach (var f in g) rows.Children.Add(FactRow(c, f, rows.Children.Count > 0));
                body.Children.Add(new Border { Style = Res<Style>("Card"), Child = rows });
            }
        }
        bool Confirm(string text)
        {
            var o = owner();
            return (o != null ? MessageBox.Show(o, text, "Slet oplysning", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel)
                : MessageBox.Show(text, "Slet oplysning", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel)) == MessageBoxResult.OK;
        }
        static T Res<T>(string key) { return (T)Application.Current.Resources[key]; }

        Border FactRow(Customer c, Fact f, bool line)
        {
            var grid = new Grid { Margin = new Thickness(14, 5, 5, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = f.Label, FontSize = 13, Foreground = Res<Brush>("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 10, 4) });

            bool hide = f.Hidden && !shown.Contains(f);
            UIElement picture = null;
            if (f.Image != null)
            {
                byte[] b = app.Customers.LoadImage(f.Image);
                if (b == null) picture = new TextBlock { Text = "Billedet kunne ikke læses", FontSize = 13, Foreground = Res<Brush>("Amber"), Margin = new Thickness(0, 6, 0, 6) };
                else
                {
                    var im = new Image { Source = Pictures.Thumb(b, 360), MaxHeight = 130, MaxWidth = 200, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 8, 6), Cursor = Cursors.Hand, ToolTip = "Vis i fuld størrelse" };
                    System.Windows.Automation.AutomationProperties.SetName(im, f.Label);
                    im.MouseLeftButtonUp += delegate { ShowPicture(f); };
                    picture = im;
                }
                Grid.SetColumn(picture, 1); grid.Children.Add(picture);
            }
            var value = new TextBox
            {
                Text = hide ? "••••••••" : f.Value, IsReadOnly = true, IsTabStop = false, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0, 4, 8, 4),
                TextWrapping = TextWrapping.Wrap, FontFamily = Res<FontFamily>("Mono"), FontSize = 13, Focusable = !hide, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Grid.SetColumn(value, 1); if (picture == null) grid.Children.Add(value);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            if (f.Hidden) buttons.Children.Add(Small(hide ? "Vis" : "Skjul", () => { if (!shown.Remove(f)) shown.Add(f); Show(c); }));
            if (f.Image != null) buttons.Children.Add(Small("Kopiér", () => CopyPicture(f)));
            else buttons.Children.Add(Small("Kopiér", () => flash(app.Copy(f.Value, f.Hidden) ? f.Label + " kopieret" : "Kunne ikke kopiere. Prøv igen.")));
            buttons.Children.Add(Small("Ret", () => edit(c, f)));
            Grid.SetColumn(buttons, 2); grid.Children.Add(buttons);

            var menu = new ContextMenu();
            MenuAdd(menu, "Ret...", () => edit(c, f));
            if (f.Image == null) MenuAdd(menu, "Vis på mobil", () => PhoneDialog.Show(app, owner(), f.Value, f.Hidden));
            MenuAdd(menu, "Flyt op", () => app.Customers.Move(c, f, -1));
            MenuAdd(menu, "Flyt ned", () => app.Customers.Move(c, f, 1));
            MenuAdd(menu, "Slet", () =>
            {
                if (Confirm("Slet " + f.Label + " hos " + c.Name + "?")) app.Customers.Remove(c, f);
            });
            menu.Opened += delegate { MenuOpen = true; }; menu.Closed += delegate { MenuOpen = false; var m = MenuClosed; if (m != null) m(); };
            value.ContextMenu = menu;
            return new Border { Child = grid, ContextMenu = menu, Background = Brushes.Transparent, BorderBrush = Res<Brush>("Line"), BorderThickness = new Thickness(0, line ? 1 : 0, 0, 0) };
        }

        Button Small(string text, Action act)
        {
            var b = new Button { Style = Res<Style>("Quiet"), Content = text, FontSize = 12, Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(0), Focusable = keys };
            b.Click += delegate { act(); };
            return b;
        }
        void MenuAdd(ContextMenu m, string text, Action act)
        {
            var i = new MenuItem { Header = text };
            i.Click += delegate { body.Dispatcher.BeginInvoke(act, System.Windows.Threading.DispatcherPriority.Background); };
            m.Items.Add(i);
        }

        void ShowPicture(Fact f)
        {
            byte[] b = app.Customers.LoadImage(f.Image);
            if (b == null) return;
            var img = Pictures.Thumb(b, 0);
            var area = SystemParameters.WorkArea;
            var w = new Window
            {
                Title = f.Label, WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = false, Background = Res<Brush>("Bg"),
                Width = Math.Min(area.Width * 0.9, Math.Max(360, img.PixelWidth + 40)), Height = Math.Min(area.Height * 0.9, Math.Max(260, img.PixelHeight + 70)),
                Content = new Image { Source = img, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(10) }
            };
            var o = owner(); if (o != null) { w.Owner = o; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            w.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            w.Show();
        }
        void CopyPicture(Fact f)
        {
            byte[] b = app.Customers.LoadImage(f.Image);
            try { if (b == null) flash("Billedet kunne ikke læses"); else { Clipboard.SetImage(Pictures.Thumb(b, 0)); flash("Billede kopieret"); } }
            catch (System.Runtime.InteropServices.COMException) { flash("Kunne ikke kopiere. Prøv igen."); }
        }
    }

    /// <summary>Fanen Kundenoter i hovedvinduet.</summary>
    public sealed class CustomerPanel
    {
        readonly App app;
        readonly Window win;
        readonly ListBox list;
        readonly TextBox query;
        readonly StackPanel body;
        readonly TextBlock heading, meta, empty;
        readonly FrameworkElement detail, emptyBox;
        readonly Button done, copy;
        readonly Action<string> flash;
        readonly TextBox note;
        readonly CheckBox noteWord;
        bool loadingNote;
        readonly FactCards cards;

        public CustomerPanel(App app, Window win, Action<string> flash)
        {
            this.app = app; this.win = win; this.flash = flash;
            list = win.Get<ListBox>("CustList"); query = win.Get<TextBox>("Query"); body = win.Get<StackPanel>("CustBody"); cards = new FactCards(app, body, () => win, flash, Add, true);
            heading = win.Get<TextBlock>("CustName"); meta = win.Get<TextBlock>("CustMeta"); empty = win.Get<TextBlock>("CustEmpty");
            detail = win.Get<FrameworkElement>("CustDetail"); emptyBox = win.Get<FrameworkElement>("CustEmptyBox");
            done = win.Get<Button>("CustDone"); copy = win.Get<Button>("CustCopy");
            list.SelectionChanged += delegate { if (list.SelectedItem != null) { cards.HideAll(); ShowDetail(); } };
            note = win.Get<TextBox>("CustNote"); noteWord = win.Get<CheckBox>("CustNoteWord");
            Action keep = () =>
            {
                win.Get<TextBlock>("CustNoteHint").Show(note.Text == ""); noteWord.Show(note.Text != "");
                if (loadingNote || Current == null) return;
                app.Customers.SetNote(Current, note.Text, noteWord.IsChecked == true);
                copy.IsEnabled = CanCopy(Current);
            };
            note.TextChanged += delegate { keep(); };
            noteWord.Checked += delegate { keep(); }; noteWord.Unchecked += delegate { keep(); };
            query.TextChanged += delegate { if (Active) Refresh(null); };
            app.Customers.Changed += delegate { if (Active) Refresh(null); };
            win.Get<Button>("CustNew").Click += delegate { Add(null, null); };
            win.Get<Button>("CustAdd").Click += delegate { Add(Current, null); };
            win.Get<Button>("CustPicture").Click += delegate { PickPicture(); };
            var box = win.Get<Grid>("CustDetailBox");
            box.AllowDrop = true;
            box.DragOver += (s, e) => { e.Effects = Current != null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            box.Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                e.Handled = true;
                if (files != null) win.Dispatcher.BeginInvoke(new Action(() => AddFiles(files.Where(Pictures.IsPicture).ToArray())));
            };
            copy.Click += delegate { CopyAll(); };
            done.Click += delegate { if (Current != null) app.Customers.ToggleDone(Current); };
            win.Get<Button>("CustDelete").Click += delegate
            {
                var c = Current;
                if (c != null && MessageBox.Show(win, "Slet mappen for " + c.Name + " med " + Count(c) + "? Det kan ikke fortrydes.", "Slet kunde", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
                    app.Customers.Remove(c);
            };
        }

        public bool Active { get { return win.IsVisible && win.Get<RadioButton>("TabCust").IsChecked == true; } }
        Customer Current { get { var r = list.SelectedItem as CustomerRow; return r == null ? null : r.Item; } }

        static string Count(Customer c) { return c.Facts.Count == 1 ? "1 oplysning" : c.Facts.Count + " oplysninger"; }
        public static string StatusOf(Customer c)
        {
            if (c.Done.HasValue) return "Dokumenteret, slettes om " + Math.Max(1, CustomerStore.KeepDoneDays - (int)(DateTime.UtcNow - c.Done.Value).TotalDays) + " dage";
            int days = (int)(DateTime.UtcNow - c.Started).TotalDays;
            return days >= CustomerStore.RemindDays ? Count(c) + ", har ventet " + days + " dage på at blive dokumenteret" : Count(c);
        }

        public void Refresh(Customer select)
        {
            string keep = select != null ? select.Id : Current != null ? Current.Id : null;
            var rows = app.Customers.Search(query.Text).Select(c => new CustomerRow(c)).ToList();
            list.ItemsSource = rows;
            int at = rows.FindIndex(r => r.Item.Id == keep);
            list.SelectedIndex = rows.Count == 0 ? -1 : Math.Max(0, at);
            emptyBox.Show(rows.Count == 0);
            empty.Text = query.Text != "" ? "Ingen kunder matcher \"" + query.Text + "\"."
                : "Saml oplysninger til en kunde her, og kopiér dem samlet til Word senere. Højreklik på noget i historikken, og vælg Læg til kunde.";
            ShowDetail();
        }

        void ShowDetail()
        {
            var c = Current;
            detail.Visibility = c == null ? Visibility.Hidden : Visibility.Visible;
            if (c == null) cards.Clear();
            if (c == null) return;
            if (note.Tag != c || note.Text != (c.Note ?? ""))
            {
                loadingNote = true;
                bool other = note.Tag != c;
                note.Tag = c; note.Text = c.Note ?? "";
                if (other) { note.IsUndoEnabled = false; note.IsUndoEnabled = true; } // Ctrl+Z må ikke hente en anden kundes note
                loadingNote = false;
            }
            loadingNote = true; noteWord.IsChecked = c.NoteToWord; loadingNote = false;
            heading.Text = c.Name;
            meta.Text = StatusOf(c) + ". Startet " + c.Started.ToLocalTime().ToString("d. MMMM", new CultureInfo("da-DK")) + ".";
            done.Content = c.Done.HasValue ? "Åbn igen" : "Færdig";
            copy.IsEnabled = CanCopy(c);
            cards.Show(c);
        }
        public static bool CanCopy(Customer c) { return c.Facts.Count > 0 || c.NoteToWord && !string.IsNullOrWhiteSpace(c.Note); }
        void Add(Customer c, Fact f)
        {
            var r = FactDialog.Ask(app, win, c == null ? "" : c.Name, f, null);
            if (r == null) return;
            if (query.Text != "") query.Text = "";
            Refresh(r);
        }

        void MenuAdd(ContextMenu m, string text, Action act)
        {
            var i = new MenuItem { Header = text };
            i.Click += delegate { win.Dispatcher.BeginInvoke(act, System.Windows.Threading.DispatcherPriority.Background); };
            m.Items.Add(i);
        }

        // ---------- Billeder ----------

        /// <summary>Ctrl + V på fanen Kundenoter.</summary>
        public void Paste()
        {
            if (Current == null) { flash("Vælg eller opret en kunde først"); return; }
            byte[] b = Pictures.FromClipboard();
            if (b == null) { flash("Der er ikke noget billede på udklipsholderen"); return; }
            AddPicture(b, "Skærmbillede", "");
        }

        void PickPicture()
        {
            if (Current == null) return;
            if (Pictures.OnClipboard())
            {
                var m = new ContextMenu { PlacementTarget = win.Get<Button>("CustPicture"), Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
                MenuAdd(m, "Fra udklipsholderen (Ctrl + V)", Paste);
                MenuAdd(m, "Vælg fil...", PickFiles);
                m.IsOpen = true;
            }
            else PickFiles();
        }
        void PickFiles()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Vælg billeder", Filter = Pictures.FileFilter, Multiselect = true };
            if (d.ShowDialog(win) == true) AddFiles(d.FileNames);
        }
        void AddFiles(string[] files)
        {
            for (int i = 0; i < files.Length && Current != null; i++)
            {
                byte[] b;
                try { b = Pictures.FromFile(files[i]); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(win, System.IO.Path.GetFileName(files[i]) + ": " + ex.Message, "Billede", MessageBoxButton.OK, MessageBoxImage.Warning);
                    continue;
                }
                if (!AddPicture(b, "", files.Length > 1 ? " " + (i + 1) + " af " + files.Length : "")) return;
            }
        }
        bool AddPicture(byte[] b, string label, string count)
        {
            var r = FactDialog.Ask(app, win, Current.Name, null, null, b, label, count);
            if (r != null) Refresh(r);
            return r != null;
        }

        void CopyAll()
        {
            var c = Current;
            if (c == null) return;
            flash(app.CopyRich(CustomerStore.ToText(c), Rtf.Build(c, app.Customers.LoadImage)) ? "Kopieret. Indsæt i Word med Ctrl + V." : "Kunne ikke kopiere. Prøv igen.");
        }
    }

    /// <summary>Vinduet "Læg til kunde". Husker kunde og emne, så de næste oplysninger kun kræver et tryk på Enter.</summary>
    public static class FactDialog
    {
        /// <param name="edit">Oplysningen der rettes, eller null.</param>
        /// <param name="source">Linjen fra historikken, eller null.</param>
        public static Customer Ask(App app, Window owner, string customer, Fact edit, ClipItem source, byte[] picture = null, string pictureLabel = "", string count = "")
        {
            var w = Ui.Load<Window>("Fact.xaml");
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            if (owner != null) w.Owner = owner;
            else { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Topmost = true; Native.PlaceAtCursor(w); }
            var cust = w.Get<TextBox>("Cust"); var topic = w.Get<TextBox>("Topic"); var label = w.Get<TextBox>("Label"); var value = w.Get<TextBox>("Value");
            var masked = w.Get<Border>("Masked"); var hidden = w.Get<CheckBox>("Hide"); var ok = w.Get<Button>("Ok");
            byte[] shownPicture = picture ?? (edit != null && edit.Image != null ? app.Customers.LoadImage(edit.Image) : null);
            bool isPicture = picture != null || edit != null && edit.Image != null;
            if (isPicture)
            {
                w.Get<TextBlock>("ValueTitle").Text = "Billede"; hidden.Show(false);
                if (shownPicture != null) w.Get<Image>("Preview").Source = Pictures.Thumb(shownPicture, 700);
                w.Get<Border>("PreviewBox").Show(true);
            }
            var kind = source != null ? source.Kind : Kind.Text;
            bool reveal = source == null && edit == null, touched = false;

            w.Title = edit != null ? "Ret oplysning" : picture != null ? "Læg billede" + count + " til kunde" : "Læg til kunde";
            ok.Content = edit != null ? "Gem" : "Læg til";
            if (customer == "" && (source != null || picture != null)) { var last = app.Customers.All.FirstOrDefault(c => !c.Done.HasValue); if (last != null) customer = last.Name; }
            cust.Text = customer;
            topic.Text = edit != null ? edit.Topic : customer == "" ? "" : app.Customers.LastTopic;
            value.Text = edit != null ? edit.Value : source != null ? source.Insert.Trim() : "";
            if (edit != null) kind = Detector.Detect(edit.Value);
            hidden.IsChecked = edit != null ? edit.Hidden : kind == Kind.Secret;
            label.Text = edit != null ? edit.Label : picture != null ? pictureLabel : source == null || kind == Kind.Text ? "" : CustomerStore.LabelsFor(kind, value.Text)[0];

            Action check = () =>
            {
                ok.IsEnabled = cust.Text.Trim() != "" && label.Text.Trim() != "" && (isPicture || value.Text.Trim() != "");
                bool mask = hidden.IsChecked == true && !reveal && value.Text != "";
                masked.Show(mask && !isPicture); value.Show(!mask && !isPicture);
            };
            Action chips = () =>
            {
                var c = app.Customers.All.FirstOrDefault(x => x.Name.Equals(cust.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
                Fill(w.Get<WrapPanel>("TopicIdeas"), topic, (c == null ? new string[0] : c.Topics.Select(g => g.Key)).Concat(CustomerStore.CommonTopics), 7);
                Fill(w.Get<WrapPanel>("LabelIdeas"), label, isPicture ? CustomerStore.PictureLabels : CustomerStore.LabelsFor(kind, value.Text), 6);
            };
            foreach (var t in new[] { cust, topic, label }) t.TextChanged += delegate { chips(); check(); };
            // Hedder feltet noget med kode, skjules værdien, medmindre brugeren selv har valgt.
            label.TextChanged += delegate { if (!touched && edit == null && !isPicture) hidden.IsChecked = kind == Kind.Secret || Fields.IsSensitive(label.Text); };
            value.TextChanged += delegate { if (source == null) kind = Detector.Detect(value.Text); chips(); check(); };
            hidden.Click += delegate { touched = true; };
            hidden.Checked += delegate { check(); }; hidden.Unchecked += delegate { check(); };
            w.Get<Button>("MakeCode").Show(!isPicture && source == null);
            w.Get<Button>("MakeCode").Click += delegate
            {
                string made = CodeDialog.Ask(app, w, "Brug koden", false);
                if (made == null) return;
                value.Text = made; reveal = true; hidden.IsChecked = true; touched = true;
                if (label.Text.Trim() == "") label.Text = "Adgangskode";
                check();
            };
            w.Get<Button>("Reveal").Click += delegate { reveal = true; check(); value.Focus(); };
            chips(); check();
            CustomerPicker.Attach(app, w, cust, w.Get<Button>("CustOpen"));

            Customer result = null;
            ok.Click += delegate
            {
                var f = new Fact { Topic = topic.Text.Trim(), Label = label.Text.Trim(), Value = value.Text.Trim(), Hidden = hidden.IsChecked == true };
                if (edit != null) f.Added = edit.Added;
                try
                {
                    f.Image = picture != null ? app.Customers.SaveImage(picture) : edit != null ? edit.Image : null;
                    result = app.Customers.Put(cust.Text, f, edit);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(w, "Kunne ikke gemme: " + ex.Message, "Læg til kunde", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (source != null && f.Hidden) app.Store.HideSoon(source);
                w.DialogResult = true;
            };
            w.Loaded += delegate { w.Activate(); (cust.Text == "" ? cust : topic.Text == "" ? topic : label).Focus(); };
            // Popuppen lukker, når dette vindue åbner, og Windows kan da nå at give fokus til et andet program.
            if (owner == null) w.ContentRendered += delegate { Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(w).Handle); };
            w.ShowDialog();
            return result;
        }

        static void Fill(WrapPanel p, TextBox box, IEnumerable<string> ideas, int max)
        {
            var show = ideas.Where(x => x != "" && !x.Equals(box.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(max).ToList();
            p.Children.Clear();
            foreach (string s in show)
            {
                string pick = s;
                var b = new Button { Content = new TextBlock { Text = s }, Padding = new Thickness(8, 3, 8, 3), FontSize = 12, Margin = new Thickness(0, 0, 5, 5), IsTabStop = false };
                b.Click += delegate { box.Text = pick; box.Focus(); box.CaretIndex = pick.Length; };
                p.Children.Add(b);
            }
            p.Show(show.Count > 0);
        }
    }

    /// <summary>Kundefeltets dropdown: vælg på listen, eller skriv for at søge. Et nyt navn opretter kunden.</summary>
    static class CustomerPicker
    {
        public static void Attach(App app, Window w, TextBox box, Button arrow)
        {
            var list = new ListBox { Focusable = false, MaxHeight = 236, Margin = new Thickness(5) };
            var res = Application.Current.Resources;
            var pop = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = box, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4, StaysOpen = true, AllowsTransparency = true,
                Child = new Border { Background = (Brush)res["Raised"], BorderBrush = (Brush)res["Line"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Child = list }
            };
            System.Windows.Documents.TextElement.SetFontFamily(pop.Child, (FontFamily)res["Ui"]);
            bool setting = false;

            Action<bool> fill = everyone =>
            {
                string q = box.Text.Trim();
                bool known = app.Customers.All.Any(c => c.Name.Equals(q, StringComparison.CurrentCultureIgnoreCase));
                var rows = app.Customers.ByName(everyone ? "" : q).Select(c => new CustomerRow(c)).ToList();
                if (q != "" && !known) rows.Add(CustomerRow.New(q));
                list.ItemsSource = rows;
                list.SelectedIndex = rows.Count == 0 ? -1 : Math.Max(0, rows.FindIndex(r => r.Item != null && r.Item.Name.Equals(q, StringComparison.CurrentCultureIgnoreCase)));
                if (rows.Count > 0) list.ScrollIntoView(list.SelectedItem);
                ((FrameworkElement)pop.Child).Width = box.ActualWidth;
                pop.IsOpen = rows.Count > 0;
            };
            Action<CustomerRow> choose = r =>
            {
                setting = true;
                if (r.Item != null) box.Text = r.Item.Name;
                setting = false;
                box.CaretIndex = box.Text.Length; pop.IsOpen = false; box.Focus();
            };

            box.TextChanged += delegate { if (!setting && box.IsKeyboardFocused) fill(false); };
            box.PreviewMouseLeftButtonUp += delegate { if (!pop.IsOpen && box.SelectionLength == 0) { fill(true); box.SelectAll(); } };
            arrow.Click += delegate { bool was = pop.IsOpen; box.Focus(); if (was) pop.IsOpen = false; else { fill(true); box.SelectAll(); } };
            box.PreviewKeyDown += (s, e) =>
            {
                if (!pop.IsOpen) { if (e.Key == Key.Down) { fill(true); e.Handled = true; } return; }
                if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.Key == Key.Down ? 1 : -1)));
                    list.ScrollIntoView(list.SelectedItem);
                }
                else if (e.Key == Key.Enter && list.SelectedItem != null) choose((CustomerRow)list.SelectedItem);
                else if (e.Key == Key.Escape) pop.IsOpen = false;
                else return;
                e.Handled = true; // Enter og Esc må ikke også lukke vinduet
            };
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var d = e.OriginalSource as DependencyObject;
                while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
                if (d != null) { choose((CustomerRow)((ListBoxItem)d).DataContext); e.Handled = true; }
            };
            box.LostKeyboardFocus += (s, e) => { if (!(e.NewFocus is ListBoxItem)) pop.IsOpen = false; };
            w.LocationChanged += delegate { pop.IsOpen = false; };
            w.Deactivated += delegate { pop.IsOpen = false; };
            w.Closed += delegate { pop.IsOpen = false; };
        }
    }
}
