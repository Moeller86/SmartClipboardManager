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
    /// <summary>En kunde i listen. Bruger samme "Row"-skabelon som historikken.</summary>
    public sealed class CustomerRow
    {
        static readonly Geometry Folder = Look.Icon(Kind.Path);
        public Customer Item { get; private set; }
        public string Preview { get; private set; }
        public string Sub { get; private set; }
        public string Age { get; private set; }
        public string Badge { get; private set; }
        public bool Mono { get { return false; } }
        public bool Fav { get { return false; } }
        public Geometry Icon { get { return Folder; } }
        public Brush Ink { get { return Look.Ink(Item.Done.HasValue ? Kind.Command : Kind.Ip); } }
        public Brush Tint { get { return Look.Tint(Item.Done.HasValue ? Kind.Command : Kind.Ip); } }

        public CustomerRow(Customer c)
        {
            Item = c; Preview = c.Name; Age = Row.AgeOf(c.Used);
            Sub = CustomerPanel.StatusOf(c);
            Badge = c.Done.HasValue ? "Færdig" : null;
        }
        public override string ToString() { return Preview + ", " + Sub; }
    }

    /// <summary>Fanen Kunder i hovedvinduet.</summary>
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
        readonly HashSet<Fact> shown = new HashSet<Fact>(); // skjulte værdier, der er vist lige nu

        public CustomerPanel(App app, Window win, Action<string> flash)
        {
            this.app = app; this.win = win; this.flash = flash;
            list = win.Get<ListBox>("CustList"); query = win.Get<TextBox>("Query"); body = win.Get<StackPanel>("CustBody");
            heading = win.Get<TextBlock>("CustName"); meta = win.Get<TextBlock>("CustMeta"); empty = win.Get<TextBlock>("CustEmpty");
            detail = win.Get<FrameworkElement>("CustDetail"); emptyBox = win.Get<FrameworkElement>("CustEmptyBox");
            done = win.Get<Button>("CustDone"); copy = win.Get<Button>("CustCopy");
            list.SelectionChanged += delegate { if (list.SelectedItem != null) { shown.Clear(); ShowDetail(); } };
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
            body.Children.Clear();
            if (c == null) return;
            heading.Text = c.Name;
            meta.Text = StatusOf(c) + ". Startet " + c.Started.ToLocalTime().ToString("d. MMMM", new CultureInfo("da-DK")) + ".";
            done.Content = c.Done.HasValue ? "Åbn igen" : "Færdig";
            copy.IsEnabled = c.Facts.Count > 0;
            foreach (var g in c.Topics)
            {
                body.Children.Add(new TextBlock { Text = g.Key == "" ? "Andet" : g.Key, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 16, 0, 7) });
                var rows = new StackPanel();
                foreach (var f in g) rows.Children.Add(FactRow(c, f, rows.Children.Count > 0));
                body.Children.Add(new Border { Style = Res<Style>("Card"), Child = rows });
            }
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
            if (f.Hidden) buttons.Children.Add(Small(hide ? "Vis" : "Skjul", () => { if (!shown.Remove(f)) shown.Add(f); ShowDetail(); }));
            if (f.Image != null) buttons.Children.Add(Small("Kopiér", () => CopyPicture(f)));
            else buttons.Children.Add(Small("Kopiér", () => flash(app.Copy(f.Value, f.Hidden) ? f.Label + " kopieret" : "Kunne ikke kopiere. Prøv igen.")));
            buttons.Children.Add(Small("Ret", () => Add(c, f)));
            Grid.SetColumn(buttons, 2); grid.Children.Add(buttons);

            var menu = new ContextMenu();
            MenuAdd(menu, "Ret...", () => Add(c, f));
            MenuAdd(menu, "Flyt op", () => app.Customers.Move(c, f, -1));
            MenuAdd(menu, "Flyt ned", () => app.Customers.Move(c, f, 1));
            MenuAdd(menu, "Slet", () =>
            {
                if (MessageBox.Show(win, "Slet " + f.Label + " hos " + c.Name + "?", "Slet oplysning", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK) app.Customers.Remove(c, f);
            });
            value.ContextMenu = menu;
            return new Border { Child = grid, ContextMenu = menu, Background = Brushes.Transparent, BorderBrush = Res<Brush>("Line"), BorderThickness = new Thickness(0, line ? 1 : 0, 0, 0) };
        }

        static Button Small(string text, Action act)
        {
            var b = new Button { Style = Res<Style>("Quiet"), Content = text, FontSize = 12, Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(0) };
            b.Click += delegate { act(); };
            return b;
        }
        void MenuAdd(ContextMenu m, string text, Action act)
        {
            var i = new MenuItem { Header = text };
            i.Click += delegate { win.Dispatcher.BeginInvoke(act, System.Windows.Threading.DispatcherPriority.Background); };
            m.Items.Add(i);
        }

        void Add(Customer c, Fact f)
        {
            var r = FactDialog.Ask(app, win, c == null ? "" : c.Name, f, null);
            if (r == null) return;
            if (query.Text != "") query.Text = "";
            Refresh(r);
        }

        // ---------- Billeder ----------

        /// <summary>Ctrl + V på fanen Kunder.</summary>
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

        void ShowPicture(Fact f)
        {
            byte[] b = app.Customers.LoadImage(f.Image);
            if (b == null) return;
            var img = Pictures.Thumb(b, 0);
            var area = SystemParameters.WorkArea;
            var w = new Window
            {
                Title = f.Label, Owner = win, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Res<Brush>("Bg"),
                Width = Math.Min(area.Width * 0.9, Math.Max(360, img.PixelWidth + 40)), Height = Math.Min(area.Height * 0.9, Math.Max(260, img.PixelHeight + 70)),
                Content = new Image { Source = img, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(10) }
            };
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
                Fill(w.Get<WrapPanel>("CustIdeas"), cust, app.Customers.All.Where(x => !x.Done.HasValue).Select(x => x.Name)
                    .Where(n => c != null || n.IndexOf(cust.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0), 5);
                Fill(w.Get<WrapPanel>("TopicIdeas"), topic, (c == null ? new string[0] : c.Topics.Select(g => g.Key)).Concat(CustomerStore.CommonTopics), 7);
                Fill(w.Get<WrapPanel>("LabelIdeas"), label, isPicture ? CustomerStore.PictureLabels : CustomerStore.LabelsFor(kind, value.Text), 6);
            };
            foreach (var t in new[] { cust, topic, label }) t.TextChanged += delegate { chips(); check(); };
            // Hedder feltet noget med kode, skjules værdien, medmindre brugeren selv har valgt.
            label.TextChanged += delegate { if (!touched && edit == null && !isPicture) hidden.IsChecked = kind == Kind.Secret || Fields.IsSensitive(label.Text); };
            value.TextChanged += delegate { if (source == null) kind = Detector.Detect(value.Text); chips(); check(); };
            hidden.Click += delegate { touched = true; };
            hidden.Checked += delegate { check(); }; hidden.Unchecked += delegate { check(); };
            w.Get<Button>("Reveal").Click += delegate { reveal = true; check(); value.Focus(); };
            chips(); check();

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
}
