using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace SmartClipboard
{
    /// <summary>En fælles kommando eller tekst. Én læsbar JSON-fil pr. ting, så to personer sjældent rammer samme fil.</summary>
    [DataContract]
    public sealed class SharedItem
    {
        public const string Mark = "SmartClipboard/1";
        [DataMember(Order = 0)] public string Format = Mark;
        [DataMember(Order = 1)] public string Id = Guid.NewGuid().ToString("N");
        [DataMember(Order = 2)] public string Title = "";
        [DataMember(Order = 3)] public string Text = "";
        [DataMember(Order = 4)] public string Note = "";
        [DataMember(Order = 5)] public string Shell = "";
        [DataMember(Order = 6)] public string By = "";
        [DataMember(Order = 7)] public string Created = "";
        [DataMember(Order = 8)] public string ChangedBy = "";
        [DataMember(Order = 9)] public string Changed = "";
        [DataMember(Order = 10)] public string Rev = "";     // ny ved hver ændring; bruges til at opdage samtidige rettelser

        /// <summary>Filnavnet uden .json. Er det ikke lig Id, har OneDrive lavet en konfliktkopi.</summary>
        public string Key;
        public bool Conflict { get { return Key != Id; } }

        public DateTime When
        {
            get { DateTime d; return DateTime.TryParse(Changed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d) ? d.ToUniversalTime() : DateTime.UtcNow; }
        }
        public string History
        {
            get
            {
                string when = When.ToLocalTime().ToString("d. MMM 'kl.' HH:mm", new CultureInfo("da-DK"));
                return By == ChangedBy && Created == Changed ? "Delt af " + By + " " + when : "Delt af " + By + ", rettet af " + ChangedBy + " " + when;
            }
        }
    }

    public enum PutResult { Saved, ChangedByOther }

    /// <summary>
    /// Den fælles mappe. Programmet læser og skriver kun almindelige filer; OneDrive synkroniserer dem med SharePoint.
    /// Læsning sker i baggrunden, for filer der kun ligger i skyen, hentes først, når de åbnes.
    /// </summary>
    public sealed class SharedStore
    {
        const int MaxFiles = 5000, MaxBytes = 1024 * 1024;
        readonly Func<string> folder, me;
        readonly string cacheFile;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly DispatcherTimer poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) }, soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        Dictionary<string, SharedItem> items = new Dictionary<string, SharedItem>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // fil -> tid og størrelse
        FileSystemWatcher watcher;
        bool scanning, again;
        int generation;

        public event Action Changed;
        /// <summary>Null når alt er i orden.</summary>
        public string Problem { get; private set; }
        public bool Configured { get { return folder() != ""; } }

        public SharedStore(string dataFolder, Func<string> folder, Func<string> me)
        {
            this.folder = folder; this.me = me;
            cacheFile = Path.Combine(dataFolder, "faelles.dat");
            poll.Tick += delegate { Scan(); };
            soon.Tick += delegate { soon.Stop(); Scan(); };
        }

        /// <summary>Kaldes ved start, og når mappen skiftes.</summary>
        public void Open(bool folderChanged)
        {
            generation++;
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            items = new Dictionary<string, SharedItem>(StringComparer.OrdinalIgnoreCase);
            stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Problem = null; scanning = false;
            if (folderChanged) try { File.Delete(cacheFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (!Configured) { poll.Stop(); Raise(); return; }
            // Vis den seneste kopi med det samme, også uden net.
            try { if (File.Exists(cacheFile)) foreach (var i in Store.Decrypt<List<Cached>>(File.ReadAllBytes(cacheFile))) { i.Item.Key = i.Key; items[i.Key] = i.Item; } }
            catch (Exception) { }
            Raise();
            poll.Start();
            Scan();
        }

        [DataContract] sealed class Cached { [DataMember] public string Key = ""; [DataMember] public SharedItem Item = null; }

        void Watch()
        {
            if (watcher != null) return;
            try
            {
                watcher = new FileSystemWatcher(folder(), "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                FileSystemEventHandler h = delegate { ui.BeginInvoke(new Action(() => { soon.Stop(); soon.Start(); })); };
                watcher.Changed += h; watcher.Created += h; watcher.Deleted += h;
                watcher.Renamed += delegate { ui.BeginInvoke(new Action(() => { soon.Stop(); soon.Start(); })); };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException) { watcher = null; } // så klarer den faste kontrol det
        }

        sealed class Result { public Dictionary<string, SharedItem> Items; public Dictionary<string, string> Stamps; public string Problem; public bool Changed; }

        public async void Scan()
        {
            if (!Configured) return;
            if (scanning) { again = true; return; }
            scanning = true;
            int g = generation;
            string dir = folder();
            var oldItems = items; var oldStamps = stamps;
            var r = await Task.Run(() => Read(dir, oldItems, oldStamps));
            if (g != generation) return; // mappen er skiftet imens
            scanning = false;
            bool news = r.Changed || r.Problem != Problem;
            Problem = r.Problem;
            if (r.Items != null) { items = r.Items; stamps = r.Stamps; Watch(); }
            if (r.Changed) SaveCache();
            if (news) Raise();
            if (again) { again = false; Scan(); }
        }

        static Result Read(string dir, Dictionary<string, SharedItem> old, Dictionary<string, string> oldStamps)
        {
            FileInfo[] files;
            try { files = new DirectoryInfo(dir).GetFiles("*.json"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            { return new Result { Problem = "Den fælles mappe kan ikke nås. Viser den seneste kopi." }; }

            var r = new Result { Items = new Dictionary<string, SharedItem>(StringComparer.OrdinalIgnoreCase), Stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            int failed = 0;
            foreach (var f in files.Take(MaxFiles))
            {
                string key = Path.GetFileNameWithoutExtension(f.Name);
                SharedItem had; string stamp0;
                old.TryGetValue(key, out had);
                try
                {
                    string stamp = f.LastWriteTimeUtc.Ticks + "/" + f.Length;
                    if (oldStamps.TryGetValue(key, out stamp0) && stamp0 == stamp) { if (had != null) r.Items[key] = had; r.Stamps[key] = stamp; continue; }
                    if (f.Length > MaxBytes) continue;
                    var item = Parse(File.ReadAllBytes(f.FullName));
                    r.Stamps[key] = stamp;
                    if (item == null) continue; // en anden slags json-fil
                    item.Key = key;
                    r.Items[key] = item;
                    if (had == null || had.Rev != item.Rev || had.Text != item.Text) r.Changed = true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Under synkronisering eller kun i skyen uden net: behold det, vi har, og prøv igen senere.
                    if (had != null) r.Items[key] = had; else failed++;
                }
                catch (SerializationException) { if (had != null) r.Items[key] = had; }
            }
            // En konfliktkopi med samme indhold er ikke en konflikt.
            foreach (var c in r.Items.Values.Where(i => i.Conflict).ToList())
            {
                SharedItem main;
                if (r.Items.TryGetValue(c.Id, out main) && main.Text == c.Text && main.Title == c.Title && main.Note == c.Note) r.Items.Remove(c.Key);
            }
            if (r.Items.Count != old.Count || old.Keys.Any(k => !r.Items.ContainsKey(k))) r.Changed = true;
            if (failed > 0) r.Problem = failed + " fælles filer er ikke hentet fra skyen endnu.";
            return r;
        }

        public static SharedItem Parse(byte[] b)
        {
            int skip = b.Length > 2 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            SharedItem i;
            // Filen kan være halvt synkroniseret eller lavet af et andet program; alle læsefejl betyder "ikke brugbar lige nu".
            try { i = Store.FromJson<SharedItem>(b.Skip(skip).ToArray()); }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { throw new SerializationException("Filen kan ikke læses.", ex); }
            if (i == null || i.Format == null || !i.Format.StartsWith("SmartClipboard/") || string.IsNullOrWhiteSpace(i.Text) || i.Text.Length > Store.MaxChars) return null;
            Guid g;
            if (!Guid.TryParseExact(i.Id ?? "", "N", out g)) return null;
            i.Title = i.Title ?? ""; i.Note = i.Note ?? ""; i.Shell = i.Shell ?? ""; i.Rev = i.Rev ?? "";
            i.By = string.IsNullOrEmpty(i.By) ? "ukendt" : i.By; i.ChangedBy = string.IsNullOrEmpty(i.ChangedBy) ? i.By : i.ChangedBy; i.Created = i.Created ?? ""; i.Changed = i.Changed ?? "";
            return i;
        }

        /// <summary>Som rækker til listen, alfabetisk.</summary>
        public List<ClipItem> Search(string query)
        {
            var words = (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return items.Values.Select(ToRow).Where(i => words.All(w => Store.Matches(i, w))).OrderBy(i => i.Preview, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        static ClipItem ToRow(SharedItem s)
        {
            var i = new ClipItem { Id = "fælles-" + s.Key, Title = s.Title, Text = s.Text, Note = s.Note, Used = s.When, Shared = s };
            i.Classify();
            if (s.Shell == CmdRef.PlainText) { if (i.Kind == Kind.Command) i.Kind = Kind.Text; i.Shell = s.Shell; }
            else if (s.Shell == CmdRef.Ps || s.Shell == CmdRef.Cmd || s.Shell == CmdRef.Other) { i.Kind = Kind.Command; i.Shell = s.Shell; }
            return i;
        }

        string PathOf(string key) { return Path.Combine(folder(), Path.GetFileName(key) + ".json"); }

        /// <summary>Opretter eller retter. Kaster IOException, hvis mappen ikke kan skrives.</summary>
        public PutResult Put(SharedItem old, string title, string text, string note, string shell, bool overwrite)
        {
            var n = new SharedItem { Title = title.Trim(), Text = text, Note = note.Trim(), Shell = shell };
            string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            n.By = n.ChangedBy = me(); n.Created = n.Changed = now; n.Rev = Guid.NewGuid().ToString("N"); n.Key = n.Id;
            if (old != null)
            {
                n.Id = old.Id; n.Key = old.Key; n.By = old.By; n.Created = old.Created;
                if (!overwrite && File.Exists(PathOf(old.Key)))
                {
                    var there = Parse(File.ReadAllBytes(PathOf(old.Key)));
                    if (there != null && there.Rev != old.Rev) return PutResult.ChangedByOther;
                }
            }
            if (!Directory.Exists(folder())) throw new IOException("Den fælles mappe kan ikke nås lige nu.");
            File.WriteAllBytes(PathOf(n.Key), Store.ToJson(n));
            items[n.Key] = n; stamps.Remove(n.Key);
            SaveCache(); Raise(); Scan();
            return PutResult.Saved;
        }

        public void Remove(SharedItem i)
        {
            if (!Directory.Exists(folder())) throw new IOException("Den fælles mappe kan ikke nås lige nu.");
            File.Delete(PathOf(i.Key));
            items.Remove(i.Key); stamps.Remove(i.Key);
            SaveCache(); Raise();
        }

        void SaveCache()
        {
            try { Store.WriteAtomic(cacheFile, Store.Encrypt(items.Values.Select(i => new Cached { Key = i.Key, Item = i }).ToList())); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        void Raise() { var c = Changed; if (c != null) c(); }

        // ---------- Koder hører ikke til i en fælles mappe ----------

        static readonly Regex[] Leaks = new[] {
            @"-(?:\w*password|pwd|pass|clientsecret|secret|token|apikey|accesskey)[\s:=]+(?![\s{$(@-])\S+",
            @"ConvertTo-SecureString\s+(?:-String\s+)?[""'](?!\{)[^""']+[""']",
            @"\bnet\s+user\s+\S+\s+(?![/*{%$])\S+",
            @"/user:\S+\s+(?![/{*%$])\S+",
            @"/p(?:ass(?:word)?)?:(?![{%$])\S+",
            @"\b(?:password|passwd|pwd|secret|token|api[_-]?key|kode|adgangskode|kodeord)\s*[:=]\s*[""']?(?![\s{$<*%""'])\S{3,}",
        }.Select(p => new Regex(p, RegexOptions.IgnoreCase)).ToArray();

        public static bool MayContainPassword(string text)
        {
            return Leaks.Any(r => r.IsMatch(text)) ||
                Regex.Split(text, @"\s+").Any(t => { t = t.Trim('"', '\'', ',', ';', '(', ')'); return t.IndexOf('{') < 0 && t.IndexOf('$') != 0 && Detector.Detect(t) == Kind.Secret; });
        }
    }
}
