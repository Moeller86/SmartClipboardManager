using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SmartClipboard
{
    /// <summary>AES-256-CBC med HMAC-SHA256 over det hele. Nøglen er 64 bytes: først kryptering, så kontrol.</summary>
    public static class Seal
    {
        static readonly byte[] Magic = { (byte)'S', (byte)'C', (byte)'D', (byte)'1' };

        public static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        public static byte[] FromPassword(string password, byte[] salt, int rounds)
        {
            using (var k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)), salt, rounds, HashAlgorithmName.SHA512)) return k.GetBytes(64);
        }

        /// <param name="name">Indgår i kontrollen, så en fil ikke kan byttes ud med en anden.</param>
        public static byte[] Lock(byte[] key, string name, byte[] plain)
        {
            using (var a = Aes.Create())
            {
                a.Key = key.Take(32).ToArray(); a.IV = Random(16);
                byte[] c;
                using (var e = a.CreateEncryptor()) c = e.TransformFinalBlock(plain, 0, plain.Length);
                byte[] head = Magic.Concat(a.IV).ToArray(), all = new byte[head.Length + c.Length + 32];
                Buffer.BlockCopy(head, 0, all, 0, head.Length); Buffer.BlockCopy(c, 0, all, head.Length, c.Length);
                Buffer.BlockCopy(Mac(key, name, all, all.Length - 32), 0, all, all.Length - 32, 32);
                return all;
            }
        }
        /// <summary>Kaster CryptographicException, hvis nøglen er forkert, eller filen er ændret.</summary>
        public static byte[] Open(byte[] key, string name, byte[] all)
        {
            if (all.Length < 68 || !all.Take(4).SequenceEqual(Magic)) throw new CryptographicException("Ukendt filformat.");
            byte[] mac = Mac(key, name, all, all.Length - 32);
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= mac[i] ^ all[all.Length - 32 + i];
            if (diff != 0) throw new CryptographicException("Filen kan ikke låses op.");
            using (var a = Aes.Create())
            {
                a.Key = key.Take(32).ToArray(); a.IV = all.Skip(4).Take(16).ToArray();
                using (var d = a.CreateDecryptor()) return d.TransformFinalBlock(all, 20, all.Length - 52);
            }
        }
        static byte[] Mac(byte[] key, string name, byte[] data, int length)
        {
            byte[] n = Encoding.UTF8.GetBytes(name + "\n");
            using (var h = new HMACSHA256(key.Skip(32).Take(32).ToArray()))
            {
                h.TransformBlock(n, 0, n.Length, null, 0); h.TransformFinalBlock(data, 0, length);
                return h.Hash;
            }
        }
    }

    /// <summary>
    /// Trevejsfletning: det sidst fælles, mit og det fra mappen. Kun sådan kan en sletning skelnes fra noget,
    /// den anden pc ikke har set endnu. Er begge sider rettet, beholdes begge dele.
    /// </summary>
    public static class Merge
    {
        public static string J<T>(T o) { return Encoding.UTF8.GetString(Store.ToJson(o)); }
        static T Copy<T>(T o) { return Store.FromJson<T>(Store.ToJson(o)); }

        /// <param name="old">Det sidst fælles, eller null ved første fletning. Så slettes intet.</param>
        static List<T> Three<T>(List<T> old, List<T> mine, List<T> theirs, Func<T, string> id, Func<T, string> content, Func<T, DateTime> time, bool theirOrder, Func<T, T, T, IEnumerable<T>> both) where T : class
        {
            Func<List<T>, Dictionary<string, T>> map = l => { var d = new Dictionary<string, T>(); foreach (var x in l ?? new List<T>()) d[id(x)] = x; return d; };
            var o = map(old); var m = map(mine); var t = map(theirs);
            var result = new List<T>();
            foreach (string k in (theirOrder ? theirs.Concat(mine) : mine.Concat(theirs)).Select(id).Distinct())
            {
                T a, b, c;
                o.TryGetValue(k, out a); m.TryGetValue(k, out b); t.TryGetValue(k, out c);
                string was = a == null ? null : content(a);
                if (b == null) { if (was == null || content(c) != was) result.Add(c); }      // nyt derfra, eller rettet der efter jeg slettede
                else if (c == null) { if (was == null || content(b) != was) result.Add(b); }
                // Er indholdet ens, vælger alle pc'er den nyeste tid. Ellers ville de skrive til mappen på skift.
                else if (content(b) == content(c)) result.Add(time(c) > time(b) ? c : b);
                else if (content(c) == was) result.Add(b);
                else if (content(b) == was) result.Add(c);
                else result.AddRange(both(a, b, c));
            }
            return result;
        }

        public static List<Note> Notes(List<Note> old, List<Note> mine, List<Note> theirs)
        {
            // En pc med en version fra før overskrifterne skriver noten uden. Det er ikke en rettelse.
            foreach (var t in theirs.Where(x => x.Heading == null))
            {
                var known = mine.FirstOrDefault(x => x.Id == t.Id) ?? (old ?? new List<Note>()).FirstOrDefault(x => x.Id == t.Id);
                t.Heading = known == null ? "" : known.Heading ?? "";
            }
            return Three(old, mine, theirs, n => n.Id, n => (n.Heading ?? "") + "\0" + n.Text, n => n.Changed, false, (o, m, t) =>
            {
                Note win = m.Changed >= t.Changed ? m : t, lose = win == m ? t : m;
                var c = Copy(lose); c.Id = Guid.NewGuid().ToString("N"); if (c.Named) c.Heading = "Anden udgave: " + c.Heading; else c.Text = "Anden udgave: " + c.Text;
                return new[] { win, c };
            }).OrderBy(n => n.Id, StringComparer.Ordinal).ToList(); // rækkefølgen skal være den samme på alle pc'er
        }

        public static List<ClipItem> Items(List<ClipItem> old, List<ClipItem> mine, List<ClipItem> theirs)
        {
            // Hvornår noget sidst blev brugt, er ikke en rettelse.
            Func<ClipItem, string> content = i => { var c = Copy(i); c.Used = DateTime.MinValue.ToUniversalTime(); return J(c); };
            var r = Three(old, mine, theirs, i => i.Id, content, i => i.Used, false, (o, m, t) =>
            {
                ClipItem win = m.Used >= t.Used ? m : t, lose = win == m ? t : m;
                if (win.Text == lose.Text && win.Title == lose.Title && win.Note == lose.Note) { win.Favorite |= lose.Favorite; win.Saved |= lose.Saved; return new[] { win }; }
                var c = Copy(lose); c.Id = Guid.NewGuid().ToString("N"); c.Title = (c.Title == "" ? c.Preview : c.Title) + " (anden udgave)";
                return new[] { win, c };
            });
            // Den samme tekst gemt på to pc'er, før de blev koblet sammen.
            return r.GroupBy(i => i.Title + "\n" + i.Text + "\n" + i.Note).Select(g =>
            {
                var keep = g.OrderBy(i => i.Id, StringComparer.Ordinal).First();
                foreach (var i in g) { keep.Favorite |= i.Favorite; keep.Saved |= i.Saved; }
                return keep;
            }).OrderBy(i => i.Id, StringComparer.Ordinal).ToList();
        }

        static string Key(Fact f) { return (f.Added.ToUniversalTime().Ticks / TimeSpan.TicksPerMillisecond).ToString(); }
        public static bool SameFact(Fact a, Fact b) { return Key(a) == Key(b); }

        public static List<Customer> Customers(List<Customer> old, List<Customer> mine, List<Customer> theirs)
        {
            var r = Three(old, mine, theirs, c => c.Id, J, c => c.Used, false, (o, m, t) =>
            {
                bool newer = m.Used >= t.Used;
                var c = Copy(m);
                bool myOrder = o == null || !m.Facts.Select(Key).SequenceEqual(o.Facts.Select(Key));
                c.Facts = Three(o == null ? null : o.Facts, m.Facts, t.Facts, Key, J, f => f.Added, !myOrder, (fo, fm, ft) =>
                {
                    var x = Copy(ft); x.Added = x.Added.AddMilliseconds(1);
                    return new[] { fm, x };
                });
                c.Name = Pick(o == null ? null : o.Name, m.Name, t.Name, newer);
                c.Note = Both(o == null ? null : o.Note, m.Note, t.Note);
                c.NoteToWord = o != null && m.NoteToWord != t.NoteToWord ? !o.NoteToWord : m.NoteToWord && t.NoteToWord;
                c.Done = m.Done.HasValue == t.Done.HasValue ? m.Done : o != null && o.Done.HasValue == m.Done.HasValue ? t.Done : o != null ? m.Done : null;
                c.Used = newer ? m.Used : t.Used;
                return new[] { c };
            });
            // Den samme kunde oprettet på to pc'er hver for sig.
            foreach (var g in r.GroupBy(c => c.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).ToList())
            {
                var same = g.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
                var keep = Copy(same[0]);
                foreach (var c in same.Skip(1))
                {
                    foreach (var f in c.Facts)
                    {
                        if (keep.Facts.Any(x => x.Topic == f.Topic && x.Label == f.Label && x.Value == f.Value && x.Image == f.Image)) continue;
                        var n = Copy(f);
                        while (keep.Facts.Any(x => SameFact(x, n))) n.Added = n.Added.AddMilliseconds(1);
                        keep.Facts.Add(n);
                    }
                    keep.Note = Both(null, keep.Note, c.Note);
                    keep.NoteToWord &= c.NoteToWord;
                    if (!c.Done.HasValue) keep.Done = null;
                    if (c.Used > keep.Used) keep.Used = c.Used;
                    if (c.Started < keep.Started) keep.Started = c.Started;
                }
                r[r.IndexOf(same[0])] = keep;
                foreach (var c in same.Skip(1)) r.Remove(c);
            }
            return r.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        }
        static string Pick(string o, string m, string t, bool mine) { return m == t || t == o ? m : m == o ? t : mine ? m : t; }
        static string Both(string o, string m, string t)
        {
            m = m ?? ""; t = t ?? ""; o = o ?? "";
            return m == t || t == o ? m : m == o ? t : m.Contains(t) ? m : t.Contains(m) ? t : m.TrimEnd() + "\r\n\r\n" + t;
        }
    }

    /// <summary>
    /// Datamappen, fx i OneDrive. Pc'en arbejder altid på sin egen kopi, så alt virker uden net,
    /// og mappen holdes ens i baggrunden. Alt i mappen er låst med brugerens adgangskode.
    /// </summary>
    public sealed class Vault
    {
        const string MetaName = "SmartClipboard-data.json", Kind = "SmartClipboard-data";
        public const string SubFolder = "Smart Clipboard data";
        internal static int Rounds = 210000; // OWASP's anbefaling for PBKDF2-SHA512
        static readonly Regex ImageId = new Regex("^[0-9a-f]{32}$");

        [DataContract] sealed class Meta
        {
            [DataMember] public string Format = Kind;
            [DataMember] public string Id;
            [DataMember] public string Salt;
            [DataMember] public int Rounds;
            [DataMember] public string Key;   // datanøglen, låst med adgangskoden
        }
        /// <summary>Ligger kun på denne pc, krypteret med DPAPI. Derfor spørges der ikke om koden ved hver start.</summary>
        [DataContract] sealed class State
        {
            [DataMember] public string Folder;
            [DataMember] public string Id;
            [DataMember] public string Key;
            [DataMember] public string Meta;
            [DataMember] public string Customers; // det sidst fælles, som JSON
            [DataMember] public string Notes;
            [DataMember] public string Items;
        }
        sealed class Remote
        {
            public Dictionary<string, byte[]> Raw = new Dictionary<string, byte[]>();
            public List<List<Customer>> Customers = new List<List<Customer>>();
            public List<List<Note>> Notes = new List<List<Note>>();
            public List<List<ClipItem>> Items = new List<List<ClipItem>>();
            public List<string> Copies = new List<string>();
            public string Stamp;
        }
        /// <summary>En anden pc skrev, mens vi flettede. Der prøves igen med det nye.</summary>
        sealed class ChangedMeanwhile : Exception { }
        sealed class Plan { public List<Customer> Customers; public List<Note> Notes; public List<ClipItem> Items; public List<string> Gone; }

        readonly string stateFile;
        readonly Store store; readonly CustomerStore customers; readonly NoteStore notes;
        State state;
        string stamp;
        bool sure; // der er synkroniseret mindst én gang siden start
        bool busy, dirty = true;
        readonly DispatcherTimer soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };

        public event Action Changed;
        public string Problem { get; private set; }
        public DateTime? Synced { get; private set; }
        public bool On { get { return state != null; } }
        public string Folder { get { return state == null ? "" : state.Folder; } }

        public Vault(string data, Store store, CustomerStore customers, NoteStore notes)
        {
            this.store = store; this.customers = customers; this.notes = notes;
            stateFile = Path.Combine(data, "datamappe.dat");
            try { if (File.Exists(stateFile)) state = Store.Decrypt<State>(File.ReadAllBytes(stateFile)); }
            catch (Exception) { Problem = "Datamappen skal vælges igen i Indstillinger."; }
            Action touched = () => { dirty = true; if (On) { soon.Stop(); soon.Start(); } };
            store.Changed += touched; customers.Changed += touched; customers.Pending += touched; notes.Pending += touched;
            soon.Tick += delegate { soon.Stop(); var t = Sync(); };
        }
        void Tell() { var c = Changed; if (c != null) c(); }

        // ---------- Til og fra ----------

        /// <summary>Mappen der bruges: den valgte, hvis den er en datamappe, ellers en undermappe i den.</summary>
        public static string Resolve(string chosen)
        {
            return File.Exists(Path.Combine(chosen, MetaName)) || Path.GetFileName(chosen).Equals(SubFolder, StringComparison.OrdinalIgnoreCase) ? chosen : Path.Combine(chosen, SubFolder);
        }
        public static bool Exists(string folder) { return File.Exists(Path.Combine(folder, MetaName)); }

        /// <summary>Kobler til en mappe. Kaster CryptographicException ved forkert adgangskode.</summary>
        public async Task Connect(string folder, string password)
        {
            while (busy) await Task.Delay(100);
            busy = true;
            State s;
            try
            {
                s = await Task.Run(() =>
                {
                    string file = Path.Combine(folder, MetaName);
                    Meta m; byte[] key;
                    if (File.Exists(file))
                    {
                        m = Store.FromJson<Meta>(File.ReadAllBytes(file));
                        if (m == null || m.Format != Kind || m.Id == null || m.Salt == null || m.Key == null || m.Rounds < 1 || m.Rounds > 20000000) throw new InvalidDataException("Mappens nøglefil kan ikke læses.");
                        key = Seal.Open(Seal.FromPassword(password, Convert.FromBase64String(m.Salt), m.Rounds), "noegle", Convert.FromBase64String(m.Key));
                    }
                    else
                    {
                        Directory.CreateDirectory(folder);
                        if (Directory.GetFiles(folder, "*.scd").Length > 0) throw new InvalidDataException("Nøglefilen mangler i mappen. Vent, til OneDrive er færdig med at synkronisere, og prøv igen.");
                        byte[] salt = Seal.Random(16); key = Seal.Random(64);
                        m = new Meta { Id = Guid.NewGuid().ToString("N"), Salt = Convert.ToBase64String(salt), Rounds = Rounds, Key = Convert.ToBase64String(Seal.Lock(Seal.FromPassword(password, salt, Rounds), "noegle", key)) };
                        Store.WriteAtomic(file, Store.ToJson(m));
                    }
                    return new State { Folder = folder, Id = m.Id, Key = Convert.ToBase64String(key), Meta = Merge.J(m) };
                });
                Store.WriteAtomic(stateFile, Store.Encrypt(s));
                state = s; stamp = null; dirty = true; Problem = null; Synced = null;
            }
            finally { busy = false; }
            await Sync();
        }

        /// <summary>Stopper. Både pc'ens kopi og mappen bliver liggende.</summary>
        public void Disconnect() { File.Delete(stateFile); state = null; Problem = null; Synced = null; soon.Stop(); Tell(); }

        // ---------- Synkronisering ----------

        public async Task Sync()
        {
            if (state == null || busy) return;
            busy = true;
            var s = state;
            try
            {
                bool changed = dirty; string seen = stamp;
                var r = await Task.Run(() => Read(s, changed ? null : seen));
                if (r != null && state == s)
                {
                    dirty = false;
                    var p = Apply(s, r);
                    await Task.Run(() => Write(s, r, p));
                    Done(s, p);
                }
                Problem = null; Synced = DateTime.Now;
            }
            catch (ChangedMeanwhile) { dirty = true; }
            catch (Exception ex) { Fail(ex); }
            finally { busy = false; }
            Tell();
            if (dirty && Problem == null) { soon.Stop(); soon.Start(); }
        }

        /// <summary>Et sidste forsøg ved lukning. Når det ikke, sker det ved næste start.</summary>
        public void Finish()
        {
            if (state == null || busy || !dirty) return;
            try
            {
                var read = Task.Run(() => Read(state, null));
                if (!read.Wait(3000) || read.Result == null) return;
                var p = Apply(state, read.Result);
                if (Task.Run(() => Write(state, read.Result, p)).Wait(3000)) Done(state, p);
            }
            catch (Exception) { }
        }

        void Fail(Exception ex)
        {
            dirty = true;
            Problem = ex is CryptographicException || ex is SerializationException ? "En fil i datamappen kan ikke læses. Hent en tidligere version af den i OneDrive."
                : ex is DirectoryNotFoundException ? "Datamappen kan ikke findes. Dine ting gemmes på pc'en imens."
                : ex is InvalidDataException ? ex.Message
                : "Datamappen kan ikke nås lige nu. Dine ting gemmes på pc'en imens.";
        }

        static string StampOf(string folder)
        {
            return string.Join("|", new DirectoryInfo(folder).GetFiles().Where(f => f.Extension == ".scd" || f.Name == MetaName).OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name + f.Length + f.LastWriteTimeUtc.Ticks));
        }

        /// <summary>Læser og låser op. Null hvis intet er ændret siden sidst.</summary>
        static Remote Read(State s, string seen)
        {
            if (!Directory.Exists(s.Folder)) throw new DirectoryNotFoundException();
            var r = new Remote { Stamp = StampOf(s.Folder) };
            if (seen != null && seen == r.Stamp) return null;
            string meta = Path.Combine(s.Folder, MetaName);
            if (!File.Exists(meta)) Store.WriteAtomic(meta, Encoding.UTF8.GetBytes(s.Meta));
            else
            {
                var m = Store.FromJson<Meta>(File.ReadAllBytes(meta));
                if (m == null || m.Id != s.Id) throw new InvalidDataException("Mappen er oprettet på ny med en anden kode. Vælg den igen under Datamappe i Indstillinger.");
            }
            byte[] key = Convert.FromBase64String(s.Key);
            Load(s, r, key, "kunder", r.Customers); Load(s, r, key, "noter", r.Notes); Load(s, r, key, "gemte", r.Items);
            return r;
        }
        static void Load<T>(State s, Remote r, byte[] key, string name, List<List<T>> into)
        {
            string file = Path.Combine(s.Folder, name + ".scd");
            byte[] raw = File.Exists(file) ? File.ReadAllBytes(file) : null;
            r.Raw[name] = raw;
            into.Add(raw == null ? null : Parse<T>(key, name, raw));
            // Har to pc'er skrevet samtidig, lægger OneDrive den ene ved siden af, fx kunder-PC2.scd.
            foreach (string copy in Directory.GetFiles(s.Folder, name + "-*.scd"))
                try { into.Add(Parse<T>(key, name, File.ReadAllBytes(copy))); r.Copies.Add(copy); }
                catch (CryptographicException) { }
        }
        static List<T> Parse<T>(byte[] key, string name, byte[] raw) { return Store.FromJson<List<T>>(Seal.Open(key, name, raw)).Where(x => x != null).ToList(); }
        static List<T> Base<T>(string json) { return json == null ? null : Store.FromJson<List<T>>(Encoding.UTF8.GetBytes(json)); }

        static List<T> Fold<T>(List<T> old, List<T> mine, List<List<T>> theirs, Func<List<T>, List<T>, List<T>, List<T>> merge)
        {
            // En manglende fil er ikke en sletning; OneDrive er måske ikke færdig.
            foreach (var t in theirs) if (t != null) mine = merge(old, mine, t);
            return merge(mine, mine, mine);
        }

        /// <summary>Fletter og gemmer på pc'en. Skal gemmes, før det bliver det nye fælles udgangspunkt, ellers kan et nedbrud ligne en sletning.</summary>
        Plan Apply(State s, Remote r)
        {
            // Kunne pc'ens egen kopi ikke læses ved start, ligner det, at alt er slettet. Så må der kun lægges sammen.
            var oldCustomers = sure || customers.Loaded ? Base<Customer>(s.Customers) : null;
            var p = new Plan
            {
                Customers = Fold(oldCustomers, customers.Snapshot(), r.Customers, Merge.Customers),
                Notes = Fold(sure || notes.Loaded ? Base<Note>(s.Notes) : null, notes.Snapshot(), r.Notes, Merge.Notes),
                Items = Fold(sure || store.Loaded ? Base<ClipItem>(s.Items) : null, store.Snapshot(), r.Items, Merge.Items)
            };
            customers.Replace(p.Customers); notes.Replace(p.Notes); store.Replace(p.Items);
            customers.Flush(); notes.Flush(); if (store.Dirty) store.Save();
            dirty = false; // Replace er ikke brugerens rettelse
            soon.Stop();
            p.Gone = Images(oldCustomers).Except(Images(p.Customers)).ToList();
            return p;
        }
        static IEnumerable<string> Images(List<Customer> l) { return (l ?? new List<Customer>()).SelectMany(c => c.Facts).Select(f => f.Image).Where(i => i != null && ImageId.IsMatch(i)).Distinct(); }

        void Write(State s, Remote r, Plan p)
        {
            byte[] key = Convert.FromBase64String(s.Key);
            string images = Path.Combine(s.Folder, "billeder");
            var missing = false;
            // Billederne først, så en anden pc aldrig ser en kunde uden sine billeder.
            foreach (string id in Images(p.Customers))
            {
                string file = Path.Combine(images, id + ".scd");
                bool there = File.Exists(file), here = customers.HasImage(id);
                if (here && !there) { var b = customers.LoadImage(id); if (b != null) { Directory.CreateDirectory(images); Store.WriteAtomic(file, Seal.Lock(key, id, b)); } }
                else if (there && !here) { customers.PutImage(id, Seal.Open(key, id, File.ReadAllBytes(file))); missing = true; }
            }
            Put(s, r, key, "kunder", r.Customers[0], p.Customers); Put(s, r, key, "noter", r.Notes[0], p.Notes); Put(s, r, key, "gemte", r.Items[0], p.Items);
            foreach (string c in r.Copies) File.Delete(c);
            foreach (string id in p.Gone) File.Delete(Path.Combine(images, id + ".scd")); // fejler ikke, hvis filen allerede er væk
            stamp = StampOf(s.Folder);
            if (missing) customers.ImagesArrived = true;
        }
        static void Put<T>(State s, Remote r, byte[] key, string name, List<T> there, List<T> merged)
        {
            if (there != null && Merge.J(there) == Merge.J(merged)) return;
            string file = Path.Combine(s.Folder, name + ".scd");
            byte[] now = File.Exists(file) ? File.ReadAllBytes(file) : null, before = r.Raw[name];
            if (!(now == null ? before == null : before != null && now.SequenceEqual(before))) throw new ChangedMeanwhile();
            Store.WriteAtomic(file, Seal.Lock(key, name, Store.ToJson(merged)));
        }

        void Done(State s, Plan p)
        {
            if (state != s) return;
            string c = Merge.J(p.Customers), n = Merge.J(p.Notes), i = Merge.J(p.Items);
            if (c != s.Customers || n != s.Notes || i != s.Items)
            {
                s.Customers = c; s.Notes = n; s.Items = i;
                Store.WriteAtomic(stateFile, Store.Encrypt(s));
            }
            sure = true;
            customers.ShowImages();
        }
    }

    /// <summary>Vinduet Datamappe.</summary>
    public static class VaultDialog
    {
        public static void Open(App app, Window owner)
        {
            var w = Ui.Load<Window>("Vault.xaml");
            w.Owner = owner; Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            var v = app.Vault;
            var path = w.Get<TextBox>("Folder"); var pw = w.Get<PasswordBox>("Pw"); var pw2 = w.Get<PasswordBox>("Pw2"); var err = w.Get<TextBlock>("Error"); var ok = w.Get<Button>("Ok");
            var state = w.Get<TextBlock>("State"); var off = w.Get<Button>("Off"); var now = w.Get<Button>("Now");
            bool working = false;

            Func<string> target = () => { string p = path.Text.Trim().Trim('"').TrimEnd('\\'); return p == "" || p.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(p) ? null : Vault.Resolve(p); };
            Action show = () =>
            {
                w.Get<StackPanel>("Setup").Show(!v.On); w.Get<StackPanel>("Running").Show(v.On);
                ok.Show(!v.On); off.Show(v.On); now.Show(v.On);
                w.Get<Button>("Cancel").Content = v.On ? "Luk" : "Annullér";
                w.Get<TextBlock>("Where").Text = v.Folder;
                state.Text = v.Problem ?? (v.Synced.HasValue ? "Alt er gemt i mappen. Sidst tjekket kl. " + v.Synced.Value.ToString("HH:mm") + "." : "Gemmer...");
                state.Foreground = (System.Windows.Media.Brush)Application.Current.Resources[v.Problem != null ? "Amber" : "Muted"];
                string t = target();
                bool known = t != null && Vault.Exists(t);
                w.Get<StackPanel>("Repeat").Show(!known);
                w.Get<TextBlock>("PwTitle").Text = known ? "Adgangskoden til datamappen" : "Vælg en adgangskode (mindst 10 tegn)";
                w.Get<TextBlock>("Found").Text = known ? "Her ligger allerede en datamappe. Den lægges sammen med det, du har på denne pc." : t == null ? "" : "Der oprettes en mappe: " + t;
                ok.Content = working ? "Låser op..." : known ? "Hent og brug" : "Opret datamappe";
                ok.IsEnabled = now.IsEnabled = !working;
            };
            foreach (string name in new[] { "OneDriveCommercial", "OneDrive" })
            {
                string od = Environment.GetEnvironmentVariable(name);
                if (path.Text == "" && !string.IsNullOrEmpty(od) && Directory.Exists(od)) path.Text = od;
            }
            path.TextChanged += delegate { show(); };
            w.Get<Button>("Pick").Click += delegate
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Vælg en mappe, der kun er din, fx i OneDrive.", ShowNewFolderButton = true })
                {
                    if (Directory.Exists(path.Text)) d.SelectedPath = path.Text;
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) path.Text = d.SelectedPath;
                }
            };
            ok.Click += async delegate
            {
                string t = target(), share = app.Store.Cfg.SharedFolder;
                bool known = t != null && Vault.Exists(t);
                string bad = t == null ? "Vælg en mappe på pc'en."
                    : !known && !Directory.Exists(Path.GetDirectoryName(t)) ? "Mappen findes ikke."
                    : share != "" && (t + "\\").StartsWith(share.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? "Den mappe er fælles med dine kolleger. Vælg en, der kun er din."
                    : !known && pw.Password.Length < 10 ? "Adgangskoden skal være på mindst 10 tegn."
                    : !known && pw.Password != pw2.Password ? "De to adgangskoder er ikke ens."
                    : pw.Password == "" ? "Skriv adgangskoden til datamappen." : null;
                err.Text = bad ?? ""; err.Show(bad != null);
                if (bad != null) return;
                working = true; show();
                try { await v.Connect(t, pw.Password); pw.Clear(); pw2.Clear(); }
                catch (CryptographicException) { err.Text = "Forkert adgangskode."; err.Show(true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException || ex is FormatException || ex is ArgumentException || ex is NotSupportedException)
                { err.Text = "Mappen kan ikke bruges. " + ex.Message; err.Show(true); }
                working = false; show();
            };
            now.Click += async delegate { working = true; show(); await v.Sync(); working = false; show(); };
            off.Click += delegate
            {
                if (MessageBox.Show(w, "Stop med at bruge datamappen på denne pc? Dine ting bliver både på pc'en og i mappen, men holdes ikke længere ens.", "Datamappe", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
                try { v.Disconnect(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { err.Text = ex.Message; err.Show(true); }
                show();
            };
            Action changed = () => show();
            v.Changed += changed; w.Closed += delegate { v.Changed -= changed; };
            show();
            w.ShowDialog();
        }
    }
}
