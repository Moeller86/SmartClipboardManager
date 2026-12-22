using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SmartClipboard
{
    public sealed class LookupResult
    {
        public string Display;   // vises for brugeren
        public string Note;      // kan gemmes som beskrivelse; null hvis intet blev fundet
    }

    /// <summary>
    /// Genkender kommandoer og forklarer dem. Et indbygget opslag (ui\commands.gz) bruges først og virker uden net.
    /// Ved onlineopslag sendes kun kommandoens navn, aldrig parametre, servernavne eller resten af teksten.
    /// </summary>
    public static class CmdRef
    {
        public const string Ps = "ps", Cmd = "cmd", Other = "shell", PlainText = "tekst";

        sealed class Entry { public string Name, Text, Url; public char Type; }
        static readonly Lazy<Dictionary<string, List<Entry>>> Ref = new Lazy<Dictionary<string, List<Entry>>>(LoadRef);

        static Dictionary<string, List<Entry>> LoadRef()
        {
            var d = new Dictionary<string, List<Entry>>(StringComparer.OrdinalIgnoreCase);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.commands.gz"))
            using (var z = new GZipStream(s, CompressionMode.Decompress))
            using (var r = new StreamReader(z, Encoding.UTF8))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    var p = line.Split('\t');
                    if (p.Length != 4) continue;
                    List<Entry> l;
                    if (!d.TryGetValue(p[0], out l)) d[p[0]] = l = new List<Entry>(1);
                    l.Add(new Entry { Name = p[0], Type = p[1][0], Text = p[2], Url = p[3] });
                }
            }
            return d;
        }

        static Entry Find(string name, string shell)
        {
            List<Entry> l;
            if (!Ref.Value.TryGetValue(name, out l)) return null;
            char want = shell == Ps ? 'P' : shell == Cmd ? 'C' : 'L';
            return l.FirstOrDefault(e => e.Type == want) ?? l[0];
        }
        static readonly Dictionary<string, List<KeyValuePair<string, string>>> Lists = new Dictionary<string, List<KeyValuePair<string, string>>>();
        /// <summary>Alle kommandoer af én slags med forklaring.</summary>
        public static List<KeyValuePair<string, string>> All(string shell)
        {
            List<KeyValuePair<string, string>> l;
            if (Lists.TryGetValue(shell, out l)) return l;
            char want = shell == Ps ? 'P' : shell == Cmd ? 'C' : 'L';
            // Graph, ADSync og lignende står ikke i opslaget, men har et dansk navn.
            var extra = shell == Ps ? Namer.Names.Where(n => n.IndexOf('-') > 0 && !Has(n, 'P')).Select(n => new KeyValuePair<string, string>(n, "")) : new KeyValuePair<string, string>[0];
            return Lists[shell] = Ref.Value.Values.SelectMany(x => x).Where(e => e.Type == want && Regex.IsMatch(e.Name, @"^[A-Za-z][\w.\-]+\z")).Select(e => new KeyValuePair<string, string>(e.Name, e.Text)).Concat(extra).OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }
        static bool Has(string name, char type) { List<Entry> l; return Ref.Value.TryGetValue(name, out l) && l.Any(e => e.Type == type); }

        // ---------- Genkendelse ----------

        static readonly Regex Prompt = new Regex(@"^\s*(?:PS(?: [A-Za-z]:\\[^>\r\n]*)?>+|[A-Za-z]:\\[^>\r\n]*>|\$ |[\w.\-]+@[\w.\-]+:[^\s$#]*[$#] )\s*");
        const string Verbs = "Add|Approve|Assert|Backup|Block|Checkpoint|Clear|Close|Compare|Complete|Compress|Confirm|Connect|Convert|ConvertFrom|ConvertTo|Copy|Debug|Deny|Disable|Disconnect|Dismount|Edit|Enable|Enter|Exit|Expand|Export|Find|ForEach|Format|Get|Grant|Group|Import|Initialize|Install|Invoke|Join|Limit|Lock|Measure|Merge|Mount|Move|New|Open|Optimize|Out|Ping|Pop|Protect|Publish|Push|Read|Receive|Redo|Register|Remove|Rename|Repair|Request|Reset|Resize|Resolve|Restart|Restore|Resume|Revoke|Save|Search|Select|Send|Set|Show|Skip|Sort|Split|Start|Step|Stop|Submit|Suspend|Switch|Sync|Tee|Test|Trace|Unblock|Undo|Uninstall|Unlock|Unprotect|Unpublish|Unregister|Update|Use|Wait|Watch|Where|Write";
        static readonly Regex Cmdlet = new Regex(@"(?<![\p{L}0-9_\-.\\/])(?:" + Verbs + @")-[A-Za-z][A-Za-z0-9]{2,}(?![\p{L}0-9_\-])", RegexOptions.IgnoreCase);
        static readonly HashSet<string> Everyday = Words("append assign at attrib break call cd change choice clip color comp compact convert copy date default del detail dir echo edit erase exit expand expose extract filter find for format gain goto help hostname if import inactive label list lodctr mode more mount move net offline online open path pause ping popd print prompt pushd query recover refresh rem remove rename repair replace reset retain sc select set shift shrink sort start time timeout title tree type undo ver verify vol wait where writer");
        static readonly HashSet<string> Strong = Words("sudo apt apt-get systemctl journalctl winget choco netsh");
        static readonly HashSet<string> NetSub = Words("user use share start stop localgroup group view time accounts session statistics config computer file");
        static HashSet<string> Words(string s) { return new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase); }

        public static string StripPrompt(string text) { return string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Select(l => Prompt.Replace(l, ""))).Replace("\n", Environment.NewLine); }
        public static bool HasPrompt(string text) { return Prompt.IsMatch(text); }

        /// <summary>"ps", "cmd" eller "shell" hvis teksten er en kommando, ellers null.</summary>
        public static string ShellOf(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string script = ScriptShell(text);
            if (script != null) return script;
            if (text.Length > 20000) return null;
            string line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("#") && !l.StartsWith("::") && !l.StartsWith("REM ", StringComparison.OrdinalIgnoreCase));
            if (line == null) return null;
            bool prompt = Prompt.IsMatch(line), psPrompt = line.StartsWith("PS ") || line.StartsWith("PS>");
            line = Prompt.Replace(line, "");
            if (line.Length == 0) return null;

            var m = Cmdlet.Match(line);
            if (m.Success && line[0] == '$') return Ps;
            if (m.Success && m.Index == 0)
            {
                bool upper = char.IsUpper(m.Value[m.Value.IndexOf('-') + 1]);
                if (Has(m.Value, 'P') || upper || Regex.IsMatch(line, @"\s-[A-Za-z]|\|")) return Ps;
            }
            if (psPrompt) return Ps;

            var tok = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string name = Regex.Replace(tok[0], @"\.exe\z", "", RegexOptions.IgnoreCase), second = tok.Length > 1 ? tok[1] : "";
            if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9_.\-]*\z")) return null;
            bool win = Has(name, 'C'), other = Has(name, 'L') && name == name.ToLowerInvariant();
            string shell = win ? Cmd : Other;
            if (prompt && (win || other)) return shell;
            if (Strong.Contains(name)) return second != "" && name == name.ToLowerInvariant() ? shell : null;
            if (name.Equals("net", StringComparison.OrdinalIgnoreCase)) return NetSub.Contains(second) ? Cmd : null;
            if (win && name.Length >= 3 && !Everyday.Contains(name) && (tok.Length == 1 || Evidence(tok) || !Regex.IsMatch(line, @"[.!?,]\z") && tok.Length <= 3)) return Cmd;
            if ((win || other) && tok.Length > 1 && (Evidence(tok) || other && Has(name + "-" + second, 'L'))) return shell;
            return null;
        }

        const RegexOptions SM = RegexOptions.Multiline | RegexOptions.IgnoreCase;
        static readonly Regex
            NotOurs = new Regex(@"\A\s*(<\?|<!|<html|\{|#!)|^\s*(const|let|import .+ from|using System;|def |elif |fi\s*$|#include)", SM),
            PsSure = new Regex(@"\[CmdletBinding|^\s*#Requires\s+-|^\s*\.SYNOPSIS\b|^\s*param\s*\(\s*(\[|\$|$)|^\s*using (namespace|module) ", SM),
            CmdSure = new Regex(@"^\s*@echo off\b|%~dp0", SM);
        static readonly Regex[] PsHints = {
            new Regex(@"^\s*\$[\w:]+\s*[+]?=", SM), new Regex(@"\b(foreach|if|while)\s*\([^)\n]*\$", SM), new Regex(@"\b[A-Z][a-z]+-[A-Z][A-Za-z]{2,}\b", RegexOptions.Multiline),
            new Regex(@"\s-(eq|ne|like|match|gt|lt|notlike|contains)\s", SM), new Regex(@"\$_\b|\$\(|\$env:|\$true\b|\$null\b", SM), new Regex(@"^\s*function\s+[A-Za-z]+-[A-Za-z]+", SM) };
        static readonly Regex[] CmdHints = {
            new Regex(@"^\s*@?setlocal\b", SM), new Regex(@"^\s*:\w+\s*$", SM), new Regex(@"\bgoto\s+:?\w+", SM), new Regex(@"^\s*set\s+(/[ap]\s+)?""?\w+=", SM),
            new Regex(@"\bif\s+(/i\s+)?(not\s+)?(exist|errorlevel|defined)\b", SM), new Regex(@"%\w+%", SM), new Regex(@"^\s*@?rem\s", SM) };

        /// <summary>Genkender et script på flere linjer, også når det begynder med kommentarer, param eller variabler.</summary>
        static string ScriptShell(string text)
        {
            if (text.IndexOf('\n') < 0 || NotOurs.IsMatch(text)) return null;
            if (PsSure.IsMatch(text) || PsHints.Count(r => r.IsMatch(text)) >= 2) return Ps;
            return CmdSure.IsMatch(text) || CmdHints.Count(r => r.IsMatch(text)) >= 2 ? Cmd : null;
        }

        // Tegn på at ordene er argumenter og ikke en almindelig sætning.
        static bool Evidence(string[] tok)
        {
            return tok.Skip(1).Any(t => Regex.IsMatch(t, @"^(?:--?[A-Za-z0-9?]|/[A-Za-z?]|\||>|~|\$|%\w+%)") || t.Contains("\\") || t.Contains("{") || t.Contains("://") ||
                Regex.IsMatch(t, @"^[0-9]{1,3}(?:\.[0-9]{1,3}){3}\z|^[A-Za-z0-9_\-]+(?:\.[A-Za-z0-9_\-]+)*\.[A-Za-z]{2,5}\z"));
        }

        /// <summary>Navnene på de kommandoer der indgår, højst fem.</summary>
        public static List<string> Names(string text, string shell)
        {
            string t = Regex.Replace(StripPrompt(text), @"(?m)^\s*#.*$", "");
            var found = Cmdlet.Matches(t).Cast<Match>().Select(m => m.Value).ToList();
            if (found.Count == 0)
                foreach (var part in Regex.Split(t, @"\|\|?|&&|;|\r?\n"))
                {
                    var tok = part.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    if (tok.Count > 1 && tok[0] == "sudo") tok.RemoveAt(0);
                    if (tok.Count == 0) continue;
                    string n = Regex.Replace(tok[0].Split('/', '\\').Last(), @"\.exe\z", "", RegexOptions.IgnoreCase);
                    if (!Regex.IsMatch(n, @"^[A-Za-z][A-Za-z0-9_.\-]{0,60}\z")) continue;
                    string sub = tok.Count > 1 ? n + "-" + tok[1] : null;
                    found.Add(sub != null && Regex.IsMatch(tok[1], @"^[a-z][a-z\-]*\z") && Ref.Value.ContainsKey(sub) ? sub : n);
                }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        }

        /// <summary>Den indbyggede beskrivelse af den første kommando, eller null.</summary>
        public static string OfflineText(string text, string shell)
        {
            string n = Names(text, shell).FirstOrDefault();
            var e = n == null ? null : Find(n, shell);
            return e == null ? null : e.Text;
        }

        public static string DocUrl(string text, string shell)
        {
            string n = Names(text, shell).FirstOrDefault();
            if (n == null) return null;
            var e = Find(n, shell);
            if (e != null && Detector.WebUri(e.Url) != null) return e.Url;
            return shell == Other ? "https://www.google.com/search?q=" + Uri.EscapeDataString(n + " command")
                                  : "https://learn.microsoft.com/search/?terms=" + Uri.EscapeDataString(n);
        }

        // ---------- Forklaring ----------

        public static async Task<LookupResult> ExplainAsync(string text, string shell)
        {
            var names = Names(text, shell);
            if (names.Count == 0) return new LookupResult { Display = "Jeg kan ikke finde et kommandonavn i teksten." };
            var hits = new List<KeyValuePair<string, string>>();
            var missing = new List<string>();
            bool offline = false, usedNet = false;
            foreach (string n in names)
            {
                var e = Find(n, shell);
                string d = e == null ? null : e.Text;
                if (d == null && !offline)
                {
                    try { d = await OnlineDescription(n, shell); usedNet |= d != null; }
                    catch (Exception ex) when (ex is WebException || ex is TimeoutException || ex is SerializationException) { offline = true; }
                }
                if (d != null) hits.Add(new KeyValuePair<string, string>(e == null ? n : e.Name, d)); else missing.Add(n);
            }
            string nl = Environment.NewLine;
            string note = hits.Count == 0 ? null : names.Count == 1 ? hits[0].Value : string.Join(nl, hits.Select(h => h.Key + ": " + h.Value));
            string show = string.Join(nl, hits.Select(h => h.Key + ": " + h.Value));
            if (missing.Count > 0) show += (show == "" ? "" : nl) + "Ingen beskrivelse fundet: " + string.Join(", ", missing) + (offline ? ". Kunne ikke komme på nettet." : ".");
            if (usedNet) show += nl + "(delvist hentet online)";
            return new LookupResult { Display = show, Note = note };
        }

        static async Task<string> OnlineDescription(string name, string shell)
        {
            string page = await TldrPage(name, shell);
            if (page != null) { string d = TldrText(page); if (d != "") return d; }
            return shell == Other ? null : await LearnDescription(name);
        }

        public static async Task<LookupResult> ExamplesAsync(string text, string shell)
        {
            string n = Names(text, shell).FirstOrDefault();
            if (n == null) return new LookupResult { Display = "Jeg kan ikke finde et kommandonavn i teksten." };
            string page;
            try { page = await TldrPage(n, shell); }
            catch (Exception ex) when (ex is WebException || ex is TimeoutException) { return new LookupResult { Display = "Kunne ikke hente eksempler. Tjek netforbindelsen." }; }
            if (page == null) return new LookupResult { Display = "Ingen eksempler fundet for " + n + ". Prøv Dokumentation." };
            string body = FormatExamples(page);
            return new LookupResult { Display = body + Environment.NewLine + Environment.NewLine + "Kilde: tldr-pages (CC BY 4.0)", Note = null };
        }

        public static string TldrText(string page)
        {
            var l = page.Replace("\r", "").Split('\n').Where(x => x.StartsWith("> ")).Select(x => x.Substring(2).Replace("`", "").Trim());
            return string.Join(" ", l.Where(x => !Regex.IsMatch(x, "^(More information|See also|Note:|Homepage)")).Take(2));
        }
        public static string FormatExamples(string page)
        {
            var sb = new List<string>();
            foreach (string l in page.Replace("\r", "").Split('\n'))
            {
                if (l.StartsWith("- ")) sb.Add((sb.Count > 0 ? Environment.NewLine : "") + l.Substring(2).Replace("[", "").Replace("]", ""));
                else if (l.StartsWith("`") && l.TrimEnd().EndsWith("`")) sb.Add("    " + Regex.Replace(l.Trim().Trim('`'), @"\{\{(.*?)\}\}", "<$1>"));
            }
            return string.Join(Environment.NewLine, sb);
        }

        static async Task<string> TldrPage(string name, string shell)
        {
            string file = Uri.EscapeDataString(name.ToLowerInvariant());
            foreach (string p in shell == Other ? new[] { "common", "linux", "windows" } : new[] { "windows", "common" })
            {
                string s = await Download("https://raw.githubusercontent.com/tldr-pages/tldr/main/pages/" + p + "/" + file + ".md");
                if (s != null) return s;
            }
            return null;
        }

        [DataContract] sealed class LearnHit { [DataMember(Name = "title")] public string Title = null; [DataMember(Name = "description")] public string Description = null; }
        [DataContract] sealed class LearnAnswer { [DataMember(Name = "results")] public List<LearnHit> Results = null; }

        static async Task<string> LearnDescription(string name)
        {
            string s = await Download("https://learn.microsoft.com/api/search?locale=en-us&%24top=5&search=" + Uri.EscapeDataString(name));
            return s == null ? null : ParseLearn(s, name);
        }
        public static string ParseLearn(string json, string name)
        {
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var a = (LearnAnswer)new DataContractJsonSerializer(typeof(LearnAnswer)).ReadObject(ms);
                // Kun et resultat der faktisk handler om kommandoen; ellers hellere intet svar.
                var hit = a == null || a.Results == null ? null : a.Results.FirstOrDefault(r => r != null && Regex.IsMatch(r.Title ?? "", @"^" + Regex.Escape(name) + @"(?![\w\-])", RegexOptions.IgnoreCase));
                string d = hit == null || hit.Description == null ? "" : Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(hit.Description, "<[^>]+>", "")), @"\s+", " ").Trim();
                return d.Length < 10 ? null : d.Length > 500 ? d.Substring(0, 497) + "..." : d;
            }
        }

        /// <summary>Null ved 404. Kaster WebException eller TimeoutException ved netproblemer.</summary>
        static async Task<string> Download(string url)
        {
            using (var c = new WebClient { Encoding = Encoding.UTF8 })
            {
                c.Headers[HttpRequestHeader.UserAgent] = "SmartClipboard/0.12";
                if (c.Proxy != null) c.Proxy.Credentials = CredentialCache.DefaultCredentials;
                var t = c.DownloadStringTaskAsync(new Uri(url));
                if (await Task.WhenAny(t, Task.Delay(8000)) != t)
                {
                    c.CancelAsync();
                    var ignore = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    throw new TimeoutException();
                }
                try { return await t; }
                catch (WebException ex)
                {
                    var r = ex.Response as HttpWebResponse;
                    if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;
                    throw;
                }
            }
        }
    }
}
