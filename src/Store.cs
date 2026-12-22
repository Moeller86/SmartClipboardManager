using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartClipboard
{
    [DataContract]
    public sealed class ClipItem
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Text = "";
        [DataMember] public string Title = "";
        [DataMember] public bool Favorite;       // stjernen, sættes kun af brugeren
        [DataMember] public bool Saved;          // gemt under Kommandoer
        [DataMember] int V = 1;                  // 0 i filer fra før Saved fandtes

        /// <summary>Favoritter og gemte kommandoer udløber ikke og slettes ikke med historikken.</summary>
        public bool Kept { get { return Favorite || Saved || Shared != null; } }
        /// <summary>Sat når rækken kommer fra den fælles mappe. Den ligger så ikke i den lokale historik.</summary>
        public SharedItem Shared;
        [DataMember] public DateTime Used = DateTime.UtcNow;
        [DataMember] public Kind Kind;
        [DataMember] public string Note = "";    // brugerens beskrivelse
        [DataMember] public string Shell = "";   // ps, cmd, shell, eller "tekst" hvis brugeren har valgt det

        // Felter der mangler i en fil fra version 0.1.
        [OnDeserialized] void Fill(StreamingContext c)
        {
            Title = Title ?? ""; Note = Note ?? ""; Shell = Shell ?? "";
            if (Kind == Kind.Text && Shell == "") Classify();
            // Før var en gemt kommando altid en favorit. Behold stjernen, men gem den også som kommando.
            if (V == 0) { V = 1; Saved = Favorite && Kind == Kind.Command; }
        }

        public void Classify()
        {
            Kind = Detector.Detect(Text);
            Shell = Kind == Kind.Command ? CmdRef.ShellOf(Text) ?? CmdRef.Other : "";
        }

        /// <summary>Teksten der indsættes. En kommando må ikke slutte med linjeskift, for så ville den køre med det samme.</summary>
        public string Insert { get { return Kind == Kind.Command ? Text.TrimEnd() : Text; } }

        public string Tag
        {
            get { return Kind != Kind.Command ? Detector.Tag(Kind) : Shell == CmdRef.Ps ? "PS" : Shell == CmdRef.Cmd ? "CMD" : "SHELL"; }
        }

        public string Preview
        {
            get
            {
                if (!string.IsNullOrEmpty(Title)) return Title;
                if (Kind == Kind.Secret) return "••••••••";
                string s = Text.Length > 400 ? Text.Substring(0, 400) : Text;
                return Regex.Replace(s, @"\s+", " ").Trim();
            }
        }
    }

    public enum Filter { All, Favorites, Commands, Shared }

    [DataContract]
    public sealed class Settings
    {
        [DataMember] public int MaxItems = 100;
        [DataMember] public int ExpireHours = 24;      // 0 = slet aldrig automatisk
        [DataMember] public bool KeepSecrets = true;   // skjult og kun i hukommelsen
        [DataMember] public string SshUser = "";
        [DataMember] public uint HotMods;              // MOD_* fra Win32
        [DataMember] public uint HotVk;
        [DataMember] public bool TrayHintShown;
        [DataMember] public string SharedFolder = "";
        [DataMember] public string MyName = "";
        [DataMember] public KeyLayout TypeLayout;
        [DataMember] public int TypeDelay = 15;        // ms mellem tastetryk

        [OnDeserializing] void Defaults(StreamingContext c)
        {
            MaxItems = 100; ExpireHours = 24; KeepSecrets = true; SshUser = ""; TypeDelay = 15;
        }
        public void Clamp()
        {
            MaxItems = Math.Max(10, Math.Min(1000, MaxItems));
            ExpireHours = Math.Max(0, Math.Min(24 * 365, ExpireHours));
            TypeDelay = Math.Max(0, Math.Min(500, TypeDelay));
            if (!Enum.IsDefined(typeof(KeyLayout), TypeLayout)) TypeLayout = KeyLayout.Local;
            if (SshUser == null) SshUser = "";
            SharedFolder = (SharedFolder ?? "").Trim();
            if (string.IsNullOrWhiteSpace(MyName)) MyName = Environment.UserName;
        }
    }

    /// <summary>Historik og favoritter. Gemmes krypteret med Windows DPAPI til den aktuelle bruger.</summary>
    public sealed class Store
    {
        public static readonly TimeSpan SecretLife = TimeSpan.FromMinutes(5);
        public const int MaxChars = 200000;

        readonly string dir, dataFile, cfgFile;
        readonly List<ClipItem> items = new List<ClipItem>();
        static readonly byte[] Salt = Encoding.UTF8.GetBytes("SmartClipboard.v1");

        public Settings Cfg = new Settings();
        public event Action Changed;
        public bool Dirty { get; private set; }
        /// <summary>Sat hvis historikken ikke kunne læses ved start.</summary>
        public string LoadProblem { get; private set; }
        /// <summary>Sand hvis der var en fil, og den kunne læses. Ellers må tomt ikke forstås som slettet.</summary>
        public bool Loaded { get; private set; }

        public Store(string folder)
        {
            dir = folder;
            Directory.CreateDirectory(dir);
            dataFile = Path.Combine(dir, "historik.dat");
            cfgFile = Path.Combine(dir, "indstillinger.json");
            Load();
        }

        public IEnumerable<ClipItem> Items { get { return items.OrderByDescending(i => i.Used); } }

        public List<ClipItem> Search(string query, Filter f)
        {
            var words = (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return Items.Where(i => (f == Filter.All || (f == Filter.Commands ? i.Saved : i.Favorite)) && words.All(w => Matches(i, w))).ToList();
        }

        internal static bool Matches(ClipItem i, string w)
        {
            const StringComparison C = StringComparison.CurrentCultureIgnoreCase;
            return (i.Title ?? "").IndexOf(w, C) >= 0 || i.Tag.IndexOf(w, C) >= 0 || Detector.Tag(i.Kind).IndexOf(w, C) >= 0
                || i.Note.IndexOf(w, C) >= 0 || (i.Shell == CmdRef.Ps && "PowerShell".IndexOf(w, C) >= 0)
                || (i.Kind != Kind.Secret && i.Text.IndexOf(w, C) >= 0);
        }

        public ClipItem Add(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) return null;
            var fresh = new ClipItem { Text = text };
            fresh.Classify();
            if (fresh.Kind == Kind.Secret && !Cfg.KeepSecrets) return null;
            var it = items.FirstOrDefault(i => i.Text == text);
            if (it == null) items.Add(it = fresh);
            it.Used = DateTime.UtcNow;
            Purge();
            Touch();
            return it;
        }

        public void SaveItem(ClipItem it, string title, string text, string note, string shell)
        {
            if (it == null || !items.Contains(it)) items.Add(it = new ClipItem());
            it.Title = title.Trim(); it.Text = text; it.Note = note.Trim();
            it.Classify();
            if (shell == CmdRef.PlainText) { if (it.Kind == Kind.Command) it.Kind = Kind.Text; it.Shell = shell; }
            else if (shell != null) { it.Kind = Kind.Command; it.Shell = shell; }
            // En kommando gemmes under Kommandoer uden stjerne. Andre tekster har kun favoritterne at ligge i.
            it.Saved = it.Kind == Kind.Command;
            if (!it.Kept) it.Favorite = true;
            Touch();
        }

        /// <summary>Gemmer en beskrivelse, og dermed også kommandoen.</summary>
        public void SetNote(ClipItem it, string note) { it.Note = note.Trim(); it.Saved = true; Touch(); }

        /// <summary>En kode der er lagt til en kunde, skal ikke også ligge synligt i historikken.</summary>
        public void HideSoon(ClipItem it) { if (it.Kept) return; it.Kind = Kind.Secret; it.Shell = ""; it.Used = DateTime.UtcNow; Touch(); }

        public void ToggleSaved(ClipItem it) { it.Saved = !it.Saved; it.Used = DateTime.UtcNow; Touch(); }

        public void ToggleFavorite(ClipItem it) { it.Favorite = !it.Favorite; it.Used = DateTime.UtcNow; Touch(); }
        public void Remove(ClipItem it) { items.Remove(it); Touch(); }
        // ---------- Til datamappen ----------

        /// <summary>Kopi af det gemte, uden historikken.</summary>
        public List<ClipItem> Snapshot() { return FromJson<List<ClipItem>>(ToJson(items.Where(i => i.Kept).ToList())); }
        /// <summary>Sætter det gemte. Rækker, der findes i forvejen, rettes på stedet, så vinduerne ikke mister dem.</summary>
        public void Replace(List<ClipItem> kept)
        {
            if (Merge.J(Snapshot()) == Merge.J(kept)) return;
            var ids = new HashSet<string>(kept.Select(k => k.Id)); var texts = new HashSet<string>(kept.Select(k => k.Text));
            items.RemoveAll(i => !ids.Contains(i.Id) && (i.Kept || texts.Contains(i.Text)));
            foreach (var k in kept)
            {
                var i = items.FirstOrDefault(x => x.Id == k.Id);
                if (i == null) { items.Add(k); continue; }
                i.Text = k.Text; i.Title = k.Title; i.Note = k.Note; i.Shell = k.Shell; i.Kind = k.Kind; i.Favorite = k.Favorite; i.Saved = k.Saved; i.Used = k.Used;
            }
            Touch();
        }
        public void ClearHistory() { items.RemoveAll(i => !i.Kept); Touch(); }

        /// <summary>Fjerner det udløbne og alt over grænsen. Det gemte røres ikke.</summary>
        public bool Purge()
        {
            var now = DateTime.UtcNow;
            int before = items.Count;
            items.RemoveAll(i => !i.Kept && (
                (i.Kind == Kind.Secret && now - i.Used > SecretLife) ||
                (Cfg.ExpireHours > 0 && now - i.Used > TimeSpan.FromHours(Cfg.ExpireHours))));
            foreach (var x in Items.Where(i => !i.Kept).Skip(Cfg.MaxItems).ToList()) items.Remove(x);
            return items.Count != before;
        }

        public void PurgeAndNotify() { if (Purge()) Touch(); }
        public void Touch() { Dirty = true; var c = Changed; if (c != null) c(); }

        void Load()
        {
            try { if (File.Exists(cfgFile)) Cfg = Read<Settings>(File.ReadAllBytes(cfgFile)) ?? new Settings(); }
            catch (Exception) { Cfg = new Settings(); }
            Cfg.Clamp();
            if (!File.Exists(dataFile)) return;
            try
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(dataFile), Salt, DataProtectionScope.CurrentUser);
                items.AddRange(Read<List<ClipItem>>(plain).Where(i => i != null && !string.IsNullOrEmpty(i.Text)));
                if (Purge()) Dirty = true;
                Loaded = true;
            }
            catch (Exception)
            {
                // Overskriv aldrig en fil vi ikke kunne læse; den kan indeholde favoritter.
                string bad = Path.Combine(dir, "historik-ulaeselig-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dat");
                try { File.Move(dataFile, bad); LoadProblem = "Den gemte historik kunne ikke læses. Filen er beholdt som " + Path.GetFileName(bad) + "."; }
                catch (IOException) { LoadProblem = "Den gemte historik kunne ikke læses."; }
            }
        }

        public void Save()
        {
            // Følsomt indhold skrives kun til disk, hvis brugeren selv har gjort det til favorit.
            var keep = items.Where(i => i.Kind != Kind.Secret || i.Kept).ToList();
            WriteAtomic(dataFile, ProtectedData.Protect(Write(keep), Salt, DataProtectionScope.CurrentUser));
            Dirty = false;
        }

        public void SaveSettings() { Cfg.Clamp(); WriteAtomic(cfgFile, Write(Cfg)); }

        public static byte[] Encrypt<T>(T o) { return ProtectedData.Protect(Write(o), Salt, DataProtectionScope.CurrentUser); }
        public static T Decrypt<T>(byte[] b) { return Read<T>(ProtectedData.Unprotect(b, Salt, DataProtectionScope.CurrentUser)); }

        public static byte[] ToJson<T>(T o) { return Write(o); }
        public static T FromJson<T>(byte[] b) { return Read<T>(b); }
        public static byte[] EncryptBytes(byte[] b) { return ProtectedData.Protect(b, Salt, DataProtectionScope.CurrentUser); }
        public static byte[] DecryptBytes(byte[] b) { return ProtectedData.Unprotect(b, Salt, DataProtectionScope.CurrentUser); }

        internal static void WriteAtomic(string file, byte[] data)
        {
            string tmp = file + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }

        static byte[] Write<T>(T o)
        {
            using (var ms = new MemoryStream()) { new DataContractJsonSerializer(typeof(T)).WriteObject(ms, o); return ms.ToArray(); }
        }
        static T Read<T>(byte[] b)
        {
            using (var ms = new MemoryStream(b)) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(ms);
        }
    }
}
