using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SmartClipboard
{
    /// <summary>
    /// En handling gør præcis én ting: laver ny tekst, slår noget op, eller starter et program.
    /// Intet kører, før brugeren selv vælger det.
    /// </summary>
    public sealed class ToolAction
    {
        public char Key;
        public string Label;
        public Func<string> Transform;
        public Func<Task<string>> Query;
        public Action Launch;
        public Func<Task<LookupResult>> Lookup;
        public bool StaysOpen;
    }

    public static class Tools
    {
        public static List<ToolAction> For(Kind kind, string raw, string shell, Settings cfg)
        {
            var list = new List<ToolAction>();
            string s = raw.Trim();
            string host = Detector.SafeTarget(kind, s);

            switch (kind)
            {
                case Kind.Ip:
                case Kind.Domain:
                case Kind.Host:
                    if (host == null) break;
                    list.Add(Q('P', "Ping", () => PingAsync(host)));
                    list.Add(Q('D', "DNS", () => DnsAsync(host)));
                    list.Add(L('R', "RDP", () => StartSystem("mstsc.exe", "/v:" + Bracket(host))));
                    list.Add(L('S', "SSH", () => Ssh(host, cfg.SshUser)));
                    list.Add(L('W', "Åbn i browser", () => OpenWeb("https://" + Bracket(host))));
                    break;
                case Kind.Url:
                    list.Add(L('W', "Åbn i browser", () => OpenWeb(s)));
                    if (host != null)
                    {
                        list.Add(T('O', "Kun domæne", () => host));
                        list.Add(Q('P', "Ping", () => PingAsync(host)));
                        list.Add(Q('D', "DNS", () => DnsAsync(host)));
                    }
                    if (CleanUrl(s) != s) list.Add(T('R', "Fjern sporing", () => CleanUrl(s)));
                    break;
                case Kind.Email:
                    list.Add(L('M', "Ny mail", () => Process.Start("mailto:" + Uri.EscapeDataString(s).Replace("%40", "@"))));
                    if (host != null)
                    {
                        list.Add(T('O', "Kun domæne", () => host));
                        list.Add(Q('D', "DNS", () => DnsAsync(host)));
                    }
                    break;
                case Kind.Mac:
                    list.Add(T('K', "AA:BB:CC", () => Mac(s, ":", 2)));
                    list.Add(T('B', "AA-BB-CC", () => Mac(s, "-", 2)));
                    list.Add(T('C', "aabb.ccdd (Cisco)", () => Mac(s, ".", 4).ToLowerInvariant()));
                    list.Add(T('U', "Uden tegn", () => Mac(s, "", 2)));
                    break;
                case Kind.Path:
                    list.Add(L('V', "Vis i Stifinder", () => ShowInExplorer(s)));
                    list.Add(T('N', "Kun filnavn", () => s.TrimEnd('\\').Split('\\').Last()));
                    break;
                case Kind.Guid:
                    list.Add(T('S', "Små bogstaver", () => Guid.Parse(s).ToString("D")));
                    list.Add(T('U', "Uden bindestreger", () => Guid.Parse(s).ToString("N")));
                    list.Add(T('K', "Med {klammer}", () => Guid.Parse(s).ToString("B")));
                    break;
                case Kind.Command:
                    list.Add(new ToolAction { Key = 'H', Label = "Forklar", Lookup = () => CmdRef.ExplainAsync(raw, shell) });
                    list.Add(new ToolAction { Key = 'X', Label = "Eksempler online", Lookup = () => CmdRef.ExamplesAsync(raw, shell) });
                    string doc = CmdRef.DocUrl(raw, shell);
                    if (doc != null) list.Add(L('W', "Dokumentation", () => OpenWeb(doc)));
                    if (CmdRef.HasPrompt(raw)) list.Add(T('R', "Fjern prompt", () => CmdRef.StripPrompt(raw).Trim()));
                    break;
                case Kind.Text:
                    list.Add(T('S', "små", () => raw.ToLower()));
                    list.Add(T('U', "STORE", () => raw.ToUpper()));
                    list.Add(T('T', "Trim", () => string.Join(Environment.NewLine, Lines(raw).Select(x => x.Trim())).Trim()));
                    if (Lines(raw).Length > 1)
                    {
                        list.Add(T('L', "Saml til én linje", () => Regex.Replace(raw, @"\s+", " ").Trim()));
                        list.Add(T('O', "Sortér linjer", () => string.Join(Environment.NewLine, Lines(raw).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))));
                    }
                    break;
            }
            return list;
        }

        static ToolAction T(char k, string l, Func<string> f) { return new ToolAction { Key = k, Label = l, Transform = f }; }
        static ToolAction Q(char k, string l, Func<Task<string>> f) { return new ToolAction { Key = k, Label = l, Query = f }; }
        static ToolAction L(char k, string l, Action f) { return new ToolAction { Key = k, Label = l, Launch = f }; }

        static string[] Lines(string s) { return s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); }
        static string Bracket(string host) { return host.Contains(":") ? "[" + host + "]" : host; }

        public static string Mac(string s, string sep, int group)
        {
            string hex = new string(s.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
            return string.Join(sep, Enumerable.Range(0, hex.Length / group).Select(i => hex.Substring(i * group, group)));
        }

        static readonly Regex Tracking = new Regex(@"^(utm_[^=]*|fbclid|gclid|dclid|msclkid|mc_cid|mc_eid|igshid|yclid|_hsenc|_hsmi)(=|\z)", RegexOptions.IgnoreCase);
        public static string CleanUrl(string s)
        {
            int hash = s.IndexOf('#');
            string frag = hash >= 0 ? s.Substring(hash) : "", main = hash >= 0 ? s.Substring(0, hash) : s;
            int q = main.IndexOf('?');
            if (q < 0) return s;
            var parts = main.Substring(q + 1).Split('&');
            var keep = parts.Where(p => !Tracking.IsMatch(p)).ToArray();
            if (keep.Length == parts.Length) return s;
            return main.Substring(0, q) + (keep.Length > 0 ? "?" + string.Join("&", keep) : "") + frag;
        }

        // ---------- Opslag, vises i programmet ----------

        public static async Task<string> PingAsync(string host)
        {
            var sb = new StringBuilder();
            var times = new List<long>();
            const int count = 4;
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip))
            {
                try { ip = (await Dns.GetHostAddressesAsync(host)).FirstOrDefault(); } catch (SocketException) { }
                if (ip == null) return "Kan ikke finde " + host + " i DNS.";
            }
            using (var ping = new Ping())
            {
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        var r = await ping.SendPingAsync(ip, 1500);
                        if (r.Status == IPStatus.Success)
                        {
                            times.Add(r.RoundtripTime);
                            sb.AppendLine("Svar fra " + r.Address + "  " + r.RoundtripTime + " ms");
                        }
                        else sb.AppendLine(r.Status == IPStatus.TimedOut ? "Intet svar (timeout)" : "Fejl: " + r.Status);
                    }
                    catch (PingException ex)
                    {
                        return "Ping fejlede: " + ex.GetBaseException().Message;
                    }
                    if (i < count - 1) await Task.Delay(300);
                }
            }
            string head = times.Count == 0
                ? host + " svarer ikke. Den kan være slukket, eller ping er blokeret."
                : host + " svarer, " + times.Count + " af " + count + ", gennemsnit " + Math.Round(times.Average()) + " ms";
            return head + Environment.NewLine + sb.ToString().TrimEnd();
        }

        public static async Task<string> DnsAsync(string host)
        {
            try
            {
                IPAddress ip;
                if (IPAddress.TryParse(host, out ip))
                {
                    var e = await Dns.GetHostEntryAsync(ip);
                    return e.HostName == host ? "Intet navn registreret for " + host + "." : host + " hedder " + e.HostName;
                }
                var all = await Dns.GetHostAddressesAsync(host);
                return host + Environment.NewLine + string.Join(Environment.NewLine,
                    all.Select(a => (a.AddressFamily == AddressFamily.InterNetworkV6 ? "AAAA  " : "A     ") + a).Distinct());
            }
            catch (SocketException) { return "Ingen DNS-post fundet for " + host + "."; }
        }

        // ---------- Eksterne programmer ----------
        // Argumenter er altid valideret af Detector.SafeTarget/SafeUser først, så de ikke kan indeholde
        // mellemrum, anførselstegn, & eller | og ikke kan starte med '-'.

        static string Sys(string exe) { return System.IO.Path.Combine(Environment.SystemDirectory, exe); }
        static void StartSystem(string exe, string args)
        {
            Process.Start(new ProcessStartInfo(Sys(exe), args) { UseShellExecute = false });
        }

        static void Ssh(string host, string user)
        {
            string ssh = Sys(@"OpenSSH\ssh.exe");
            if (!File.Exists(ssh)) throw new InvalidOperationException("OpenSSH-klienten er ikke installeret i Windows.");
            string target = Detector.SafeUser(user) ? user + "@" + host : host;
            // cmd /k holder vinduet åbent, så en fejl kan læses.
            Process.Start(new ProcessStartInfo(Sys("cmd.exe"), "/k " + ssh + " " + target) { UseShellExecute = true });
        }

        static void OpenWeb(string url)
        {
            var u = Detector.WebUri(url);
            if (u == null) throw new InvalidOperationException("Adressen er ikke et gyldigt weblink.");
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
        }

        static void ShowInExplorer(string path)
        {
            // Markér filen frem for at åbne den, så en .exe-sti aldrig bliver kørt.
            string win = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            string arg;
            if (Directory.Exists(path)) arg = "\"" + path.TrimEnd('\\') + (path.TrimEnd('\\').EndsWith(":") ? "\\" : "") + "\"";
            else if (File.Exists(path)) arg = "/select,\"" + path + "\"";
            else throw new InvalidOperationException("Stien findes ikke, eller du har ikke adgang.");
            Process.Start(new ProcessStartInfo(win, arg) { UseShellExecute = false });
        }
    }
}
