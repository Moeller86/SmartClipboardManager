using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace SmartClipboard
{
    public sealed class App : Application
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "SmartClipboard";
        const int HotId = 1, EscId = 2;

        public Store Store { get; private set; }
        public CustomerStore Customers { get; private set; }
        public NoteStore Notes { get; private set; }
        public Vault Vault { get; private set; }
        public SharedStore Shared { get; private set; }
        public bool Paused { get; private set; }
        public bool Exiting { get; private set; }
        public bool HotkeyProblem { get; private set; }
        public ImageSource WindowIcon { get; private set; }
        public string HotkeyText { get { return Native.HotkeyName(Store.Cfg.HotMods, Store.Cfg.HotVk); } }

        HwndSource hub;
        WF.NotifyIcon tray;
        WF.ToolStripMenuItem pauseItem, updateItem;
        PopupView popup;
        MainView main;
        DispatcherTimer saveTimer, minuteTimer;
        bool settingsOpen, saveWarned, errorShown;

        [STAThread]
        public static void Main(string[] args)
        {
            Updater.WaitForOld(args);
            bool first;
            using (var mutex = new Mutex(true, @"Local\SmartClipboard.Single", out first))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SmartClipboard.Show"))
            {
                if (!first) { wake.Set(); return; } // kører allerede: vis det vindue
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Startup += delegate { app.Start(Array.IndexOf(args, "--tray") >= 0, wake); };
                app.Run();
                GC.KeepAlive(mutex);
            }
        }

        static string DataFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartClipboard"); } }

        void Start(bool hidden, EventWaitHandle wake)
        {
            Resources.MergedDictionaries.Add(Ui.Load<ResourceDictionary>("Theme.xaml"));
            using (var s = Res("app.ico")) WindowIcon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            string data = DataFolder;
            Store = new Store(data);
            Customers = new CustomerStore(data);
            Notes = new NoteStore(data);
            Vault = new Vault(data, Store, Customers, Notes);
            Shared = new SharedStore(data, () => Store.Cfg.SharedFolder, () => Store.Cfg.MyName);
            try { Customers.Purge(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (Store.Cfg.HotVk == 0) Native.DefaultHotkey(Store.Cfg);

            // Usynligt vindue der modtager beskeder om udklipsholder og genvejstast.
            hub = new HwndSource(new HwndSourceParameters("SmartClipboardHub") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            hub.AddHook(OnMessage);
            Native.AddClipboardFormatListener(hub.Handle);

            BuildTray();
            main = new MainView(this);
            popup = new PopupView(this);
            Shared.Open(false);
            BindHotkey(Store.Cfg.HotMods, Store.Cfg.HotVk);

            // Saml gem-operationer, så hurtige kopieringer ikke giver mange skrivninger.
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            saveTimer.Tick += delegate { saveTimer.Stop(); TrySave(); };
            Store.Changed += delegate { saveTimer.Stop(); saveTimer.Start(); };
            Customers.Pending += delegate { saveTimer.Stop(); saveTimer.Start(); };
            Notes.Pending += delegate { saveTimer.Stop(); saveTimer.Start(); };
            minuteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            minuteTimer.Tick += delegate { Store.PurgeAndNotify(); try { Customers.Purge(); } catch (IOException) { } TrySave(); var t = Vault.Sync(); };
            minuteTimer.Start();

            // En uventet fejl må ikke lukke programmet. Loggen indeholder kun fejlens sted, aldrig kopieret tekst.
            DispatcherUnhandledException += (o, e) =>
            {
                e.Handled = true;
                LogError(e.Exception);
                TrySave();
                if (!errorShown) Balloon("Noget gik galt, men programmet kører videre. Detaljer ligger i fejl.log i datamappen.", true);
                errorShown = true;
            };

            RefreshAutostartPath();
            SessionEnding += delegate { TrySave(); };
            Exit += delegate { TrySave(); Vault.Finish(); tray.Visible = false; tray.Dispose(); Native.RemoveClipboardFormatListener(hub.Handle); UnbindHotkey(); };

            ThreadPool.RegisterWaitForSingleObject(wake, delegate { Dispatcher.BeginInvoke(new Action(() => main.Open())); }, null, -1, false);

            if (Store.LoadProblem != null) Balloon(Store.LoadProblem, true);
            else if (Customers.LoadProblem != null) Balloon(Customers.LoadProblem, true);
            else if (Notes.LoadProblem != null) Balloon(Notes.LoadProblem, true);
            else if (HotkeyProblem) Balloon(HotkeyText + " er optaget af et andet program. Vælg en anden i Indstillinger.", true);
            if (!hidden) main.Open();

            Updater.CleanUp(data); Runner.CleanUp();
            Vault.Changed += delegate { StatusChanged(); };
            var first = Vault.Sync();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--opdateret") >= 0) Balloon("Opdateret til version " + Updater.Current + ".", false);
        }

        static Stream Res(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream("ui." + name); }
        static System.Drawing.Icon TrayIcon(string name) { using (var s = Res(name)) return new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize); }

        IntPtr OnMessage(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Native.WM_CLIPBOARDUPDATE && !Paused)
            {
                string t = Native.ReadClipboard(hub.Handle);
                if (t != null) Store.Add(t);
            }
            else if (msg == Native.WM_HOTKEY && w.ToInt32() == HotId && !ComponentDispatcher.IsThreadModal) popup.Toggle();
            else if (msg == Native.WM_HOTKEY && w.ToInt32() == EscId) Typer.Cancel();
            return IntPtr.Zero;
        }

        // Mens der skrives, stopper Esc skrivningen i stedet for at gå til programmet.
        public void CatchEscape() { Native.RegisterHotKey(hub.Handle, EscId, Native.MOD_NOREPEAT, 0x1B); }
        public void ReleaseEscape() { Native.UnregisterHotKey(hub.Handle, EscId); }

        /// <summary>Tømmer udklipsholderen, hvis den slettede tekst stadig ligger der. Ellers kunne den indsættes bagefter.</summary>
        public void Forget(string text) { if (Native.ReadClipboard(hub.Handle, true) == text) EmptyClipboard(); }
        public bool EmptyClipboard()
        {
            try { Clipboard.Clear(); return true; }
            catch (System.Runtime.InteropServices.COMException) { return false; } // et andet program bruger den lige nu
        }

        public void OpenNote(Note n) { main.OpenNote(n); }

        /// <summary>Tekst og formateret tabel. Kan indeholde koder og holdes derfor ude af udklipshistorikker.</summary>
        public bool CopyRich(string text, byte[] rtf) { return Native.WriteClipboard(hub.Handle, text, true, rtf); }
        public bool Copy(string text, bool secret) { return Native.WriteClipboard(hub.Handle, text, secret); }

        // ---------- Genvejstast ----------

        public void UnbindHotkey() { Native.UnregisterHotKey(hub.Handle, HotId); }
        public bool BindHotkey(uint mods, uint vk)
        {
            UnbindHotkey();
            bool ok = Native.RegisterHotKey(hub.Handle, HotId, mods | Native.MOD_NOREPEAT, vk);
            HotkeyProblem = !ok;
            return ok;
        }

        // ---------- Autostart (kun for denne bruger, kræver ikke admin) ----------

        static string AutoCommand { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray"; } }
        public bool Autostart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(RunName, AutoCommand); else k.DeleteValue(RunName, false);
            }
        }
        /// <summary>Ret stien, hvis brugeren har flyttet programmet.</summary>
        void RefreshAutostartPath()
        {
            try { if (Autostart) Autostart = true; }
            catch (UnauthorizedAccessException) { } catch (System.Security.SecurityException) { }
        }

        // ---------- Ikon ved uret ----------

        void BuildTray()
        {
            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("Åbn Smart Clipboard", null, delegate { main.Open(); });
            pauseItem = new WF.ToolStripMenuItem("Pause", null, delegate { SetPaused(!Paused); });
            menu.Items.Add(pauseItem);
            menu.Items.Add("Indstillinger", null, delegate { OpenSettings(); });
            updateItem = new WF.ToolStripMenuItem("Søg efter opdatering", null, delegate { var t = UpdateFromTray(); });
            menu.Items.Add(updateItem);
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Afslut", null, delegate { Exiting = true; Shutdown(); });
            tray = new WF.NotifyIcon { Icon = TrayIcon("app.ico"), Text = "Smart Clipboard", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) main.Open(); };
        }

        void Balloon(string text, bool warn) { tray.ShowBalloonTip(5000, "Smart Clipboard", text, warn ? WF.ToolTipIcon.Warning : WF.ToolTipIcon.Info); }

        public void HintTray()
        {
            if (Store.Cfg.TrayHintShown) return;
            Store.Cfg.TrayHintShown = true;
            try { Store.SaveSettings(); } catch (IOException) { }
            Balloon("Programmet kører videre her ved uret. Åbn historikken med " + HotkeyText + ".", false);
        }

        public void SetPaused(bool on)
        {
            Paused = on;
            var old = tray.Icon;
            tray.Icon = TrayIcon(on ? "paused.ico" : "app.ico");
            if (old != null) old.Dispose();
            tray.Text = on ? "Smart Clipboard (pause)" : "Smart Clipboard";
            pauseItem.Text = on ? "Fortsæt" : "Pause";
            StatusChanged();
        }

        public void StatusChanged() { main.ShowStatus(); }

        // ---------- Opdatering ----------

        bool checking, restartToUpdate;

        /// <summary>
        /// Søger kun, når brugeren selv beder om det. Findes der en ny version, hentes den.
        /// Item1 er sand, når den kan tages i brug med RestartToUpdate.
        /// </summary>
        public async System.Threading.Tasks.Task<Tuple<bool, string>> FindUpdate()
        {
            if (checking) return Tuple.Create(false, "Der søges allerede efter en ny version.");
            checking = true; updateItem.Enabled = false;
            try
            {
                var v = await Updater.CheckAsync(DataFolder);
                if (v == null) return Tuple.Create(false, "Du har den nyeste version, " + Updater.Current + ".");
                if (!Updater.CanInstall) return Tuple.Create(false, "Version " + v + " findes, men programmet er installeret af en administrator, som også skal opdatere det.");
                return Tuple.Create(true, "Version " + v + " er hentet. Programmet genstarter...");
            }
            catch (InvalidOperationException ex) { return Tuple.Create(false, ex.Message); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Tuple.Create(false, "Opdateringen kunne ikke gemmes: " + ex.Message); }
            finally { checking = false; updateItem.Enabled = true; }
        }

        async System.Threading.Tasks.Task UpdateFromTray()
        {
            var r = await FindUpdate();
            if (!r.Item1) Balloon(r.Item2, false);
            else if (ComponentDispatcher.IsThreadModal) Balloon("Den nye version er hentet. Luk det åbne vindue, og vælg Søg efter opdatering igen.", true);
            else RestartToUpdate();
        }

        /// <summary>Genstarter i den nye version, så snart Indstillinger er lukket.</summary>
        public void UpdateAfterSettings() { restartToUpdate = true; }

        void RestartToUpdate()
        {
            TrySave();
            if (!Updater.Apply(DataFolder, !main.Win.IsVisible)) { Balloon("Opdateringen kunne ikke installeres. Programmet kører videre på version " + Updater.Current + ".", true); return; }
            Exiting = true; Shutdown();
        }

        public void OpenSettings()
        {
            if (settingsOpen) return;
            settingsOpen = true;
            try { SettingsView.Open(this, main.Win); } finally { settingsOpen = false; }
            if (restartToUpdate) { restartToUpdate = false; RestartToUpdate(); }
        }

        static void LogError(Exception ex)
        {
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartClipboard", "fejl.log");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + ex.GetType().FullName + Environment.NewLine + ex.StackTrace + Environment.NewLine + Environment.NewLine);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        void TrySave()
        {
            // Hver for sig, så en låst fil ikke forhindrer de andre i at blive gemt.
            bool ok = TrySave("Historikken", () => { if (Store.Dirty) Store.Save(); });
            ok &= TrySave("Kundenoten", Customers.Flush);
            ok &= TrySave("Noterne", Notes.Flush);
            if (ok) saveWarned = false;
        }
        public bool SaveCustomers() { return TrySave("Kundenoten", Customers.Flush); }
        public bool SaveNotes() { return TrySave("Noterne", Notes.Flush); }
        bool TrySave(string what, Action save)
        {
            try { save(); return true; }
            catch (Exception ex)
            {
                if (!saveWarned) Balloon(what + " kunne ikke gemmes. Der prøves igen. " + ex.Message, true);
                saveWarned = true;
                return false;
            }
        }
    }
}
