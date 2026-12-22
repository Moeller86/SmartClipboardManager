using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace SmartClipboard
{
    public enum Kind { Text, Ip, Mac, Url, Email, Domain, Host, Path, Guid, Secret, Command }

    /// <summary>Afgør hvad en kopieret tekst er. Rene funktioner, ingen sideeffekter.</summary>
    public static class Detector
    {
        const RegexOptions O = RegexOptions.CultureInvariant;
        static readonly Regex Ipv4Rx = new Regex(@"^([0-9]{1,3}(?:\.[0-9]{1,3}){3})(?::([0-9]{1,5})|/([0-9]{1,2}))?\z", O);
        static readonly Regex MacRx = new Regex(@"^(?:[0-9A-Fa-f]{2}(?::[0-9A-Fa-f]{2}){5}|[0-9A-Fa-f]{2}(?:-[0-9A-Fa-f]{2}){5}|[0-9A-Fa-f]{4}(?:\.[0-9A-Fa-f]{4}){2}|[0-9A-Fa-f]{12})\z", O);
        static readonly Regex EmailRx = new Regex(@"^[\p{L}0-9._%+'\-]+@([\p{L}0-9\-]+(?:\.[\p{L}0-9\-]+)+)\z", O);
        static readonly Regex DomainRx = new Regex(@"^(?=.{4,253}\z)(?:[\p{L}0-9_](?:[\p{L}0-9_\-]{0,61}[\p{L}0-9])?\.)+(?:\p{L}{2,24}|xn--[A-Za-z0-9\-]{2,59})\.?\z", O);
        static readonly Regex HostRx = new Regex(@"^(?=.{4,15}\z)(?=.*[0-9])(?=.*-)[A-Z][A-Z0-9\-]*[A-Z0-9]\z", O);
        static readonly Regex PathRx = new Regex(@"^(?:[A-Za-z]:\\|\\\\[^\\/:*?""<>|\s]+\\)[^""<>|*?]*\z", O);
        static readonly Regex CprRx = new Regex(@"^([0-9]{2})([0-9]{2})[0-9]{2}-[0-9]{4}\z", O);
        static readonly Regex CardRx = new Regex(@"^[0-9](?:[ \-]?[0-9]){12,18}\z", O);
        static readonly Regex SafeHostRx = new Regex(@"^[A-Za-z0-9_](?:[A-Za-z0-9_.\-]{0,251}[A-Za-z0-9])?\z", O);
        static readonly Regex SafeUserRx = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9._\-]{0,63}\z", O);

        static readonly HashSet<string> FileExt = new HashSet<string>((
            "txt pdf doc docx xls xlsx xlsm ppt pptx csv json xml html htm css js ts cs py ps psm bat cmd exe dll msi " +
            "zip rar gz tar iso img png jpg jpeg gif svg bmp ico webp mp mkv avi log ini cfg conf yml yaml md sql eml msg pst " +
            "ost lnk reg vbs java cpp xaml sln csproj dat bak tmp evtx vhdx vmdk").Split(' '), StringComparer.OrdinalIgnoreCase);

        public static Kind Detect(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Kind.Text;
            string s = raw.Trim();
            if (s.Length > 2048 || s.IndexOfAny(new[] { '\r', '\n' }) >= 0) return CmdRef.ShellOf(s) != null ? Kind.Command : Kind.Text;

            if (IsCpr(s) || IsCard(s)) return Kind.Secret;
            if (IsMac(s)) return Kind.Mac;
            if (IpOf(s) != null) return Kind.Ip;
            Guid g;
            if (s.Length >= 36 && Guid.TryParse(s, out g)) return Kind.Guid;
            if (EmailRx.IsMatch(s)) return Kind.Email;
            if (WebUri(s) != null) return Kind.Url;
            if (PathRx.IsMatch(s)) return Kind.Path;
            if (DomainRx.IsMatch(s) && !FileExt.Contains(s.Substring(s.LastIndexOf('.') + 1))) return Kind.Domain;
            if (CmdRef.ShellOf(s) != null) return Kind.Command;
            if (HostRx.IsMatch(s)) return Kind.Host;
            if (LooksLikePassword(s)) return Kind.Secret;
            return Kind.Text;
        }

        public static bool IsMac(string s)
        {
            if (!MacRx.IsMatch(s)) return false;
            // 12 tegn uden skilletegn kan være et ordrenummer; kræv både bogstav og tal.
            return s.Length != 12 || (s.Any(char.IsLetter) && s.Any(char.IsDigit));
        }

        /// <summary>IP-adressen uden port/subnet, eller null.</summary>
        public static string IpOf(string s)
        {
            s = s.Trim();
            var m = Ipv4Rx.Match(s);
            if (m.Success)
            {
                if (m.Groups[1].Value.Split('.').Any(o => int.Parse(o) > 255 || (o.Length > 1 && o[0] == '0'))) return null;
                if (m.Groups[2].Success && int.Parse(m.Groups[2].Value) > 65535) return null;
                if (m.Groups[3].Success && int.Parse(m.Groups[3].Value) > 32) return null;
                return m.Groups[1].Value;
            }
            IPAddress ip;
            if (s.Count(c => c == ':') >= 2 && Regex.IsMatch(s, @"^[0-9A-Fa-f:.]+\z") &&
                IPAddress.TryParse(s, out ip) && ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.ToString();
            return null;
        }

        /// <summary>Kun http/https. Andre protokoller åbnes aldrig.</summary>
        public static Uri WebUri(string s)
        {
            s = s.Trim();
            Uri u;
            if (s.Any(char.IsWhiteSpace)) return null;
            return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host.Length > 0 ? u : null;
        }

        /// <summary>Værtsnavn/IP der er sikkert at give til mstsc, ssh og ping. Null hvis noget er mistænkeligt.</summary>
        public static string SafeTarget(Kind k, string raw)
        {
            string s = raw.Trim();
            switch (k)
            {
                case Kind.Ip: return IpOf(s);
                case Kind.Url: var u = WebUri(s); s = u == null ? null : u.DnsSafeHost; if (s != null && IpOf(s) != null) return IpOf(s); break;
                case Kind.Email: var m = EmailRx.Match(s); s = m.Success ? m.Groups[1].Value : null; break;
                case Kind.Domain: case Kind.Host: s = s.TrimEnd('.'); break;
                default: return null;
            }
            if (s == null) return null;
            try { s = new IdnMapping().GetAscii(s); } catch (ArgumentException) { return null; }
            return SafeHostRx.IsMatch(s) ? s : null;
        }

        public static bool SafeUser(string s) { return SafeUserRx.IsMatch(s ?? ""); }

        static bool IsCpr(string s)
        {
            var m = CprRx.Match(s);
            if (!m.Success) return false;
            int d = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value);
            return d >= 1 && d <= 31 && mo >= 1 && mo <= 12;
        }

        static bool IsCard(string s)
        {
            if (!CardRx.IsMatch(s)) return false;
            var d = s.Where(char.IsDigit).Select(c => c - '0').Reverse().ToArray();
            int last = d.Length - 1;
            if (d[last] < 2 || d[last] > 6) return false; // Visa, Mastercard, Amex, Dankort
            return d.Select((v, i) => i % 2 == 0 ? v : (v * 2 > 9 ? v * 2 - 9 : v * 2)).Sum() % 10 == 0;
        }

        static bool LooksLikePassword(string s)
        {
            if (s.Length < 8 || s.Length > 128 || s.Any(char.IsWhiteSpace)) return false;
            if (s.IndexOfAny("()=;<>{}[]\\/".ToCharArray()) >= 0 || Regex.IsMatch(s, @"\.[A-Za-z0-9]{2,5}\z")) return false;
            bool lower = s.Any(char.IsLower), upper = s.Any(char.IsUpper), digit = s.Any(char.IsDigit);
            bool symbol = s.IndexOfAny("!@#$%&*?+^~".ToCharArray()) >= 0;
            return lower && upper && digit && (symbol || s.Length >= 20);
        }

        public static string Tag(Kind k)
        {
            switch (k)
            {
                case Kind.Ip: return "IP"; case Kind.Mac: return "MAC"; case Kind.Url: return "URL";
                case Kind.Email: return "MAIL"; case Kind.Domain: return "DOMÆNE"; case Kind.Host: return "HOST";
                case Kind.Path: return "STI"; case Kind.Guid: return "GUID"; case Kind.Secret: return "SKJULT";
                case Kind.Command: return "KOMMANDO";
                default: return "TEKST";
            }
        }
    }
}
