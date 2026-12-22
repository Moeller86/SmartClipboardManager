using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartClipboard
{
    /// <summary>Én oplysning, fx Printer / IP-adresse / 192.168.1.50.</summary>
    [DataContract]
    public sealed class Fact
    {
        [DataMember] public string Topic = "";
        [DataMember] public string Label = "";
        [DataMember] public string Value = "";
        [DataMember] public bool Hidden;
        [DataMember] public string Image;        // navnet på en krypteret billedfil, ellers null
        [DataMember] public DateTime Added = DateTime.UtcNow;
    }

    [DataContract]
    public sealed class Customer
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "";
        [DataMember] public List<Fact> Facts = new List<Fact>();
        [DataMember] public DateTime Started = DateTime.UtcNow;
        [DataMember] public DateTime Used = DateTime.UtcNow;
        [DataMember] public DateTime? Done;
        [DataMember] public string Note;         // fri tekst til en selv; null i mapper fra før 0.15
        [DataMember] public bool NoteToWord;

        public IEnumerable<IGrouping<string, Fact>> Topics
        {
            get { return Facts.GroupBy(f => f.Topic.Trim(), StringComparer.CurrentCultureIgnoreCase); }
        }
    }

    /// <summary>Midlertidige kundemapper. Krypteret med Windows DPAPI som resten.</summary>
    public sealed class CustomerStore
    {
        public const int KeepDoneDays = 30, RemindDays = 7;
        readonly string file, pictures;
        readonly List<Customer> all = new List<Customer>();
        public event Action Changed;
        public string LoadProblem { get; private set; }
        public bool Loaded { get; private set; }
        public string LastTopic = "";

        public CustomerStore(string folder)
        {
            file = Path.Combine(folder, "kunder.dat");
            pictures = Path.Combine(folder, "kundebilleder");
            if (!File.Exists(file)) return;
            try { all.AddRange(Store.Decrypt<List<Customer>>(File.ReadAllBytes(file)).Where(c => c != null)); RemoveOrphans(); Loaded = true; }
            catch (Exception)
            {
                string bad = Path.Combine(folder, "kunder-ulaeselig-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dat");
                try { File.Move(file, bad); LoadProblem = "Kundemapperne kunne ikke læses. Filen er beholdt som " + Path.GetFileName(bad) + "."; }
                catch (IOException) { LoadProblem = "Kundemapperne kunne ikke læses."; }
            }
        }

        /// <summary>Åbne først, senest brugte øverst.</summary>
        public IEnumerable<Customer> All { get { return all.OrderBy(c => c.Done.HasValue).ThenByDescending(c => c.Used); } }

        public List<Customer> Search(string q)
        {
            const StringComparison C = StringComparison.CurrentCultureIgnoreCase;
            var words = (q ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return All.Where(c => words.All(w => c.Name.IndexOf(w, C) >= 0 || (c.Note ?? "").IndexOf(w, C) >= 0 ||
                c.Facts.Any(f => f.Topic.IndexOf(w, C) >= 0 || f.Label.IndexOf(w, C) >= 0 || !f.Hidden && f.Value.IndexOf(w, C) >= 0))).ToList();
        }

        static string[] Words(string q) { return (q ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }
        static bool Has(string s, string w) { return s.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0; }
        static bool Has(Fact f, string w) { return Has(f.Topic, w) || Has(f.Label, w) || !f.Hidden && Has(f.Value, w); }

        public List<Customer> ByName(string q)
        {
            var words = Words(q);
            return All.Where(c => words.All(w => Has(c.Name, w))).ToList();
        }

        /// <summary>Oplysninger på tværs af kunder, fx "bager printer". Mindst ét ord skal passe på selve oplysningen.</summary>
        public List<KeyValuePair<Customer, Fact>> FindFacts(string q)
        {
            var words = Words(q);
            return All.SelectMany(c => InOrder(c).Where(f => words.Any(w => Has(f, w)) && words.All(w => Has(f, w) || Has(c.Name, w)))
                .Select(f => new KeyValuePair<Customer, Fact>(c, f))).Take(50).ToList();
        }
        public static List<Fact> FactsOf(Customer c, string q)
        {
            var words = Words(q);
            return InOrder(c).Where(f => words.All(w => Has(f, w))).ToList();
        }
        /// <summary>Alle oplysninger, med noten først.</summary>
        static IEnumerable<Fact> InOrder(Customer c)
        {
            var facts = c.Topics.SelectMany(g => g);
            return string.IsNullOrWhiteSpace(c.Note) ? facts : new[] { new Fact { Topic = "", Label = "Note", Value = c.Note.Trim(), Added = c.Used } }.Concat(facts);
        }

        bool dirty;
        /// <summary>En note er rettet og skal gemmes med Flush.</summary>
        public event Action Pending;
        public void SetNote(Customer c, string text, bool toWord)
        {
            if ((c.Note ?? "") == text && c.NoteToWord == toWord) return;
            c.Note = text; c.NoteToWord = toWord; dirty = true;
            var p = Pending; if (p != null) p();
        }
        public void Flush() { if (dirty) Write(); }
        void Write() { Store.WriteAtomic(file, Store.Encrypt(all)); dirty = false; }

        public Customer Get(string name)
        {
            name = name.Trim();
            var c = all.FirstOrDefault(x => x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
            if (c == null) all.Add(c = new Customer { Name = name });
            return c;
        }

        /// <summary>Tilføjer, eller retter/flytter en eksisterende oplysning.</summary>
        public Customer Put(string customer, Fact f, Fact replaces)
        {
            var c = Get(customer);
            var old = replaces == null ? null : all.FirstOrDefault(x => x.Facts.Contains(replaces));
            if (old == c) c.Facts[c.Facts.IndexOf(replaces)] = f;
            else { if (old != null) old.Facts.Remove(replaces); c.Facts.Add(f); }
            c.Used = DateTime.UtcNow; c.Done = null; // nye oplysninger skal også dokumenteres
            LastTopic = f.Topic;
            Save();
            return c;
        }

        public void Remove(Customer c, Fact f) { c.Facts.Remove(f); Save(); RemoveOrphans(); }
        public void Remove(Customer c) { all.Remove(c); Save(); RemoveOrphans(); }

        // ---------- Billeder: én krypteret fil pr. billede ----------

        public string SaveImage(byte[] data)
        {
            Directory.CreateDirectory(pictures);
            string id = Guid.NewGuid().ToString("N");
            Store.WriteAtomic(Path.Combine(pictures, id + ".dat"), Store.EncryptBytes(data));
            return id;
        }
        public byte[] LoadImage(string id)
        {
            try { return Store.DecryptBytes(File.ReadAllBytes(Path.Combine(pictures, Path.GetFileName(id) + ".dat"))); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.Cryptography.CryptographicException) { return null; }
        }
        // ---------- Til datamappen ----------

        public List<Customer> Snapshot() { return Store.FromJson<List<Customer>>(Store.ToJson(all)); }
        /// <summary>Sætter alle kunder. Dem, der findes i forvejen, rettes på stedet, så et åbent vindue ikke mister dem.</summary>
        public void Replace(List<Customer> to)
        {
            if (Merge.J(all) == Merge.J(to)) return;
            var next = new List<Customer>();
            foreach (var n in to)
            {
                var c = all.FirstOrDefault(x => x.Id == n.Id);
                if (c == null) { next.Add(n); continue; }
                var facts = new List<Fact>();
                foreach (var f in n.Facts)
                {
                    var o = c.Facts.FirstOrDefault(x => Merge.SameFact(x, f) && !facts.Contains(x));
                    if (o == null) { facts.Add(f); continue; }
                    o.Topic = f.Topic; o.Label = f.Label; o.Value = f.Value; o.Hidden = f.Hidden; o.Image = f.Image;
                    facts.Add(o);
                }
                c.Name = n.Name; c.Facts = facts; c.Started = n.Started; c.Used = n.Used; c.Done = n.Done; c.Note = n.Note; c.NoteToWord = n.NoteToWord;
                next.Add(c);
            }
            all.Clear(); all.AddRange(next);
            Save(); RemoveOrphans();
        }
        public bool HasImage(string id) { return File.Exists(Path.Combine(pictures, id + ".dat")); }
        public void PutImage(string id, byte[] data) { Directory.CreateDirectory(pictures); Store.WriteAtomic(Path.Combine(pictures, id + ".dat"), Store.EncryptBytes(data)); }
        /// <summary>Der er hentet billeder i baggrunden, som skal vises.</summary>
        public volatile bool ImagesArrived;
        public void ShowImages() { if (!ImagesArrived) return; ImagesArrived = false; var e = Changed; if (e != null) e(); }

        /// <summary>Sletter billeder, som ingen kunde bruger mere. Kaldes kun, når listen er læst korrekt.</summary>
        void RemoveOrphans()
        {
            if (!Directory.Exists(pictures)) return;
            var used = new HashSet<string>(all.SelectMany(c => c.Facts).Where(f => f.Image != null).Select(f => f.Image));
            foreach (string f in Directory.GetFiles(pictures))
                if (!used.Contains(Path.GetFileNameWithoutExtension(f)))
                    try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public void ToggleDone(Customer c) { c.Done = c.Done.HasValue ? (DateTime?)null : DateTime.UtcNow; Save(); }

        /// <summary>Bytter plads med naboen under samme emne.</summary>
        public void Move(Customer c, Fact f, int by)
        {
            var same = c.Topics.First(g => g.Contains(f)).ToList();
            int at = same.IndexOf(f) + by;
            if (at < 0 || at >= same.Count) return;
            int a = c.Facts.IndexOf(f), b = c.Facts.IndexOf(same[at]);
            c.Facts[a] = same[at]; c.Facts[b] = f;
            Save();
        }

        public void Purge()
        {
            if (all.RemoveAll(c => c.Done.HasValue && DateTime.UtcNow - c.Done.Value > TimeSpan.FromDays(KeepDoneDays)) > 0) { Save(); RemoveOrphans(); }
        }

        void Save()
        {
            Write();
            var e = Changed; if (e != null) e();
        }

        // ---------- Forslag i vinduet ----------

        public static readonly string[] CommonTopics = { "Printer", "Netværk", "Wifi", "Server", "Firewall", "NAS", "Brugere", "Microsoft 365" };

        public static readonly string[] PictureLabels = { "Skærmbillede", "Typeskilt", "Placering", "Rackskab", "Opsætning", "Kabling" };

        public static string[] LabelsFor(Kind k, string value)
        {
            switch (k)
            {
                case Kind.Ip: return new[] { "IP-adresse", "Gateway", "WAN-IP", "DNS" };
                case Kind.Mac: return new[] { "MAC-adresse" };
                case Kind.Url: return new[] { "Adresse", "Login-side" };
                case Kind.Email: return new[] { "Mail", "Brugernavn" };
                case Kind.Domain: return new[] { "Domæne", "Navn" };
                case Kind.Host: return new[] { "Computernavn", "Navn" };
                case Kind.Path: return new[] { "Sti" };
                case Kind.Guid: return new[] { "Tenant-id", "Id" };
                case Kind.Secret: return new[] { "Adgangskode", "Kode", "Wifi-kode" };
                case Kind.Command: return new[] { "Kommando" };
                default:
                    return value.Length > 60 ? new[] { "Note", "Beskrivelse" } : new[] { "Kode", "Brugernavn", "Serienummer", "Model", "Placering", "Note" };
            }
        }

        // ---------- Til Word ----------

        public static string ToText(Customer c)
        {
            var sb = new StringBuilder();
            foreach (var g in c.Topics)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine(g.Key == "" ? "Andet" : g.Key);
                foreach (var f in g) sb.AppendLine(f.Image != null ? "[Billede: " + f.Label + "]" : f.Label + ":\t" + f.Value);
            }
            if (c.NoteToWord && !string.IsNullOrWhiteSpace(c.Note))
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine("Noter").AppendLine(c.Note.Trim());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
