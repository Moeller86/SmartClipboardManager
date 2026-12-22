using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace SmartClipboard
{
    /// <summary>
    /// Henter nye versioner fra GitHub. Filen hentes i baggrunden og tages i brug ved næste start,
    /// eller når brugeren vælger at genstarte. Der sendes ingen oplysninger om brugeren.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "Moeller86/SmartClipboardManager";
        internal static string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";
        internal static string Files = "https://github.com/" + Repo + "/releases/download/";
        const string Asset = "SmartClipboard.exe";
        const int MaxBytes = 60 * 1024 * 1024;

        public static Version Current { get { return Short(Assembly.GetExecutingAssembly().GetName().Version); } }
        static Version Short(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        [DataContract] sealed class ReleaseAsset
        {
            [DataMember(Name = "name")] public string Name = null;
            [DataMember(Name = "browser_download_url")] public string Url = null;
            [DataMember(Name = "digest")] public string Digest = null;
            [DataMember(Name = "size")] public long Size = 0;
        }
        [DataContract] sealed class Release
        {
            [DataMember(Name = "tag_name")] public string Tag = null;
            [DataMember(Name = "draft")] public bool Draft = false;
            [DataMember(Name = "prerelease")] public bool Pre = false;
            [DataMember(Name = "assets")] public List<ReleaseAsset> Assets = null;
        }

        static string StageFile(string data) { return Path.Combine(data, "opdatering", Asset); }

        /// <summary>Den hentede version, der venter på at blive taget i brug, eller null.</summary>
        public static Version Staged(string data)
        {
            var v = VersionOf(StageFile(data));
            return v != null && v > Current ? v : null;
        }

        /// <summary>Versionen af en Smart Clipboard-fil. Null hvis filen er noget andet eller beskadiget.</summary>
        public static Version VersionOf(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var n = AssemblyName.GetAssemblyName(file);
                return n.Name == "SmartClipboard" ? Short(n.Version) : null;
            }
            catch (Exception ex) when (ex is BadImageFormatException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return null; }
        }

        /// <summary>Kan programmet udskifte sig selv? Ikke hvis det er lagt ud af en administrator, fx i Program Files.</summary>
        public static bool CanInstall
        {
            get
            {
                string probe = Path.Combine(Path.GetDirectoryName(Exe), "." + Guid.NewGuid().ToString("N") + ".tmp");
                try { File.WriteAllBytes(probe, new byte[0]); File.Delete(probe); return true; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
            }
        }
        static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }

        /// <summary>
        /// Ser efter en ny version og henter den. Returnerer den nye version, eller null hvis der ikke er nogen.
        /// Kaster InvalidOperationException med en forklaring, hvis noget går galt.
        /// </summary>
        public static async Task<Version> CheckAsync(string data)
        {
            Release r;
            try { r = Store.FromJson<Release>(await Get(Api, 2 * 1024 * 1024)); }
            catch (WebException ex)
            {
                var h = ex.Response as HttpWebResponse;
                if (h != null && h.StatusCode == HttpStatusCode.NotFound) return null; // ingen udgivelser endnu
                throw new InvalidOperationException("Kunne ikke kontakte GitHub. Prøv igen senere.", ex);
            }
            catch (Exception ex) when (!(ex is InvalidOperationException)) { throw new InvalidOperationException("Svaret fra GitHub kunne ikke læses.", ex); }

            Version v;
            if (r == null || r.Draft || r.Pre || !Version.TryParse((r.Tag ?? "").TrimStart('v', 'V'), out v)) return null;
            v = Short(v);
            if (v <= Current) return null;
            var staged = Staged(data);
            if (staged != null && staged >= v) return staged;

            var a = (r.Assets ?? new List<ReleaseAsset>()).FirstOrDefault(x => x.Name == Asset);
            if (a == null) return null; // udgivelsen er måske ved at blive lagt op
            if (a.Url == null || !a.Url.StartsWith(Files, StringComparison.OrdinalIgnoreCase) || a.Size > MaxBytes) throw new InvalidOperationException("Opdateringen kommer ikke fra det forventede sted.");

            byte[] exe;
            try { exe = await Get(a.Url, MaxBytes); }
            catch (WebException ex) { throw new InvalidOperationException("Opdateringen kunne ikke hentes. Prøv igen senere.", ex); }
            if (string.IsNullOrEmpty(a.Digest) || !a.Digest.Equals("sha256:" + Sha256(exe), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Opdateringen blev beskadiget undervejs. Prøv igen senere.");

            string file = StageFile(data);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Store.WriteAtomic(file, exe);
            if (VersionOf(file) != v) { File.Delete(file); throw new InvalidOperationException("Den hentede fil er ikke version " + v + "."); }
            return v;
        }

        public static string Sha256(byte[] b) { using (var s = SHA256.Create()) return string.Concat(s.ComputeHash(b).Select(x => x.ToString("x2"))); }

        static async Task<byte[]> Get(string url, int max)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "SmartClipboard/" + Current;
            q.Accept = url == Api ? "application/vnd.github+json" : "application/octet-stream";
            if (q.Proxy != null) q.Proxy.Credentials = CredentialCache.DefaultCredentials;
            var work = Task.Run(async () =>
            {
                using (var resp = await q.GetResponseAsync())
                using (var s = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[65536];
                    int n;
                    while ((n = await s.ReadAsync(buf, 0, buf.Length)) > 0)
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > max) throw new WebException("Filen er for stor.");
                    }
                    return ms.ToArray();
                }
            });
            if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromMinutes(3))) != work)
            {
                q.Abort();
                var ignore = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw new WebException("Timeout", WebExceptionStatus.Timeout);
            }
            return await work;
        }

        /// <summary>
        /// Skifter programfilen ud og starter den nye. En kørende exe må gerne omdøbes i Windows, bare ikke overskrives.
        /// Den gamle beholdes som .gammel, indtil den nye er startet rigtigt. Falsk hvis intet blev ændret.
        /// </summary>
        public static bool Apply(string data, bool hidden)
        {
            string stage = StageFile(data), exe = Exe, old = exe + ".gammel";
            if (Staged(data) == null || !CanInstall) return false;
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
            try
            {
                File.Copy(stage, exe);
                Process.Start(new ProcessStartInfo(exe, "--opdateret " + Process.GetCurrentProcess().Id + (hidden ? " --tray" : "")) { UseShellExecute = false });
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                // Den nye kunne ikke startes: læg den gamle tilbage, og prøv ikke den samme fil igen.
                try { if (File.Exists(exe)) File.Delete(exe); File.Move(old, exe); File.Delete(stage); }
                catch (Exception e2) when (e2 is IOException || e2 is UnauthorizedAccessException) { }
                return false;
            }
        }

        /// <summary>Venter på, at den gamle udgave er lukket. Kaldes først i den nye.</summary>
        public static void WaitForOld(string[] args)
        {
            int i = Array.IndexOf(args, "--opdateret"), pid;
            if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out pid)) return;
            try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(15000); }
            catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }

        /// <summary>Rydder op, når den nye udgave kører som den skal.</summary>
        public static void CleanUp(string data)
        {
            foreach (string f in new[] { Exe + ".gammel", StageFile(data) })
                try { if (File.Exists(f) && (f.EndsWith(".gammel") || Staged(data) == null)) File.Delete(f); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
