using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace SmartClipboard
{
    /// <summary>En række i listen. Bindes af "Row"-skabelonen i Theme.xaml.</summary>
    public sealed class Row
    {
        public ClipItem Item { get; private set; }
        public string Tag { get; private set; }
        public string Sub { get; private set; }
        public string Preview { get; private set; }
        public string Age { get; private set; }
        public bool Mono { get; private set; }
        public Geometry Icon { get; private set; }
        public Brush Ink { get; private set; }
        public Brush Tint { get; private set; }
        public string Badge { get; private set; }
        public bool Fav { get; private set; }
        public bool CanDelete { get { return Item.Shared == null; } } // fælles ting slettes for alle og kun via højreklik
        public bool CanRun { get { return Runner.Can(Item.Kind, Item.Shell); } }

        public Row(ClipItem i)
        {
            Item = i; Tag = i.Tag; Preview = i.Preview; Fav = i.Favorite;
            Icon = Look.Icon(i.Kind, i.Shell); Ink = Look.Ink(i.Kind, i.Shell); Tint = Look.Tint(i.Kind, i.Shell);
            Badge = i.Kind == Kind.Command && i.Shell != CmdRef.Other ? i.Tag : null;
            // Under et navn vises kommandoen; ellers første linje af beskrivelsen.
            string sub = i.Shared != null && i.Shared.Conflict ? "Konfliktkopi. " + i.Shared.History : i.Kind == Kind.Command && !string.IsNullOrEmpty(i.Title) ? i.Text : i.Note;
            Sub = sub.Length == 0 ? null : (sub.Length > 200 ? sub.Substring(0, 200) : sub).Trim().Split('\n')[0].Trim();
            Mono = i.Kind != Kind.Text && i.Kind != Kind.Secret && string.IsNullOrEmpty(i.Title);
            Age = AgeOf(i.Used);
        }
        public static string AgeOf(DateTime used)
        {
            var a = DateTime.UtcNow - used;
            return a.TotalMinutes < 1 ? "nu" : a.TotalHours < 1 ? (int)a.TotalMinutes + " min" : a.TotalDays < 1 ? (int)a.TotalHours + " t" : (int)a.TotalDays + " d";
        }
        public override string ToString() { return Tag + " " + Preview; } // læses op af skærmlæsere
    }

    public static class Ui
    {
        public static T Load<T>(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui." + name))
                return (T)XamlReader.Load(s);
        }
        public static T Get<T>(this Window w, string name) where T : class { return (T)w.FindName(name); }
        public static void Show(this UIElement e, bool visible) { e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }
    }

    /// <summary>Det popup og hovedvindue har til fælles: søgning, liste, handlinger og resultat.</summary>
    public abstract class ClipView
    {
        protected readonly App App;
        public readonly Window Win;
        protected readonly TextBox Query, Result;
        protected readonly ListBox List;
        protected readonly RadioButton TabAll, TabFav, TabCmd, TabShared;
        protected readonly TextBlock Note;
        readonly WrapPanel actions;
        readonly TextBlock hint, empty;
        readonly FrameworkElement emptyBox;
        List<ToolAction> current = new List<ToolAction>();
        string shownId, offered;
        bool refreshing;
        int run;
        DateTime crossed;
        /// <summary>To hurtige klik på krydset må ikke tælle som et dobbeltklik på rækken.</summary>
        protected bool JustCrossed { get { return DateTime.UtcNow - crossed < TimeSpan.FromSeconds(1); } }

        protected ClipView(App app, string xaml)
        {
            App = app;
            Win = Ui.Load<Window>(xaml);
            Query = Win.Get<TextBox>("Query"); Result = Win.Get<TextBox>("Result"); List = Win.Get<ListBox>("List");
            TabAll = Win.Get<RadioButton>("TabAll"); TabFav = Win.Get<RadioButton>("TabFav"); TabCmd = Win.Get<RadioButton>("TabCmd"); Note = Win.Get<TextBlock>("Note");
            actions = Win.Get<WrapPanel>("Actions"); hint = Win.Get<TextBlock>("Hint"); empty = Win.Get<TextBlock>("Empty"); emptyBox = Win.Get<FrameworkElement>("EmptyBox");
            Query.TextChanged += delegate { hint.Show(Query.Text.Length == 0); Refresh(true); };
            TabAll.Checked += delegate { Refresh(true); };
            TabFav.Checked += delegate { Refresh(true); };
            TabCmd.Checked += delegate { Refresh(true); };
            TabShared = Win.Get<RadioButton>("TabShared");
            TabShared.Checked += delegate { Refresh(true); };
            app.Shared.Changed += delegate { if (Win.IsVisible && Showing == Filter.Shared) Refresh(false); };
            List.SelectionChanged += delegate { if (!refreshing) ShowSelected(); };
            SetupMenu();
            // Krydset og play-ikonet på rækken, se skabelonen Row.
            List.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button; var r = b == null ? null : b.DataContext as Row;
                if (r == null) return;
                if ((string)b.Tag == "run") { e.Handled = true; crossed = DateTime.UtcNow; List.SelectedItem = r; RunItem(r.Item); AfterLaunch(); return; }
                if (!r.CanDelete) return;
                e.Handled = true; crossed = DateTime.UtcNow;
                if (!r.Item.Kept || Confirm("Slet \"" + r.Preview + "\"? Den er gemt af dig og kan ikke hentes igen.", "Slet")) Delete(r.Item);
            }));
            app.Store.Changed += delegate { if (Win.IsVisible) Refresh(List.SelectedIndex <= 0 && Result.Visibility != Visibility.Visible); }; // følg det nyeste, medmindre brugeren ser på noget
        }

        protected ClipItem Selected { get { var r = List.SelectedItem as Row; return r == null ? null : r.Item; } }

        protected Filter Showing { get { return TabFav.IsChecked == true ? Filter.Favorites : TabCmd.IsChecked == true ? Filter.Commands : TabShared.IsChecked == true ? Filter.Shared : Filter.All; } }

        public void Refresh(bool selectFirst)
        {
            string keep = selectFirst || Selected == null ? null : Selected.Id;
            int index = List.SelectedIndex;
            var rows = (Showing == Filter.Shared ? App.Shared.Search(Query.Text) : App.Store.Search(Query.Text, Showing)).Select(i => new Row(i)).ToList();
            refreshing = true; // listen nulstiller kortvarigt valget; det må ikke fjerne et resultat på skærmen
            List.ItemsSource = rows;
            int at = keep == null ? 0 : rows.FindIndex(r => r.Item.Id == keep);
            if (at < 0) at = Math.Min(Math.Max(index, 0), rows.Count - 1); // slettet: vælg naboen
            List.SelectedIndex = rows.Count == 0 ? -1 : at;
            refreshing = false;
            if (rows.Count > 0) List.ScrollIntoView(rows[at]);
            emptyBox.Show(rows.Count == 0);
            empty.Text = Query.Text.Length > 0 ? "Ingen match på \"" + Query.Text + "\"."
                : TabFav.IsChecked == true ? "Ingen favoritter endnu. Gem en tekst, du ofte bruger, som favorit."
                : Showing == Filter.Commands ? "Ingen gemte kommandoer endnu. Højreklik på en kommando, og vælg Gem kommando."
                : Showing == Filter.Shared ? (!App.Shared.Configured ? "Vælg en fælles mappe i Indstillinger, som er synkroniseret fra SharePoint. Så kan du og dine kolleger dele kommandoer og tekster."
                    : App.Shared.Problem ?? "Der er ikke delt noget endnu. Markér noget i historikken, og tryk Ctrl + S.")
                : "Kopiér en tekst med Ctrl + C, så dukker den op her.";
            ShowSelected();
        }

        void ShowSelected()
        {
            var it = Selected;
            string id = it == null ? null : it.Id + it.Text.GetHashCode();
            if (id != shownId) { run++; offered = null; Result.Show(false); Result.Text = ""; }
            shownId = id;
            current = it == null ? new List<ToolAction>() : Tools.For(it.Kind, it.Text, it.Shell, App.Store.Cfg);
            if (it != null && Runner.Can(it.Kind, it.Shell)) current.Insert(0, new ToolAction { Key = 'K', Label = "Kør...", Launch = () => RunItem(it) });
            if (it != null && it.Kind == Kind.Command && it.Text.Trim().IndexOf('\n') >= 0) current.Add(new ToolAction { Key = 'S', Label = "Gem som fil", Launch = () => SaveFile(it) });
            if (it != null) current.Add(new ToolAction { Key = 'Q', Label = "Vis på mobil", Launch = () => ToPhone(it) });
            actions.Children.Clear();
            foreach (var a in current) AddButton(a);
            if (it != null && offered != null) OfferNote(it, offered);
            Note.Text = it == null ? "" : it.Note;
            Note.Show(Note.Text.Length > 0);
            OnSelected(it);
        }

        void AddButton(ToolAction a)
        {
            var b = new Button { Content = ActionLabel(a), Focusable = ActionsFocusable };
            b.Click += async delegate { await Run(a); };
            actions.Children.Add(b);
        }

        /// <summary>Tilbyd at gemme en fundet forklaring, men skriv aldrig oven i brugerens tekst uden at spørge.</summary>
        void OfferNote(ClipItem it, string note)
        {
            offered = note;
            if (it.Note == note.Trim() || current.Any(a => a.Key == 'G')) return;
            var save = new ToolAction { Key = 'G', Label = it.Note.Length > 0 ? "Erstat beskrivelsen" : "Gem som beskrivelse", Launch = () => { if (it.Shared == null) App.Store.SetNote(it, note); else PutShared(it.Shared, it.Title, it.Text, note, it.Shell); } };
            save.StaysOpen = true;
            current.Add(save); AddButton(save);
        }

        protected virtual bool ActionsFocusable { get { return true; } }
        protected virtual object ActionLabel(ToolAction a) { return a.Label; }
        protected abstract void OnSelected(ClipItem it);
        protected abstract void UseText(string text, bool secret);

        /// <summary>Rydder også udklipsholderen. Ellers kunne den nyeste tekst stadig indsættes bagefter.</summary>
        protected void ClearAll() { App.Store.ClearHistory(); App.EmptyClipboard(); }
        protected virtual void AfterLaunch() { }

        /// <summary>Teksten der skal bruges. Har en gemt tekst felter, spørges der først. Null betyder fortrudt.</summary>
        protected string Resolve(ClipItem it, Window owner, bool insert, out bool secret)
        {
            secret = it.Kind == Kind.Secret;
            if (!it.Kept || secret || Fields.In(it.Insert).Count == 0) return it.Insert;
            return Fields.Ask(it, owner, insert, out secret);
        }

        void SaveFile(ClipItem it)
        {
            string ext = Runner.Extension(it.Shell), n = string.Concat((string.IsNullOrEmpty(it.Title) ? "script" : it.Title).Split(Path.GetInvalidFileNameChars())).Trim();
            var d = new Microsoft.Win32.SaveFileDialog { Title = "Gem som fil", FileName = (n == "" ? "script" : n) + ext, DefaultExt = ext, Filter = "Script|*" + ext + "|Alle filer|*.*" };
            if ((DialogOwner != null ? d.ShowDialog(DialogOwner) : d.ShowDialog()) != true) return;
            try { Runner.Save(d.FileName, it.Text, it.Shell); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Tell("Filen kunne ikke gemmes. " + ex.Message, "Gem som fil"); }
        }

        void ToPhone(ClipItem it)
        {
            bool secret;
            string s = it.Insert;
            if (it.Kept && it.Kind != Kind.Secret && Fields.In(s).Count > 0) s = Fields.Ask(it, DialogOwner, true, out secret, "Fortsæt"); else secret = it.Kind == Kind.Secret;
            if (s != null) PhoneDialog.Show(App, DialogOwner, s, secret);
        }

        void RunItem(ClipItem it)
        {
            string s = it.Insert;
            if (it.Kept && Fields.In(s).Count > 0) { bool secret; s = Fields.Ask(it, DialogOwner, true, out secret, "Fortsæt"); }
            if (s != null) Runner.Ask(App, DialogOwner, it, s);
        }

        protected ToolAction ByKey(char c) { return current.FirstOrDefault(a => a.Key == c); }

        protected async Task Run(ToolAction a)
        {
            int mine = ++run;
            try
            {
                if (a.Transform != null) { UseText(a.Transform(), false); return; }
                if (a.Launch != null) { a.Launch(); if (!a.StaysOpen) AfterLaunch(); return; }
                ShowResult(a.Label + " kører...");
                if (a.Lookup != null)
                {
                    var it = Selected;
                    var found = await a.Lookup();
                    if (mine != run) return;
                    ShowResult(found.Display);
                    if (found.Note != null && it != null) OfferNote(it, found.Note);
                    return;
                }
                string r = await a.Query();
                if (mine == run) ShowResult(r); // ignorér svar, hvis brugeren er gået videre
            }
            catch (Exception ex) { if (mine == run) ShowResult(a.Label + " mislykkedes. " + ex.Message); }
        }
        protected void ShowResult(string s) { Result.Text = s; Result.Show(true); }

        // ---------- Højreklik ----------

        protected readonly ContextMenu Menu = new ContextMenu();
        protected abstract void AddUseItems(ClipItem it);
        protected abstract string Shortcut(string popup, string main);
        protected abstract Window DialogOwner { get; }
        protected virtual void ToCustomer(ClipItem it) { FactDialog.Ask(App, DialogOwner, "", null, it); }

        void SetupMenu()
        {
            List.ContextMenu = Menu;
            List.PreviewMouseRightButtonDown += (s, e) =>
            {
                var row = RowAt(e.OriginalSource);
                if (row != null) row.IsSelected = true;
            };
            List.ContextMenuOpening += (s, e) =>
            {
                bool keyboard = e.CursorLeft < 0;
                if (Selected == null || !keyboard && RowAt(e.OriginalSource) == null) { e.Handled = true; return; }
                BuildMenu(Selected);
            };
        }

        static ListBoxItem RowAt(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as ListBoxItem;
        }

        void BuildMenu(ClipItem it)
        {
            Menu.Items.Clear();
            AddUseItems(it);
            MenuLine();
            bool cmd = it.Kind == Kind.Command;
            if (it.Shared != null)
            {
                MenuAdd("Redigér for alle...", "", () => EditItem(it, null, DialogOwner));
                MenuAdd("Gem hos mig", Shortcut("Alt+F", ""), () => Star(it));
                AddTools(it, "Slet for alle...");
                return;
            }
            // Følsomt indhold åbnes ikke i et vindue, hvor det kan læses på skærmen.
            if (it.Kind != Kind.Secret)
                MenuAdd(it.Kept ? "Redigér..." : cmd ? "Gem kommando med navn og beskrivelse..." : "Gem med navn og beskrivelse...", "", () => EditItem(it, null, DialogOwner));
            if (cmd) MenuAdd(it.Saved ? "Fjern fra Kommandoer" : "Gem kommando", "", () => App.Store.ToggleSaved(it));
            MenuAdd(it.Favorite ? "Fjern favorit" : "Gør til favorit", Shortcut("Alt+F", ""), () => Star(it));
            if (it.Kind != Kind.Secret) MenuAdd("Gem til Fælles...", "Ctrl+S", () => ToShared(it));
            MenuAdd("Læg til kunde...", "Ctrl+D", () => ToCustomer(it));
            if (it.Kind != Kind.Secret) MenuAdd("Gem som note", "", () => { App.Notes.Add(it.Text); ShowResult("Gemt under Noter."); });
            AddTools(it, "Slet");
        }

        /// <summary>Gemmer rækken i den fælles mappe. Er der ikke valgt en endnu, vælges den først.</summary>
        protected bool ToShared(ClipItem it)
        {
            if (it.Kind == Kind.Secret) { Tell("Teksten ligner en adgangskode og kan ikke gemmes i Fælles.", "Fælles"); return false; }
            if (it.Shared != null) return false;
            if (!App.Shared.Configured)
            {
                Tell("Vælg først den fælles mappe. Den skal være synkroniseret fra SharePoint til denne pc.", "Fælles");
                App.OpenSettings();
                if (!App.Shared.Configured) return false;
            }
            return EditItem(it, null, DialogOwner, true);
        }

        void AddTools(ClipItem it, string delete)
        {
            if (current.Count > 0) MenuLine();
            foreach (var a in current) MenuAdd(a.Label, Shortcut("Alt+" + a.Key, ""), async () => await Run(a));
            MenuLine();
            MenuAdd(delete, Shortcut("Shift+Del", "Del"), () => Delete(it));
        }

        // Fælles ting og egne ting har samme taster, men ikke samme virkning.

        protected void Star(ClipItem it)
        {
            if (it.Shared == null) { App.Store.ToggleFavorite(it); return; }
            App.Store.SaveItem(null, it.Title, it.Text, it.Note, it.Shell == "" ? CmdRef.PlainText : it.Shell);
            ShowResult("Gemt hos dig under " + (it.Kind == Kind.Command ? "Kommandoer." : "Favoritter."));
        }

        protected void Delete(ClipItem it)
        {
            if (it.Shared == null) { App.Store.Remove(it); if (!it.Kept) App.Forget(it.Text); return; }
            if (!Confirm("Slet \"" + it.Preview + "\" for alle kolleger? Den kan hentes igen fra papirkurven i SharePoint.", "Slet for alle")) return;
            try { App.Shared.Remove(it.Shared); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Tell("Kunne ikke slette. " + ex.Message, "Slet for alle"); }
        }

        protected bool Confirm(string text, string title)
        {
            return Ask.Box(DialogOwner, text, title, MessageBoxButton.OKCancel, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        }
        void Tell(string text, string title)
        {
            Ask.Box(DialogOwner, text, title, MessageBoxButton.OK, MessageBoxResult.OK);
        }

        /// <summary>Gemmer i den fælles mappe og spørger, hvis en kollega har rettet det samme imens.</summary>
        protected bool PutShared(SharedItem old, string title, string text, string note, string shell)
        {
            try
            {
                if (App.Shared.Put(old, title, text, note, shell, false) == PutResult.Saved) return true;
                const string q = "En kollega har rettet den, mens du arbejdede.\n\nJa: Brug din udgave.\nNej: Gem din som en ny ved siden af.";
                var a = Ask.Box(DialogOwner, q, "Fælles", MessageBoxButton.YesNoCancel, MessageBoxResult.No);
                if (a == MessageBoxResult.Cancel) return false;
                if (a == MessageBoxResult.Yes) App.Shared.Put(old, title, text, note, shell, true);
                else App.Shared.Put(null, (title.Trim() == "" ? "Uden navn" : title.Trim()) + " (" + App.Store.Cfg.MyName + "s udgave)", text, note, shell, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.Serialization.SerializationException)
            {
                Tell("Kunne ikke gemme i den fælles mappe. " + ex.Message, "Fælles");
                return false;
            }
        }

        protected void MenuAdd(string text, string keys, Action act)
        {
            var m = new MenuItem { Header = text, InputGestureText = keys };
            // Vent til menuen er lukket, så et nyt vindue får fokus.
            m.Click += delegate { Win.Dispatcher.BeginInvoke(act, DispatcherPriority.Background); };
            Menu.Items.Add(m);
        }
        void MenuLine() { Menu.Items.Add(new Separator { Style = (Style)Application.Current.Resources["MenuLine"] }); }

        /// <summary>Er der markeret tekst i et felt, skal Ctrl+C kopiere den og ikke hele rækken.</summary>
        protected static bool TextSelected { get { var t = Keyboard.FocusedElement as TextBox; return t != null && t.SelectionLength > 0; } }

        /// <summary>Gem eller redigér. Uden ejer (fra popuppen) åbner vinduet ved musen.</summary>
        protected bool EditItem(ClipItem it, string startShell, Window owner, bool share = false)
        {
            bool common = share || it != null && it.Shared != null;
            var w = Ui.Load<Window>("Edit.xaml");
            Native.DarkFrame(w, false); w.Icon = App.WindowIcon;
            if (owner != null) w.Owner = owner;
            else { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Topmost = true; Native.PlaceAtCursor(w); }
            var name = w.Get<TextBox>("Name_"); var body = w.Get<TextBox>("Body"); var note = w.Get<TextBox>("Note"); var ok = w.Get<Button>("Ok");
            var fieldHint = w.Get<TextBlock>("FieldHint");
            var ideas = w.Get<WrapPanel>("Ideas"); var ideaRow = w.Get<DockPanel>("IdeaRow");
            string ideaKey = null;
            bool tooLong = false;
            Action<string> suggest = shellNow =>
            {
                // Følsom tekst må ikke foreslås som et synligt navn.
                var list = shellNow == CmdRef.PlainText && Detector.Detect(body.Text) != Kind.Text ? new List<string>() : Namer.Suggest(body.Text, shellNow);
                list.RemoveAll(x => x.Equals(name.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
                string k = string.Join("|", list);
                if (k == ideaKey) return;
                ideaKey = k;
                ideas.Children.Clear();
                foreach (string idea in list)
                {
                    string pickName = idea;
                    var b = new Button { Content = new TextBlock { Text = pickName }, Padding = new Thickness(9, 4, 9, 4), FontSize = 12 };
                    b.Click += delegate { name.Text = pickName; name.Focus(); name.CaretIndex = pickName.Length; };
                    ideas.Children.Add(b);
                }
                ideaRow.Show(list.Count > 0);
            };
            var fetch = w.Get<Button>("Fetch"); var info = w.Get<TextBlock>("Info");
            var types = new Dictionary<string, RadioButton> {
                { CmdRef.PlainText, w.Get<RadioButton>("TypeText") }, { CmdRef.Ps, w.Get<RadioButton>("TypePs") },
                { CmdRef.Cmd, w.Get<RadioButton>("TypeCmd") }, { CmdRef.Other, w.Get<RadioButton>("TypeOther") } };
            Func<string> shell = () => types.First(t => t.Value.IsChecked == true).Key;
            bool chosen = it != null; // når brugeren selv har valgt type, gætter vi ikke længere
            string start = it != null ? (it.Kind == Kind.Command ? it.Shell : CmdRef.PlainText) : startShell ?? CmdRef.PlainText;
            types[start].IsChecked = true;
            if (it != null) { name.Text = it.Title; body.Text = it.Text; note.Text = it.Note; }

            Action check = () =>
            {
                bool cmd = shell() != CmdRef.PlainText;
                ok.IsEnabled = !string.IsNullOrWhiteSpace(body.Text) && body.Text.Length <= Store.MaxChars;
                if (body.Text.Length > Store.MaxChars) { info.Text = "Teksten er for lang. Der kan gemmes op til " + Store.MaxChars.ToString("N0", new System.Globalization.CultureInfo("da-DK")) + " tegn."; info.Show(true); tooLong = true; }
                else if (tooLong) { info.Show(false); tooLong = false; }
                var f = Fields.In(body.Text);
                fieldHint.Text = f.Count == 0 ? "Skriv {bruger} eller {server=srv01}, så bliver du spurgt, når du bruger teksten." : "Spørger om: " + string.Join(", ", f.Select(x => x.Name));
                fetch.Show(cmd); fetch.IsEnabled = ok.IsEnabled;
                suggest(shell());
                body.FontFamily = (FontFamily)Application.Current.Resources[cmd ? "Mono" : "Ui"];
                w.Title = common ? (share ? "Gem til Fælles" : "Redigér for alle") : (it == null ? "Ny " : it.Kept ? "Redigér " : "Gem ") + (cmd ? "kommando" : "favorit");
            };
            name.TextChanged += delegate { suggest(shell()); };
            body.TextChanged += delegate
            {
                if (!chosen) { var s = CmdRef.ShellOf(body.Text); if (s != null) types[s].IsChecked = true; }
                check();
            };
            foreach (var t in types.Values) { t.Checked += delegate { check(); }; t.Click += delegate { chosen = true; }; }
            fetch.Click += async delegate
            {
                fetch.IsEnabled = false; info.Text = "Slår op..."; info.Show(true);
                try
                {
                    var r = await CmdRef.ExplainAsync(body.Text, shell());
                    if (r.Note == null) { info.Text = r.Display; return; }
                    // Behold det brugeren selv har skrevet.
                    if (!note.Text.Contains(r.Note)) note.Text = (note.Text.Trim() + Environment.NewLine + r.Note).Trim();
                    info.Show(false);
                }
                catch (Exception ex) { info.Text = "Opslaget mislykkedes. " + ex.Message; }
                finally { check(); }
            };
            Completer.Attach(w, body, shell);
            w.Get<Button>("Find").Click += delegate
            {
                var h = FindDialog.Ask(App, w, shell());
                if (h == null) return;
                chosen = true; types[h.Shell].IsChecked = true;
                // På en ny linje, hvis markøren står i slutningen af noget.
                string head = body.Text.Substring(0, body.CaretIndex);
                string gap = h.Ready && head.Trim() != "" && !head.EndsWith("\n") ? Environment.NewLine : "";
                int at = body.SelectionStart;
                body.SelectedText = gap + h.Text; body.CaretIndex = at + gap.Length + h.Text.Length;
                if (h.Ready && name.Text.Trim() == "" && head.Trim() == "") name.Text = h.Name;
                check(); body.Focus();
            };
            w.Get<Button>("FromFile").Click += delegate
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Hent script", Filter = "Scripts og tekst|*.ps1;*.psm1;*.cmd;*.bat;*.sh;*.txt|Alle filer|*.*" };
                if (d.ShowDialog(w) != true) return;
                try
                {
                    if (new FileInfo(d.FileName).Length > Store.MaxChars * 4) { info.Text = "Filen er for stor."; info.Show(true); return; }
                    string t = Runner.Read(d.FileName);
                    if (t.IndexOf('\0') >= 0) { info.Text = "Det er ikke en tekstfil."; info.Show(true); return; }
                    string ext = Path.GetExtension(d.FileName).ToLowerInvariant();
                    chosen = true;
                    types[ext == ".ps1" || ext == ".psm1" ? CmdRef.Ps : ext == ".cmd" || ext == ".bat" ? CmdRef.Cmd : ext == ".sh" ? CmdRef.Other : CmdRef.ShellOf(t) ?? CmdRef.PlainText].IsChecked = true;
                    body.Text = t; info.Show(false);
                    if (name.Text.Trim() == "") name.Text = Path.GetFileNameWithoutExtension(d.FileName);
                    check();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { info.Text = "Filen kunne ikke læses. " + ex.Message; info.Show(true); }
            };
            if (body.Text.Split('\n').Length > 12) { w.Width = 860; w.Height = Math.Min(820, SystemParameters.WorkArea.Height - 40); if (owner == null) Native.PlaceAtCursor(w); }
            check();
            if (common) ok.Content = share ? "Gem til Fælles" : "Gem for alle";
            ok.Click += delegate
            {
                if (common && SharedStore.MayContainPassword(body.Text + "\n" + note.Text) &&
                    MessageBox.Show(w, "Teksten ser ud til at indeholde en adgangskode, og alle med adgang til mappen vil kunne læse den.\n\nErstat den helst med et felt, fx {kode}. Vil du dele den alligevel?", "Adgangskode?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (common && !PutShared(share ? null : it.Shared, name.Text, body.Text, note.Text, shell())) return;
                w.DialogResult = true;
            };
            w.Loaded += delegate { w.Activate(); name.Focus(); };
            if (w.ShowDialog() != true) return false;
            if (common) { if (share) { Query.Text = ""; TabShared.IsChecked = true; } return true; }
            string type = shell();
            // En almindelig tekst må gerne stadig genkendes som fx IP eller mail.
            if (it == null) { Query.Text = ""; (type == CmdRef.PlainText ? TabFav : TabCmd).IsChecked = true; List.SelectedIndex = -1; }
            App.Store.SaveItem(it, name.Text, body.Text, note.Text, type);
            return true;
        }
    }

    /// <summary>Højre side med overskrift, beskrivelse, farvet indhold og knapper. Ens i hovedvinduet og i hurtigvisningen.</summary>
    public sealed class DetailPane
    {
        readonly TextBlock heading, meta, paintedText;
        readonly TextBox content;
        readonly Border paintedBox, tile;
        readonly System.Windows.Shapes.Path icon;
        readonly Button fav, edit, del, shareIt;
        readonly Grid detail;
        string painted;
        bool hasPaint;

        public DetailPane(Window Win)
        {
            heading = Win.Get<TextBlock>("Heading"); content = Win.Get<TextBox>("Content");
            paintedText = Win.Get<TextBlock>("Painted"); paintedBox = Win.Get<Border>("PaintedBox");
            // Den farvede visning kan ikke markeres; et klik skifter til et almindeligt tekstfelt.
            paintedBox.PreviewMouseLeftButtonUp += delegate { paintedBox.Show(false); content.Focus(); };
            content.LostKeyboardFocus += (s, e) => { if (hasPaint && !(e.NewFocus is MenuItem) && !(e.NewFocus is ContextMenu)) paintedBox.Show(true); };
            meta = Win.Get<TextBlock>("Meta"); icon = Win.Get<System.Windows.Shapes.Path>("Icon"); tile = Win.Get<Border>("Tile");
            fav = Win.Get<Button>("Fav"); edit = Win.Get<Button>("Edit"); del = Win.Get<Button>("Delete");
            detail = Win.Get<Grid>("Detail"); shareIt = Win.Get<Button>("ShareIt");
            // Kortet følger indholdet, men lader altid plads til det, der står over og under.
            SizeChangedEventHandler fit = delegate
            {
                double used = detail.Children.Cast<FrameworkElement>().Where(c => c != content && c != paintedBox && c.Visibility == Visibility.Visible).Sum(c => c.ActualHeight + c.Margin.Top + c.Margin.Bottom);
                content.MaxHeight = paintedBox.MaxHeight = Math.Max(96, detail.ActualHeight - used - 4);
            };
            detail.SizeChanged += fit;
            foreach (FrameworkElement c in detail.Children) if (c != content && c != paintedBox) c.SizeChanged += fit;
        }

        public void Show(ClipItem it)
        {
            detail.Visibility = it == null ? Visibility.Hidden : Visibility.Visible;
            if (it == null) return;
            heading.Text = !string.IsNullOrEmpty(it.Title) ? it.Title : it.Kind == Kind.Command ? ShellName(it.Shell) : Heading(it.Kind);
            string body = it.Kind == Kind.Secret
                ? "Indholdet ligner noget følsomt og vises derfor ikke. Du kan stadig kopiere det." + (it.Favorite ? "" : " Det glemmes efter 5 minutter.")
                : it.Text;
            icon.Data = Look.Icon(it.Kind, it.Shell); icon.Stroke = Look.Ink(it.Kind, it.Shell); tile.Background = Look.Tint(it.Kind, it.Shell);
            int lines = it.Text.Split('\n').Length;
            string size = it.Kind == Kind.Secret ? "" : lines > 1 ? ", " + lines + " linjer" : ", " + it.Text.Length + " tegn";
            meta.Text = (string.IsNullOrEmpty(it.Title) ? "" : (it.Kind == Kind.Command ? ShellName(it.Shell) : Heading(it.Kind)) + ", ") + (string.IsNullOrEmpty(it.Title) ? "Brugt " : "brugt ") + it.Used.ToLocalTime().ToString("d. MMM 'kl.' HH:mm", new System.Globalization.CultureInfo("da-DK")) + size;
            string key = it.Kind + it.Shell + it.Kept + body;
            if (painted != key)
            {
                painted = key;
                content.Text = body;
                content.FontFamily = (FontFamily)Application.Current.Resources[it.Kind == Kind.Text || it.Kind == Kind.Secret ? "Ui" : "Mono"];
                hasPaint = body.Length <= 8000 && (it.Kind == Kind.Command || it.Kind == Kind.Text && it.Kept && Fields.In(body).Count > 0);
                paintedBox.Show(hasPaint);
                paintedText.FontFamily = content.FontFamily;
                if (hasPaint) Look.Paint(paintedText, body, it.Kind == Kind.Command ? it.Shell : "", it.Kept);
            }
            if (it.Shared != null) meta.Text = (it.Shared.Conflict ? "Konfliktkopi. Ret den ene, og slet den anden. " : "") + it.Shared.History;
            fav.Content = it.Shared != null ? "Gem hos mig" : it.Favorite ? "Fjern favorit" : "Gør til favorit";
            del.Content = it.Shared != null ? "Slet for alle" : "Slet";
            edit.Content = it.Kept ? "Redigér" : "Gem kommando";
            edit.Show(it.Kept || it.Kind == Kind.Command);
            shareIt.Show(it.Shared == null && it.Kind != Kind.Secret);
        }

        static string ShellName(string s) { return s == CmdRef.Ps ? "PowerShell-kommando" : s == CmdRef.Cmd ? "CMD-kommando" : "Shell-kommando"; }

        static string Heading(Kind k)
        {
            switch (k)
            {
                case Kind.Ip: return "IP-adresse"; case Kind.Mac: return "MAC-adresse"; case Kind.Url: return "Weblink";
                case Kind.Email: return "Mailadresse"; case Kind.Domain: return "Domæne"; case Kind.Host: return "Computernavn";
                case Kind.Path: return "Sti"; case Kind.Guid: return "GUID"; case Kind.Secret: return "Skjult indhold";
                default: return "Tekst";
            }
        }
    }

    public sealed class PopupView : ClipView
    {
        IntPtr target;
        bool closing;
        readonly StackPanel footer;
        readonly DetailPane pane;
        readonly DispatcherTimer flash = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        readonly PopupCustomers customers;
        readonly PopupNotes notes;
        readonly PopupEditor editor;

        public PopupView(App app) : base(app, "Popup.xaml")
        {
            footer = Win.Get<StackPanel>("Footer"); pane = new DetailPane(Win);
            Native.DarkFrame(Win, true);
            Win.Get<Button>("PictureAdd").Content = WithKey("Læg til kunde", "Ctrl B");
            Win.Get<Button>("PictureAdd").Click += delegate { AddPicture(); };
            Win.Get<Button>("PictureClear").Click += delegate
            {
                if (App.EmptyClipboard()) { Win.Get<Image>("ClipThumb").Source = null; Win.Get<Border>("PictureBar").Show(false); }
                else Win.Get<TextBlock>("ClipAbout").Text = "Et andet program bruger udklipsholderen. Prøv igen.";
            };
            editor = new PopupEditor(this);
            customers = new PopupCustomers(this, app); notes = new PopupNotes(this, app);
            Win.Get<Button>("Insert").Click += delegate { if (Selected != null) Use(Selected, true); };
            Win.Get<Button>("Copy").Click += delegate { if (Selected != null) Use(Selected, false); };
            Win.Get<Button>("Fav").Click += delegate { if (Selected != null) Star(Selected); };
            Win.Get<Button>("ShareIt").Click += delegate { var it = Selected; if (it != null) Dialog(() => ToShared(it)); };
            Win.Get<Button>("Edit").Click += delegate { var it = Selected; if (it != null) Dialog(() => EditItem(it, null, null)); };
            Win.Get<Button>("Delete").Click += delegate { if (Selected != null) Delete(Selected); };
            Win.Get<Button>("NewCmd").Content = WithKey("Ny kommando", "Ctrl K"); Win.Get<Button>("NoteNew").Content = WithKey("Ny note", "Ctrl N");
            Win.Get<Button>("NewCmd").Click += delegate { NewItem(CmdRef.Ps); };
            Win.Get<Button>("NewFav").Click += delegate { NewItem(null); };
            clear = Win.Get<Button>("Clear"); clear.Click += delegate { ClearStep(); };
            sure.Tick += delegate { Unsure(); };
            Win.IsVisibleChanged += delegate { Unsure(); };
            TabAll.Checked += delegate { clear.Show(true); }; TabAll.Unchecked += delegate { Unsure(); clear.Show(false); };
            Win.Get<Button>("NewCode").Content = WithKey("Ny kode", "Ctrl G"); Win.Get<Button>("NewCode").Click += delegate { NewCode(); };
            Win.Get<Button>("NoteNew").Click += delegate { notes.New(); };
            flash.Tick += delegate { flash.Stop(); if (Win.IsVisible && !editor.Active) Refresh(false); };
            Win.Deactivated += delegate { if (!AnyMenu) Hide(); };
            customers.Menu.Closed += delegate { if (!Win.IsActive) Hide(); else Query.Focus(); };
            Menu.Closed += delegate { if (!Win.IsActive) Hide(); else Query.Focus(); };
            // Skriver man, mens en række eller et resultat har fokus, går teksten i søgefeltet.
            Win.PreviewTextInput += (s, e) =>
            {
                if (Query.IsKeyboardFocused || editor.Active || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
                e.Handled = true;
                Query.Text += e.Text; Query.CaretIndex = Query.Text.Length; Query.Focus();
            };
            Win.PreviewKeyDown += OnKey;
            TabShared.Checked += delegate { App.Shared.Scan(); };
            Win.Get<StackPanel>("EmptyBox").MouseLeftButtonUp += delegate { if (NeedsFolder) ChooseFolder(); };
            List.MouseDoubleClick += delegate { if (Selected != null && !JustCrossed) Use(Selected, true); };
            Win.Closing += (s, e) => { if (!App.Exiting) { e.Cancel = true; Hide(); } };
        }

        bool NeedsFolder { get { return Showing == Filter.Shared && !App.Shared.Configured; } }
        void ChooseFolder() { Hide(); App.OpenSettings(); }

        bool AnyMenu { get { return Menu.IsOpen || customers.Menu.IsOpen || customers.Cards.MenuOpen; } }

        static StackPanel WithKey(string text, string key)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(Look.Key(key));
            return p;
        }

        /// <summary>Kort besked i bunden, uden at lukke.</summary>
        void Flash(string s) { Win.Get<Border>("PictureBar").Show(Pictures.OnClipboard()); Look.KeyHints(footer, "OK", s); flash.Stop(); flash.Start(); }

        Button clear;
        readonly DispatcherTimer sure = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        /// <summary>Første tryk spørger på selve knappen, og det næste rydder. Et vindue ville lukke hurtigvisningen.</summary>
        void ClearStep()
        {
            if (!sure.IsEnabled)
            {
                clear.Content = "Klik igen for at rydde"; clear.Foreground = (Brush)Application.Current.Resources["Amber"]; sure.Start();
                return;
            }
            Unsure(); ClearAll(); Flash("Historikken er ryddet. Det gemte er her stadig");
        }
        void Unsure() { sure.Stop(); clear.Content = "Ryd alt historik"; clear.ClearValue(Control.ForegroundProperty); }

        /// <summary>Et vindue oven på lukker hurtigvisningen. Blev der gemt noget, åbnes den igen på samme fane, så man ser det.</summary>
        void Dialog(Func<bool> ask)
        {
            IntPtr to = target;
            bool saved = ask();
            Hide();
            target = to;
            if (saved) Open(null); else Native.SetForegroundWindow(to);
        }
        void NewItem(string shell) { Dialog(() => EditItem(null, shell, null, Showing == Filter.Shared && App.Shared.Configured)); }

        void NewCode()
        {
            string code = null;
            Dialog(() => { code = CodeDialog.Ask(App, null, "Indsæt", true); return false; });
            if (code != null) UseText(code, true);
        }

        enum Side { Clip, Customer, Note }
        void Show(Side side, bool any)
        {
            Win.Get<Grid>("ClipDetail").Show(side == Side.Clip);
            Win.Get<Grid>("SidePane").Show(side != Side.Clip && any);
            bool c = side == Side.Customer;
            foreach (string n in new[] { "CustHead", "CustScroll", "CustButtons" }) Win.Get<FrameworkElement>(n).Show(c);
            foreach (string n in new[] { "NoteMeta", "NoteButtons" }) Win.Get<FrameworkElement>(n).Show(!c);
            var box = Win.Get<TextBox>("NoteEdit");
            box.MaxHeight = c ? 130 : double.PositiveInfinity;
            Win.Get<RowDefinition>("EditRow").Height = c ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            Win.Get<RowDefinition>("BodyRow").Height = c ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            if (!c) { Win.Get<TextBlock>("CustNoteHint").Show(false); Win.Get<CheckBox>("CustNoteWord").Show(false); }
            Win.Get<Button>("NewCmd").Show(side == Side.Clip); Win.Get<Button>("NewFav").Show(side == Side.Clip); Win.Get<Button>("NewCode").Show(side == Side.Clip);
            Win.Get<Button>("CustNew").Show(c); Win.Get<Button>("NoteNew").Show(side == Side.Note);
        }

        public void Toggle()
        {
            if (Win.IsVisible) { Hide(); return; }
            target = Native.GetForegroundWindow();
            Open(TabAll);
        }

        /// <param name="tab">Fanen der vises, eller null for den samme som sidst.</param>
        void Open(RadioButton tab)
        {
            if (tab != null) tab.IsChecked = true;
            Query.Text = "";
            Refresh(true);
            bool picture = Pictures.OnClipboard();
            Win.Get<Border>("PictureBar").Show(picture);
            Win.Get<Border>("ClipBox").Show(false); Win.Get<TextBlock>("ClipAbout").Text = "";
            Win.Width = Math.Min(980, SystemParameters.WorkArea.Width - 16); Win.Height = Math.Min(640, SystemParameters.WorkArea.Height - 16);
            Native.PlaceAtCursor(Win);
            Win.Show(); Win.Activate();
            Look.Open((FrameworkElement)Win.Content);
            Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(Win).Handle);
            Query.Focus(); Keyboard.Focus(Query);
            if (picture) Win.Dispatcher.BeginInvoke(new Action(ShowClipPicture), DispatcherPriority.Background); // efter at vinduet er fremme
        }

        void ShowClipPicture()
        {
            if (!Win.IsVisible) return;
            string about;
            var small = Pictures.ClipboardThumb(480, out about);
            var im = Win.Get<Image>("ClipThumb");
            im.Source = small;
            im.ToolTip = small == null ? null : new Image { Source = small, Stretch = Stretch.None };
            Win.Get<Border>("ClipBox").Show(small != null);
            Win.Get<TextBlock>("ClipAbout").Text = small == null ? "Billedet kan ikke læses" : about;
        }

        protected override Window DialogOwner { get { return null; } }
        protected override string Shortcut(string popup, string main) { return popup; }
        protected override void AddUseItems(ClipItem it)
        {
            MenuAdd("Indsæt", "Enter", () => Use(it, true));
            MenuAdd("Kopiér", "Ctrl+C", () => Use(it, false));
            MenuAdd("Skriv som tastetryk...", "Ctrl+T", () => TypeOut(it));
        }

        protected override void ToCustomer(ClipItem it)
        {
            base.ToCustomer(it);
            Hide(); Native.SetForegroundWindow(target);
        }

        void AddPicture()
        {
            byte[] b = Pictures.FromClipboard();
            if (b == null) { Win.Get<TextBlock>("ClipAbout").Text = "Billedet kan ikke læses"; return; }
            FactDialog.Ask(App, null, customers.OpenName, null, null, b, "Skærmbillede");
            Hide(); Native.SetForegroundWindow(target);
        }

        void TypeOut(ClipItem it)
        {
            bool secret;
            string s = Resolve(it, null, true, out secret);
            Hide();
            Native.SetForegroundWindow(target);
            if (s != null) Typer.Start(App, s, secret);
        }

        void Hide() { if (closing || !Win.IsVisible) return; closing = true; flash.Stop(); customers.Cards.HideAll(); Win.Hide(); closing = false; }

        protected override bool ActionsFocusable { get { return false; } }
        protected override object ActionLabel(ToolAction a)
        {
            return WithKey(a.Label, "Alt " + a.Key);
        }

        protected override void OnSelected(ClipItem it)
        {
            bool cust = customers.Showing(), note = notes.Showing();
            if (!cust && !note) editor.Close();
            List.Show(!cust && !note);
            if (cust || note) return;
            Show(Side.Clip, true);
            pane.Show(it);
            if (App.Paused) Look.KeyHints(footer, "Pause", "Nye kopieringer gemmes ikke. Fortsæt fra ikonet ved uret.");
            else if (NeedsFolder) Look.KeyHints(footer, "Enter", "Vælg fælles mappe", "Esc", "Luk", "Tab", "Skift visning");
            else if (it == null) Look.KeyHints(footer, "Esc", "Luk", "Tab", "Skift visning");
            else if (it.Shared == null && it.Kind != Kind.Secret) Look.KeyHints(footer, "Enter", "Indsæt", "Ctrl C", "Kopiér", "Alt F", it.Favorite ? "Fjern favorit" : "Favorit", "Ctrl S", "Fælles", "Ctrl D", "Kunde", "Shift Del", "Slet", "Tab", "Skift");
            else Look.KeyHints(footer, "Enter", "Indsæt", "Ctrl C", "Kopiér", "Alt F", it.Shared != null ? "Gem hos mig" : it.Favorite ? "Fjern favorit" : "Favorit", "Shift Del", "Slet", "Ctrl D", "Kunde", "Tab", "Skift");
        }

        protected override void UseText(string text, bool secret) { Insert(() => App.Copy(text, secret)); }

        /// <summary>Lukker popuppen, kopierer og indsætter i det program, brugeren kom fra.</summary>
        async void Insert(Func<bool> copy)
        {
            IntPtr to = target;
            Hide();
            if (!copy()) return;
            if (to == IntPtr.Zero) return;
            Native.SetForegroundWindow(to);
            for (int i = 0; i < 60 && (i < 4 || Native.ModifiersDown()); i++) await Task.Delay(20);
            // Indsæt kun hvis det rigtige vindue faktisk fik fokus; ellers ligger teksten klar til Ctrl+V.
            if (Native.GetForegroundWindow() == to && !Native.ModifiersDown()) Native.SendCtrlV();
        }
        protected override void AfterLaunch() { Hide(); }

        void Use(ClipItem it, bool insert)
        {
            bool secret;
            string s = Resolve(it, null, insert, out secret);
            if (s == null) { Hide(); Native.SetForegroundWindow(target); return; }
            if (insert) UseText(s, secret);
            else { App.Copy(s, secret); Hide(); Native.SetForegroundWindow(target); }
        }

        void Move(int by)
        {
            if (List.Items.Count == 0) return;
            List.SelectedIndex = Math.Max(0, Math.Min(List.Items.Count - 1, List.SelectedIndex + by));
            List.ScrollIntoView(List.SelectedItem);
        }

        async void OnKey(object s, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var it = customers.Active || notes.Active ? null : Selected;
            if (AnyMenu) return;
            if (editor.Active)
            {
                e.Handled = editor.OnKey(key, mods); return;
            }
            if (customers.Active && customers.OnKey(key, mods, TextSelected) || notes.Active && notes.OnKey(key, mods, TextSelected)) { e.Handled = true; return; }
            if (key == Key.C && mods == ModifierKeys.Control && (TextSelected || it == null)) return;
            e.Handled = true;
            if (key == Key.Escape) Hide();
            else if (key == Key.Down) Move(1);
            else if (key == Key.Up) Move(-1);
            else if (key == Key.PageDown) Move(8);
            else if (key == Key.PageUp) Move(-8);
            else if (key == Key.Tab) (notes.Active ? TabAll : customers.Active ? notes.Tab : Showing == Filter.All ? TabFav : Showing == Filter.Favorites ? TabCmd : Showing == Filter.Commands ? TabShared : customers.Tab).IsChecked = true;
            else if ((key == Key.Enter || key == Key.C) && it != null && mods == ModifierKeys.Control) Use(it, false);
            else if (key == Key.Enter && it != null) Use(it, true);
            else if (key == Key.Enter && NeedsFolder && !customers.Active && !notes.Active) ChooseFolder();
            else if (key == Key.S && mods == ModifierKeys.Control) { if (it != null) Dialog(() => ToShared(it)); }
            else if (key == Key.B && mods == ModifierKeys.Control) AddPicture();
            else if (key == Key.K && mods == ModifierKeys.Control) NewItem(CmdRef.Ps);
            else if (key == Key.G && mods == ModifierKeys.Control) NewCode();
            else if (key == Key.N && mods == ModifierKeys.Control) { if (notes.Active) notes.New(); else notes.Tab.IsChecked = true; }
            else if (key == Key.D && mods == ModifierKeys.Control) { if (it != null) ToCustomer(it); }
            else if (key == Key.T && mods == ModifierKeys.Control) { if (it != null) TypeOut(it); }
            else if (key == Key.Delete && mods == (ModifierKeys.Control | ModifierKeys.Shift)) { if (Showing == Filter.All) ClearStep(); }
            else if (key == Key.Delete && mods == ModifierKeys.Shift) { if (it != null) Delete(it); }
            else if (mods == ModifierKeys.Alt && key == Key.F) { if (it != null) Star(it); }
            else if (mods == ModifierKeys.Alt && key >= Key.A && key <= Key.Z && !customers.Active && !notes.Active)
            {
                var a = ByKey((char)('A' + (key - Key.A)));
                if (a != null) await Run(a);
            }
            else e.Handled = false;
        }

        // ---------- Notefeltet ----------

        /// <summary>Viser en hel note under listen og lader den rette på stedet. Teksten gemmes, mens der skrives.</summary>
        sealed class PopupEditor
        {
            readonly PopupView view;
            readonly TextBox box, head;
            Action save;
            object shown;
            bool loading;

            public PopupEditor(PopupView view)
            {
                this.view = view;
                box = view.Win.Get<TextBox>("NoteEdit"); head = view.Win.Get<TextBox>("NoteHead");
                foreach (var t in new[] { box, head })
                {
                    t.TextChanged += delegate { view.Win.Get<TextBlock>("NoteHeadHint").Show(head.Text == ""); if (!loading && save != null) save(); };
                    t.GotKeyboardFocus += delegate { Look.KeyHints(view.footer, "Ctrl S", "Gem", "Esc", "Tilbage. Teksten gemmes også, mens du skriver"); Buttons(true); };
                    t.LostKeyboardFocus += delegate { if (view.Win.IsVisible) view.Win.Dispatcher.BeginInvoke(new Action(() => { if (Active || !view.Win.IsVisible) return; Buttons(false); view.Refresh(false); })); };
                }
            }
            void Buttons(bool editing) { view.Win.Get<Button>("NoteSave").Show(editing); view.Win.Get<Button>("NoteInsert").Show(!editing); }
            /// <summary>Der skrives i noten lige nu. Så må listen ikke bygges om.</summary>
            public bool Active { get { return box.IsKeyboardFocused || head.IsKeyboardFocused; } }
            public object Shown { get { return shown; } }
            public string Text { get { return box.Text; } }
            public string Heading { get { return head.Text; } }

            /// <param name="heading">Null når noten ikke har en overskrift, som på en kunde.</param>
            public void Open(object note, string heading, string text, Action save)
            {
                this.save = save;
                view.Win.Get<Grid>("NoteHeadBox").Show(heading != null);
                bool same = shown == note;
                Fill(head, heading ?? "", same); Fill(box, text, same);
                shown = note;
            }
            void Fill(TextBox t, string text, bool same)
            {
                if (same && t.Text == text) return;
                int at = t.CaretIndex;
                loading = true; t.Text = text; loading = false;
                if (same) t.CaretIndex = Math.Min(at, text.Length);
                else { t.IsUndoEnabled = false; t.IsUndoEnabled = true; t.ScrollToHome(); } // Ctrl+Z må ikke hente en anden note
            }
            public void Close() { save = null; shown = null; }
            public void Focus() { box.Focus(); box.CaretIndex = box.Text.Length; box.ScrollToEnd(); }
            public void FocusHeading() { head.Focus(); }

            /// <summary>Sand, hvis tasten er brugt. Alle andre taster hører til teksten.</summary>
            public bool OnKey(Key key, ModifierKeys mods)
            {
                if (key == Key.S && mods == ModifierKeys.Control) view.SaveNote();
                else if (key == Key.Escape || key == Key.E && mods == ModifierKeys.Control) view.Query.Focus();
                else if (head.IsKeyboardFocused && (key == Key.Enter || key == Key.Down || key == Key.Tab)) Focus();
                else if (key == Key.Tab && mods == ModifierKeys.Shift && head.IsVisible) head.Focus();
                else if (key == Key.Tab) view.Query.Focus();
                else return false;
                return true;
            }
        }

        /// <summary>Knappen Gem og Ctrl + S, både for noter og for noten på en kunde.</summary>
        void SaveNote()
        {
            var n = editor.Shown as Note;
            if (n != null && n.Empty) { Flash("Skriv en overskrift eller noget tekst først"); return; }
            bool ok = n != null ? App.SaveNotes() : App.SaveCustomers();
            Query.Focus();
            // Listen bygges om, når feltet slipper fokus. Beskeden skal vises bagefter.
            if (ok) Win.Dispatcher.BeginInvoke(new Action(() => { if (Win.IsVisible) Flash("Note gemt"); }), DispatcherPriority.Background);
        }

        // ---------- Fanen Noter ----------

        /// <summary>Hurtige noter: skriv i søgefeltet, og tryk Enter for at gemme. Enter på en note indsætter den.</summary>
        sealed class PopupNotes
        {
            readonly PopupView view;
            readonly App app;
            readonly ListBox list;
            string last;
            bool filling;
            public readonly RadioButton Tab;

            public PopupNotes(PopupView view, App app)
            {
                this.view = view; this.app = app;
                list = view.Win.Get<ListBox>("NoteList"); Tab = view.Win.Get<RadioButton>("TabNote");
                Tab.Checked += delegate { last = null; view.editor.Close(); view.Refresh(true); };
                app.Notes.Replaced += delegate { if (Active && view.Win.IsVisible) Fill(); }; // fra en anden pc
                list.SelectionChanged += delegate { ShowSelected(); };
                list.MouseDoubleClick += delegate { Enter(Selected); };
                Func<Note> now = () => view.editor.Shown as Note;
                view.Win.Get<Button>("NoteSave").Click += delegate { view.SaveNote(); };
                view.Win.Get<Button>("NoteInsert").Click += delegate { if (now() != null) view.UseText(now().Body, false); };
                view.Win.Get<Button>("NoteCopy").Click += delegate { if (now() != null) view.Flash(app.Copy(now().Body, false) ? "Note kopieret" : "Kunne ikke kopiere. Prøv igen."); };
                view.Win.Get<Button>("NotePhone").Click += delegate { var n = now(); if (n != null) view.Dialog(() => { PhoneDialog.Show(app, null, n.Body, false); return false; }); };
                view.Win.Get<Button>("NoteOpen").Click += delegate { var n = now(); if (n != null) { app.OpenNote(n); view.Hide(); } };
                view.Win.Get<Button>("NoteDelete").Click += delegate
                {
                    var n = now();
                    if (n != null) view.Dialog(() => { if (!n.Empty && !view.Confirm("Slet noten \"" + n.Title + "\"? Det kan ikke fortrydes.", "Slet note")) return false; view.editor.Close(); app.Notes.Remove(n); return true; });
                };
            }

            public bool Active { get { return Tab.IsChecked == true; } }
            NoteRow Selected { get { return list.SelectedItem as NoteRow; } }

            public bool Showing()
            {
                list.Show(Active);
                view.Win.Get<TextBlock>("Hint").Text = Active ? "Søg eller skriv note" : "Søg";
                if (Active) Fill();
                return Active;
            }

            void Fill()
            {
                if (view.editor.Active) return;
                var was = view.editor.Shown as Note;
                if (was != null && was.Empty) { app.Notes.Remove(was); was = null; } // tømt i feltet
                string q = view.Query.Text.Trim();
                int keep = q == last ? list.SelectedIndex : 0;
                var rows = app.Notes.Search(q).Where(n => !n.Empty).Select(n => new NoteRow(n)).ToList();
                if (q != "") rows.Add(NoteRow.New(q));
                if (q == last && was != null) { int at = rows.FindIndex(r => r.Item == was); if (at >= 0) keep = at; }
                last = q;
                filling = true;
                list.ItemsSource = rows;
                list.SelectedIndex = rows.Count == 0 ? -1 : Math.Max(0, Math.Min(rows.Count - 1, keep));
                filling = false;
                if (rows.Count > 0) list.ScrollIntoView(list.SelectedItem);
                view.Win.Get<StackPanel>("EmptyBox").Show(rows.Count == 0);
                view.Win.Get<TextBlock>("Empty").Text = "Skriv en note øverst, og tryk Enter for at gemme den.";
                ShowSelected();
            }

            void ShowSelected()
            {
                if (!Active || filling) return;
                var r = Selected;
                if (r == null || r.Item == null) { view.editor.Close(); view.Show(Side.Note, false); }
                else Edit(r.Item);
                if (r == null) Look.KeyHints(view.footer, "Esc", "Luk", "Tab", "Skift visning");
                else if (r.Item == null) Look.KeyHints(view.footer, "Enter", "Gem note", "Esc", "Luk", "Tab", "Skift visning");
                else if (view.Query.Text.Trim() != "") Look.KeyHints(view.footer, "Enter", "Indsæt", "Ctrl C", "Kopiér", "Ctrl E", "Ret", "Ctrl Enter", "Gem som ny note");
                else Look.KeyHints(view.footer, "Enter", "Indsæt", "Ctrl C", "Kopiér", "Ctrl E", "Ret", "Ctrl O", "Åbn i hovedvinduet", "Tab", "Skift");
            }

            void Edit(Note n)
            {
                view.Show(Side.Note, true);
                view.editor.Open(n, n.Heading, n.Text, () => app.Notes.Set(n, view.editor.Heading, view.editor.Text));
                view.Win.Get<TextBlock>("NoteMeta").Text = "Oprettet " + n.Created.ToLocalTime().ToString("d. MMMM yyyy", new System.Globalization.CultureInfo("da-DK")) + ". Gemmes automatisk.";
            }

            /// <summary>En ny, tom note, klar til at skrive i. Forbliver den tom, forsvinder den igen.</summary>
            public void New()
            {
                if (view.editor.Active) view.Query.Focus();
                view.Query.Text = "";
                filling = true; list.SelectedIndex = -1; filling = false;
                view.Win.Get<StackPanel>("EmptyBox").Show(false);
                Edit(app.Notes.Add(""));
                view.editor.FocusHeading();
            }

            void Enter(NoteRow r)
            {
                if (r == null) return;
                if (r.Item == null) Save(); else view.UseText(r.Item.Body, false);
            }
            void Save()
            {
                string q = view.Query.Text.Trim();
                if (q == "") return;
                app.Notes.Add(q);
                view.Query.Text = ""; // viser listen igen med den nye note øverst
            }

            public bool OnKey(Key key, ModifierKeys mods, bool textSelected)
            {
                var r = Selected;
                if (key == Key.Down || key == Key.Up || key == Key.PageDown || key == Key.PageUp)
                {
                    if (r == null) return true;
                    list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (key == Key.Down ? 1 : key == Key.Up ? -1 : key == Key.PageDown ? 8 : -8)));
                    list.ScrollIntoView(list.SelectedItem);
                }
                else if (key == Key.Enter) { if (mods == ModifierKeys.Control) Save(); else Enter(r); }
                else if (key == Key.C && mods == ModifierKeys.Control && r != null && r.Item != null && !textSelected) { app.Copy(r.Item.Body, false); view.Hide(); Native.SetForegroundWindow(view.target); }
                else if (key == Key.E && mods == ModifierKeys.Control) { if (r != null && r.Item != null) view.editor.Focus(); }
                // Åbn først, og skjul bagefter. Ellers giver Windows fokus til et andet program.
                else if (key == Key.O && mods == ModifierKeys.Control) { if (r != null && r.Item != null) { app.OpenNote(r.Item); view.Hide(); } }
                else return false;
                return true;
            }
        }

        // ---------- Fanen Kundenoter ----------

        /// <summary>Kunderne i popuppen: vælg en kunde, og indsæt en af oplysningerne.</summary>
        sealed class PopupCustomers
        {
            readonly PopupView view;
            readonly App app;
            readonly ListBox list;
            readonly TextBox query;
            Customer open, on;
            bool loading;
            readonly TextBox note; readonly CheckBox noteWord;
            public readonly FactCards Cards;
            string context;
            public readonly RadioButton Tab;
            public readonly ContextMenu Menu = new ContextMenu();

            public PopupCustomers(PopupView view, App app)
            {
                this.view = view; this.app = app;
                list = view.Win.Get<ListBox>("CustList"); query = view.Query; Tab = view.Win.Get<RadioButton>("TabCust");
                note = view.Win.Get<TextBox>("NoteEdit"); noteWord = view.Win.Get<CheckBox>("CustNoteWord");
                Cards = new FactCards(app, view.Win.Get<StackPanel>("CustBody"), () => null, view.Flash, (c, f) => Ask(c.Name, f), false);
                Cards.MenuClosed += delegate { if (!view.Win.IsActive) view.Hide(); };
                note.TextChanged += delegate { NoteTools(); };
                RoutedEventHandler word = delegate { if (!loading && Active && on != null) { app.Customers.SetNote(on, on.Note ?? "", noteWord.IsChecked == true); view.Win.Get<Button>("CustCopy").IsEnabled = CustomerPanel.CanCopy(on); } };
                noteWord.Checked += word; noteWord.Unchecked += word;
                view.Win.Get<Button>("CustNew").Click += delegate { Ask("", null); };
                view.Win.Get<Button>("CustAdd").Click += delegate { if (on != null) Ask(on.Name, null); };
                view.Win.Get<Button>("CustCopy").Click += delegate { if (on != null) CopyAll(on); };
                view.Win.Get<Button>("CustDone").Click += delegate { if (on != null) app.Customers.ToggleDone(on); };
                Tab.Checked += delegate { open = null; context = null; view.Refresh(true); };
                app.Customers.Changed += delegate { if (Active && view.Win.IsVisible) Fill(); };
                view.Win.Get<Button>("CustBack").Click += delegate { Open(null); };
                list.SelectionChanged += delegate { ShowSelected(); };
                list.MouseDoubleClick += delegate { var r = Selected; if (r == null) return; if (r.Fact != null) Use(r.Fact, true); else view.Win.Dispatcher.BeginInvoke(new Action(() => Open(r.Customer))); };
                list.PreviewMouseRightButtonDown += (s, e) => { var r = At(e.OriginalSource); if (r != null) list.SelectedItem = r; };
                list.MouseRightButtonUp += (s, e) => { var r = At(e.OriginalSource); if (r != null) { e.Handled = true; ShowMenu(r); } };
            }

            public bool Active { get { return Tab.IsChecked == true; } }
            public string OpenName { get { return Active && on != null ? on.Name : ""; } }
            CustomerRow Selected { get { return list.SelectedItem as CustomerRow; } }

            static CustomerRow At(object source)
            {
                var d = source as DependencyObject;
                while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
                return d == null ? null : ((ListBoxItem)d).DataContext as CustomerRow;
            }

            /// <summary>Viser eller skjuler kundernes liste. Sand, hvis den vises.</summary>
            public bool Showing()
            {
                view.Win.Get<DockPanel>("CustArea").Show(Active);
                if (Active) Fill();
                return Active;
            }

            void Open(Customer c)
            {
                string back = open == null ? null : open.Id;
                open = c;
                if (query.Text != "") query.Text = ""; else Fill(); // et tomt søgefelt fylder selv listen
                if (c == null && back != null) list.SelectedIndex = Math.Max(0, list.Items.Cast<CustomerRow>().ToList().FindIndex(r => r.Fact == null && r.Customer.Id == back));
                query.Focus();
            }

            void Fill()
            {
                if (open != null && !app.Customers.All.Contains(open)) open = null;
                if (view.editor.Active) return;
                string q = query.Text.Trim(), now = (open == null ? "" : open.Id) + "|" + q;
                int keep = now == context ? list.SelectedIndex : 0;
                context = now;
                var rows = open != null ? CustomerStore.FactsOf(open, q).Select(f => new CustomerRow(open, f, false)).ToList()
                    : app.Customers.ByName(q).Select(c => new CustomerRow(c)).ToList();
                if (open == null && q != "") rows.AddRange(app.Customers.FindFacts(q).Select(p => new CustomerRow(p.Key, p.Value, true)));
                list.ItemsSource = rows;
                list.SelectedIndex = rows.Count == 0 ? -1 : Math.Max(0, Math.Min(rows.Count - 1, keep));
                if (rows.Count > 0) list.ScrollIntoView(list.SelectedItem);
                view.Win.Get<DockPanel>("CustCrumb").Show(open != null);
                view.Win.Get<TextBlock>("CustTitle").Text = open == null ? "" : open.Name;
                view.Win.Get<StackPanel>("EmptyBox").Show(rows.Count == 0);
                view.Win.Get<TextBlock>("Empty").Text = q != "" ? "Ingen match på \"" + q + "\"."
                    : open != null ? "Der er ikke gemt noget på kunden endnu."
                    : "Ingen kunder endnu. Vælg en linje i historikken, og tryk Ctrl + D for at lægge den til en kunde.";
                ShowSelected();
            }

            void ShowSelected()
            {
                if (!Active) return;
                var r = Selected;
                ShowCustomer(r != null ? r.Customer : open);
                string esc = open != null ? "Tilbage" : "Luk";
                if (r == null) Look.KeyHints(view.footer, "Esc", esc, "Tab", "Skift visning");
                else if (r.Fact == null) Look.KeyHints(view.footer, "Enter", "Åbn", "Ctrl C", "Kopiér alt til Word", "Ctrl E", "Skriv note", "Esc", esc, "Tab", "Skift visning");
                else if (r.IsNote || r.Fact.Image != null) Look.KeyHints(view.footer, "Enter", "Indsæt", "Ctrl C", "Kopiér", "Ctrl E", r.IsNote ? "Ret" : "Note", "Esc", esc, "Tab", "Skift visning");
                else Look.KeyHints(view.footer, "Enter", "Indsæt", "Ctrl C", "Kopiér", "Ctrl T", "Skriv som tastetryk", "Ctrl E", "Note", "Esc", esc, "Tab", "Skift");
            }

            /// <summary>Højre side: noten og alle kundens oplysninger.</summary>
            void ShowCustomer(Customer c)
            {
                if (on != c) Cards.HideAll();
                on = c;
                view.Show(Side.Customer, c != null);
                if (c == null) { view.editor.Close(); return; }
                view.Win.Get<TextBlock>("CustName").Text = c.Name;
                view.Win.Get<TextBlock>("CustMeta").Text = CustomerPanel.StatusOf(c) + ".";
                view.Win.Get<Button>("CustDone").Content = c.Done.HasValue ? "Åbn igen" : "Færdig";
                view.Win.Get<Button>("CustCopy").IsEnabled = CustomerPanel.CanCopy(c);
                view.editor.Open(c, null, c.Note ?? "", () => app.Customers.SetNote(c, view.editor.Text, c.NoteToWord));
                loading = true; noteWord.IsChecked = c.NoteToWord; loading = false;
                NoteTools();
                Cards.Show(c);
            }
            void NoteTools()
            {
                if (!Active) return;
                view.Win.Get<TextBlock>("CustNoteHint").Show(note.Text == ""); noteWord.Show(note.Text != "");
            }
            void WriteNote(Customer c) { if (on != c) ShowCustomer(c); view.editor.Focus(); }

            /// <summary>Ny eller rettet oplysning. Bagefter vises kunden igen.</summary>
            void Ask(string name, Fact f)
            {
                Customer c = null;
                view.Dialog(() => { c = FactDialog.Ask(app, null, name, f, null); return c != null; });
                if (c == null) return;
                open = null; context = null; Fill();
                int at = list.Items.Cast<CustomerRow>().ToList().FindIndex(r => r.Fact == null && r.Customer == c);
                if (at >= 0) { list.SelectedIndex = at; list.ScrollIntoView(list.SelectedItem); }
            }

            /// <summary>Sand, hvis tasten er brugt her.</summary>
            public bool OnKey(Key key, ModifierKeys mods, bool textSelected)
            {
                var r = Selected;
                if (key == Key.Down || key == Key.Up || key == Key.PageDown || key == Key.PageUp)
                {
                    if (r == null) return true;
                    list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (key == Key.Down ? 1 : key == Key.Up ? -1 : key == Key.PageDown ? 8 : -8)));
                    list.ScrollIntoView(list.SelectedItem);
                }
                else if (open != null && (key == Key.Escape || key == Key.Back && query.Text == "")) Open(null);
                else if (key == Key.Enter && r != null)
                {
                    if (r.Fact == null) Open(r.Customer); else Use(r.Fact, mods != ModifierKeys.Control);
                }
                else if (key == Key.C && mods == ModifierKeys.Control && r != null && !textSelected)
                {
                    if (r.Fact == null) CopyAll(r.Customer); else Use(r.Fact, false);
                }
                else if (key == Key.E && mods == ModifierKeys.Control) { var c = r != null ? r.Customer : open; if (c != null) WriteNote(c); }
                else if (key == Key.T && mods == ModifierKeys.Control) { if (r != null && r.Fact != null && r.Fact.Image == null) TypeOut(r.Fact); }
                else return false;
                return true;
            }

            void ShowMenu(CustomerRow r)
            {
                Menu.Items.Clear();
                if (r.Fact == null)
                {
                    Add("Åbn", "Enter", () => Open(r.Customer));
                    Add("Skriv note", "Ctrl+E", () => WriteNote(r.Customer));
                    Add("Kopiér alt til Word", "Ctrl+C", () => CopyAll(r.Customer));
                }
                else
                {
                    Add("Indsæt", "Enter", () => Use(r.Fact, true));
                    Add("Kopiér", "Ctrl+C", () => Use(r.Fact, false));
                    if (r.Fact.Image == null)
                    {
                        Add("Skriv som tastetryk...", "Ctrl+T", () => TypeOut(r.Fact));
                        Add("Vis på mobil", "", () => view.Dialog(() => { PhoneDialog.Show(app, null, r.Fact.Value, r.Fact.Hidden); return false; }));
                    }
                }
                Menu.PlacementTarget = list; Menu.IsOpen = true;
            }
            void Add(string text, string keys, Action act)
            {
                var i = new MenuItem { Header = text, InputGestureText = keys };
                i.Click += delegate { view.Win.Dispatcher.BeginInvoke(act, DispatcherPriority.Background); };
                Menu.Items.Add(i);
            }

            void Leave() { view.Hide(); Native.SetForegroundWindow(view.target); }
            bool Copy(Fact f)
            {
                if (f.Image == null) return app.Copy(f.Value, f.Hidden);
                byte[] b = app.Customers.LoadImage(f.Image);
                if (b == null) return false;
                try { Clipboard.SetImage(Pictures.Thumb(b, 0)); return true; }
                catch (System.Runtime.InteropServices.COMException) { return false; }
            }
            void Use(Fact f, bool insert)
            {
                if (insert) view.Insert(() => Copy(f));
                else { Copy(f); Leave(); }
            }
            void CopyAll(Customer c) { app.CopyRich(CustomerStore.ToText(c), Rtf.Build(c, app.Customers.LoadImage)); Leave(); }
            void TypeOut(Fact f) { Leave(); Typer.Start(app, f.Value, f.Hidden); }
        }
    }

    public sealed class MainView : ClipView
    {
        readonly TextBlock status;
        readonly DetailPane pane;
        readonly Button pause;
        readonly CustomerPanel customers;
        readonly NotePanel notes;
        readonly RadioButton tabNote;
        readonly DispatcherTimer note = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };

        public MainView(App app) : base(app, "Main.xaml")
        {
            status = Win.Get<TextBlock>("Status"); pane = new DetailPane(Win);
            pause = Win.Get<Button>("Pause"); Button copy = Win.Get<Button>("Copy"), fav = Win.Get<Button>("Fav"), edit = Win.Get<Button>("Edit"), del = Win.Get<Button>("Delete"), shareIt = Win.Get<Button>("ShareIt");
            Native.DarkFrame(Win, false);
            Win.Icon = App.WindowIcon;
            copy.Click += delegate { CopySelected(); };
            List.MouseDoubleClick += delegate { if (!JustCrossed) CopySelected(); };
            fav.Click += delegate { if (Selected != null) Star(Selected); };
            shareIt.Click += delegate { if (Selected != null) ToShared(Selected); };
            edit.Click += delegate { EditItem(Selected, null, Win); };
            del.Click += delegate { if (Selected != null) Delete(Selected); };
            pause.Click += delegate { App.SetPaused(!App.Paused); };
            Win.Get<Button>("NewFav").Click += delegate { EditItem(null, null, Win, Showing == Filter.Shared && App.Shared.Configured); };
            Win.Get<Button>("NewCmd").Click += delegate { EditItem(null, CmdRef.Ps, Win, Showing == Filter.Shared && App.Shared.Configured); };
            Win.Get<Button>("NewCode").Click += delegate { CodeDialog.Ask(App, Win, null, true); };
            Win.Get<Button>("Options").Click += delegate { App.OpenSettings(); };
            Win.Get<Button>("Clear").Click += delegate
            {
                AskClear();
            };
            Win.PreviewKeyDown += (s, e) =>
            {
                if (customers.Active && e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && !(Keyboard.FocusedElement is TextBox && !((TextBox)Keyboard.FocusedElement).IsReadOnly)) { customers.Paste(); e.Handled = true; return; }
                if (notes.Active && e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { notes.New(); e.Handled = true; return; }
                if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control) { CodeDialog.Ask(App, Win, null, true); e.Handled = true; return; }
                if (customers.Active || notes.Active) return; // her kopieres kun markeret tekst
                if (e.Key == Key.Delete && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { AskClear(); e.Handled = true; return; }
                if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control) { if (Selected != null) ToCustomer(Selected); e.Handled = true; return; }
                if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { if (Selected != null) ToShared(Selected); e.Handled = true; return; }
                if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control) { TypeSelected(); e.Handled = true; return; }
                if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control || TextSelected || Selected == null) return;
                CopySelected(); e.Handled = true;
            };
            List.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { CopySelected(); e.Handled = true; }
                if (e.Key == Key.Delete && Selected != null) { Delete(Selected); e.Handled = true; }
            };
            Query.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Down && List.Items.Count > 0)
                {
                    var c = List.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, List.SelectedIndex)) as ListBoxItem;
                    if (c != null) c.Focus();
                    e.Handled = true;
                }
            };
            Win.Closing += (s, e) => { if (App.Exiting) return; e.Cancel = true; notes.Leave(); Win.Hide(); App.HintTray(); };
            App.Shared.Changed += delegate { if (!note.IsEnabled) ShowStatus(); };
            TabShared.Checked += delegate { App.Shared.Scan(); ShowStatus(); }; TabShared.Unchecked += delegate { ShowStatus(); };
            customers = new CustomerPanel(App, Win, Flash);
            notes = new NotePanel(App, Win, Flash);
            var tabCust = Win.Get<RadioButton>("TabCust"); tabNote = Win.Get<RadioButton>("TabNote"); var hint = Win.Get<TextBlock>("Hint");
            string normalHint = hint.Text;
            Action swap = () =>
            {
                bool c = tabCust.IsChecked == true, n = tabNote.IsChecked == true;
                foreach (string x in new[] { "ClipSide", "ClipButtons", "ClipDetail" }) Win.Get<FrameworkElement>(x).Show(!c && !n);
                foreach (string x in new[] { "CustSide", "CustButtons", "CustDetailBox" }) Win.Get<FrameworkElement>(x).Show(c);
                foreach (string x in new[] { "NoteSide", "NoteButtons", "NoteDetailBox" }) Win.Get<FrameworkElement>(x).Show(n);
                hint.Text = c ? "Søg kunde eller oplysning" : n ? "Søg i noter" : normalHint;
                if (c) customers.Refresh(null);
                if (n) notes.Refresh(null);
            };
            tabCust.Checked += delegate { swap(); }; tabCust.Unchecked += delegate { swap(); };
            tabNote.Checked += delegate { swap(); }; tabNote.Unchecked += delegate { notes.Leave(); swap(); };
            note.Tick += delegate { note.Stop(); ShowStatus(); };
        }

        public void Open()
        {
            if (!Win.IsVisible) { Query.Text = ""; TabAll.IsChecked = true; }
            Refresh(true); ShowStatus();
            Win.Show();
            if (Win.WindowState == WindowState.Minimized) Win.WindowState = WindowState.Normal;
            Win.Activate();
        }

        /// <summary>Åbner Noter med den valgte note klar til at skrive i.</summary>
        public void OpenNote(Note n)
        {
            Open();
            Query.Text = ""; tabNote.IsChecked = true;
            notes.Refresh(n);
            Win.Get<TextBox>("NoteText").Focus();
        }

        public void ShowStatus()
        {
            pause.Content = App.Paused ? "Fortsæt" : "Pause";
            status.Foreground = (Brush)Application.Current.Resources[App.Paused || App.HotkeyProblem ? "Amber" : "Muted"];
            if (!App.Paused && !App.HotkeyProblem && App.Shared.Problem != null && Showing == Filter.Shared) { status.Text = App.Shared.Problem; return; }
            if (!App.Paused && !App.HotkeyProblem && App.Vault.Problem != null) { status.Text = App.Vault.Problem; status.Foreground = (Brush)Application.Current.Resources["Amber"]; return; }
            status.Text = App.Paused ? "Pause: nye kopieringer gemmes ikke"
                : App.HotkeyProblem ? App.HotkeyText + " er optaget af et andet program"
                : "Åbn hurtigt med " + App.HotkeyText;
        }

        protected override Window DialogOwner { get { return Win; } }
        protected override string Shortcut(string popup, string main) { return main; }
        protected override void AddUseItems(ClipItem it) { 
            MenuAdd("Kopiér", "Ctrl+C", CopySelected);
            MenuAdd("Skriv som tastetryk...", "Ctrl+T", TypeSelected);
        }

        protected override void ToCustomer(ClipItem it)
        {
            var c = FactDialog.Ask(App, Win, "", null, it);
            if (c != null) Flash("Lagt til " + c.Name);
        }

        void TypeSelected()
        {
            if (Selected == null) return;
            bool secret;
            string s = Resolve(Selected, Win, true, out secret);
            if (s != null) Typer.Start(App, s, secret);
        }

        void Flash(string s)
        {
            status.Foreground = (Brush)Application.Current.Resources["Accent"]; status.Text = s;
            note.Stop(); note.Start();
        }

        void AskClear()
        {
            if (!Confirm("Slet hele historikken, og tøm udklipsholderen?\n\nFavoritter, gemte kommandoer, kundenoter og noter bliver.", "Ryd alt historik")) return;
            ClearAll(); Flash("Historikken er ryddet");
        }

        void CopySelected()
        {
            if (Selected == null) return;
            bool secret;
            string s = Resolve(Selected, Win, false, out secret);
            if (s != null) UseText(s, secret);
        }
        protected override void UseText(string text, bool secret)
        {
            Flash(App.Copy(text, secret) ? "Kopieret" : "Kunne ikke kopiere. Prøv igen.");
        }

        protected override void OnSelected(ClipItem it)
        {
            pane.Show(it);
        }
    }

    public static class SettingsView
    {
        public static void Open(App app, Window owner)
        {
            var w = Ui.Load<Window>("Settings.xaml");
            if (owner != null && owner.IsVisible) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            var cfg = app.Store.Cfg;
            var hot = w.Get<TextBox>("Hotkey"); var max = w.Get<TextBox>("Max"); var exp = w.Get<TextBox>("Expire"); var ssh = w.Get<TextBox>("Ssh"); var delay = w.Get<TextBox>("Delay");
            var share = w.Get<TextBox>("Share"); var me = w.Get<TextBox>("Me");
            var ver = w.Get<TextBlock>("Version"); var look = w.Get<Button>("Check");
            ver.Text = "Version " + Updater.Current;
            look.Click += async delegate
            {
                look.IsEnabled = false; ver.Text = "Søger efter ny version...";
                var r = await app.FindUpdate();
                ver.Text = r.Item2; look.IsEnabled = true;
                if (r.Item1 && w.IsVisible) { app.UpdateAfterSettings(); w.Close(); }
            };
            share.Text = app.Store.Cfg.SharedFolder; me.Text = app.Store.Cfg.MyName;
            var auto = w.Get<CheckBox>("Auto"); var sec = w.Get<CheckBox>("Secrets"); var err = w.Get<TextBlock>("Error");
            uint mods = cfg.HotMods, vk = cfg.HotVk;
            hot.Text = Native.HotkeyName(mods, vk); max.Text = cfg.MaxItems.ToString(); exp.Text = cfg.ExpireHours.ToString(); ssh.Text = cfg.SshUser; delay.Text = cfg.TypeDelay.ToString();
            auto.IsChecked = app.Autostart; sec.IsChecked = cfg.KeepSecrets;

            // Slip den globale genvej, mens der vælges en ny, så tastetrykket når frem til feltet.
            hot.GotKeyboardFocus += delegate { app.UnbindHotkey(); hot.Text = "Tryk ny genvej..."; };
            hot.LostKeyboardFocus += delegate { hot.Text = Native.HotkeyName(mods, vk); };
            hot.PreviewKeyDown += (s, e) =>
            {
                var k = e.Key == Key.System ? e.SystemKey : e.Key;
                if (k == Key.Tab || k == Key.Escape) return;
                e.Handled = true;
                if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin) return;
                uint m = 0; var km = Keyboard.Modifiers;
                if ((km & ModifierKeys.Control) != 0) m |= Native.MOD_CONTROL;
                if ((km & ModifierKeys.Alt) != 0) m |= Native.MOD_ALT;
                if ((km & ModifierKeys.Shift) != 0) m |= Native.MOD_SHIFT;
                if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) m |= Native.MOD_WIN;
                bool fkey = k >= Key.F1 && k <= Key.F24;
                if ((m & ~Native.MOD_SHIFT) == 0 && !fkey) { hot.Text = "Brug Ctrl, Alt eller Win"; return; }
                mods = m; vk = (uint)KeyInterop.VirtualKeyFromKey(k);
                hot.Text = Native.HotkeyName(mods, vk);
            };
            Action vault = () => w.Get<TextBlock>("VaultState").Text = app.Vault.Problem ?? (app.Vault.On ? app.Vault.Folder : "Kun på denne pc. Går den i stykker, er de væk.");
            vault();
            w.Get<Button>("VaultOpen").Click += delegate { VaultDialog.Open(app, w); vault(); };
            w.Get<Button>("Pick").Click += delegate
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Vælg en SharePoint-mappe, som OneDrive synkroniserer på denne pc.", ShowNewFolderButton = true })
                {
                    string od = Environment.GetEnvironmentVariable("OneDriveCommercial");
                    d.SelectedPath = share.Text != "" ? share.Text : od != null && Directory.Exists(od) ? od : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) share.Text = d.SelectedPath;
                }
            };
            w.Get<Button>("Ok").Click += delegate
            {
                int m, x, d;
                string sharePath = share.Text.Trim().Trim('"').TrimEnd('\\');
                string bad = !int.TryParse(max.Text.Trim(), out m) || m < 10 || m > 1000 ? "Antal kopieringer skal være mellem 10 og 1000."
                    : !int.TryParse(exp.Text.Trim(), out x) || x < 0 || x > 8760 ? "Antal timer skal være mellem 0 og 8760."
                    : !int.TryParse(delay.Text.Trim(), out d) || d < 0 || d > 500 ? "Pausen mellem tastetryk skal være mellem 0 og 500 ms."
                    : ssh.Text.Trim().Length > 0 && !Detector.SafeUser(ssh.Text.Trim()) ? "SSH-brugernavnet må kun indeholde bogstaver, tal, punktum, _ og -."
                    : sharePath.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "Vælg den synkroniserede mappe på pc'en, ikke webadressen. Tryk Synkroniser i SharePoint først."
                    : sharePath != "" && sharePath != cfg.SharedFolder && !Directory.Exists(sharePath) ? "Den fælles mappe findes ikke på denne pc."
                    : !app.BindHotkey(mods, vk) ? Native.HotkeyName(mods, vk) + " er optaget af et andet program. Vælg en anden genvej." : null;
                if (bad != null) { err.Text = bad; err.Show(true); return; }
                cfg.HotMods = mods; cfg.HotVk = vk; cfg.MaxItems = m; cfg.ExpireHours = int.Parse(exp.Text.Trim()); cfg.TypeDelay = int.Parse(delay.Text.Trim());
                cfg.SshUser = ssh.Text.Trim(); cfg.KeepSecrets = sec.IsChecked == true;
                bool moved = !cfg.SharedFolder.Equals(sharePath, StringComparison.OrdinalIgnoreCase);
                cfg.SharedFolder = sharePath; cfg.MyName = me.Text.Trim();
                try { app.Autostart = auto.IsChecked == true; app.Store.SaveSettings(); }
                catch (Exception ex) { err.Text = "Kunne ikke gemme: " + ex.Message; err.Show(true); return; }
                app.Store.PurgeAndNotify();
                if (moved) app.Shared.Open(true);
                w.DialogResult = true;
            };
            w.ShowDialog();
            app.BindHotkey(cfg.HotMods, cfg.HotVk);
            app.StatusChanged();
        }
    }
}
