using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SmartClipboard
{
    /// <summary>
    /// Foreslår danske navne til kommandoer. Faste regler, ingen net.
    /// Værdier tages kun fra kendte steder (navn, tjeneste, computer), så en adgangskode aldrig havner i navnet.
    /// </summary>
    public static class Namer
    {
        static Dictionary<string, string> Map(string s)
        {
            return s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l.Split('=')).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        }

        // Hele navnet, hvor verbum + navneord ville lyde forkert.
        static readonly Dictionary<string, string> Whole = Map(@"
            Set-ADAccountPassword=Nulstil adgangskode i AD
            Unlock-ADAccount=Lås AD-konto op
            Search-ADAccount=Find låste eller inaktive AD-konti
            Add-ADGroupMember=Tilføj medlem til AD-gruppe
            Remove-ADGroupMember=Fjern medlem fra AD-gruppe
            Get-ADGroupMember=Vis medlemmer af AD-gruppe
            Get-ADPrincipalGroupMembership=Vis brugerens AD-grupper
            Add-MailboxPermission=Giv adgang til postkasse
            Remove-MailboxPermission=Fjern adgang til postkasse
            Get-MailboxPermission=Vis hvem der har adgang til postkasse
            Add-RecipientPermission=Giv Send som-rettighed
            Add-MailboxFolderPermission=Giv adgang til kalender eller mappe
            Set-MailboxFolderPermission=Ret adgang til kalender eller mappe
            Get-MailboxFolderPermission=Vis adgang til kalender eller mappe
            Get-MailboxStatistics=Vis størrelse på postkasse
            Get-EXOMailboxStatistics=Vis størrelse på postkasse
            Get-MessageTrace=Spor mails
            Get-MessageTraceV2=Spor mails
            Get-InboxRule=Vis indbakkeregler
            Set-MailboxAutoReplyConfiguration=Sæt autosvar på postkasse
            Get-MailboxAutoReplyConfiguration=Vis autosvar på postkasse
            Connect-ExchangeOnline=Forbind til Exchange Online
            Disconnect-ExchangeOnline=Afbryd Exchange Online
            Connect-MgGraph=Forbind til Microsoft Graph
            Connect-MicrosoftTeams=Forbind til Teams
            Connect-SPOService=Forbind til SharePoint Online
            Connect-IPPSSession=Forbind til Purview og compliance
            Revoke-MgUserSignInSession=Log bruger ud af alle enheder
            Set-MgUserLicense=Tildel eller fjern licens
            Get-MgSubscribedSku=Vis licenser i tenant
            Start-ADSyncSyncCycle=Kør Entra Connect-synkronisering
            Test-NetConnection=Test forbindelse
            Test-Connection=Ping
            Resolve-DnsName=Slå op i DNS
            Clear-DnsClientCache=Tøm DNS-cache
            Get-NetIPConfiguration=Vis IP-konfiguration
            Get-NetIPAddress=Vis IP-adresser
            Get-NetTCPConnection=Vis åbne forbindelser
            Get-ComputerInfo=Vis oplysninger om pc
            Restart-Computer=Genstart computer
            Stop-Computer=Luk computer ned
            Rename-Computer=Omdøb computer
            Add-Computer=Meld computer i domæne
            Test-ComputerSecureChannel=Test eller reparér forbindelse til domænet
            Get-WinEvent=Vis hændelseslog
            Get-EventLog=Vis hændelseslog
            Get-BitLockerVolume=Vis BitLocker-status
            Get-MpComputerStatus=Vis Defender-status
            Start-MpScan=Kør Defender-scanning
            Get-HotFix=Vis installerede opdateringer
            Get-ChildItem=Vis filer og mapper
            Copy-Item=Kopiér filer
            Move-Item=Flyt filer
            Remove-Item=Slet filer
            New-Item=Opret fil eller mappe
            Get-Content=Vis indhold af fil
            Get-Acl=Vis rettigheder på mappe
            Set-ExecutionPolicy=Ret politik for scripts
            Invoke-WebRequest=Hent fra nettet
            Invoke-Command=Kør på fjerncomputer
            Enter-PSSession=Åbn fjernsession
            Invoke-GPUpdate=Opdatér gruppepolitik
            Get-GPResultantSetOfPolicy=Vis gældende gruppepolitikker
            Get-Clipboard=Vis udklipsholder");

        static readonly Dictionary<string, string> Verbs = Map(@"
            Get=Vis
            Set=Ret
            New=Opret
            Add=Tilføj
            Remove=Fjern
            Enable=Aktivér
            Disable=Deaktivér
            Start=Start
            Stop=Stop
            Restart=Genstart
            Test=Test
            Connect=Forbind til
            Disconnect=Afbryd
            Install=Installér
            Uninstall=Afinstallér
            Update=Opdatér
            Reset=Nulstil
            Rename=Omdøb
            Move=Flyt
            Copy=Kopiér
            Clear=Ryd
            Search=Søg i
            Find=Find
            Import=Importér
            Repair=Reparér
            Restore=Gendan
            Backup=Sikkerhedskopiér
            Mount=Tilslut
            Dismount=Frakobl
            Invoke=Kør
            Sync=Synkronisér
            Suspend=Sæt på pause
            Resume=Genoptag
            Unlock=Lås op for
            Lock=Lås
            Revoke=Tilbagekald
            Grant=Tildel
            Optimize=Optimér
            Initialize=Klargør
            Register=Registrér
            Unregister=Afregistrér");

        // ental/flertal
        static readonly Dictionary<string, string> Nouns = Map(@"
            ADUser=AD-bruger/AD-brugere
            ADComputer=AD-computer/AD-computere
            ADGroup=AD-gruppe/AD-grupper
            ADAccount=AD-konto/AD-konti
            ADObject=AD-objekt/AD-objekter
            ADOrganizationalUnit=OU/OU'er
            ADDomainController=domænecontroller/domænecontrollere
            Mailbox=postkasse/postkasser
            EXOMailbox=postkasse/postkasser
            RemoteMailbox=postkasse/postkasser
            DistributionGroup=distributionsliste/distributionslister
            DistributionGroupMember=medlem af distributionsliste/medlemmer af distributionsliste
            UnifiedGroup=Microsoft 365-gruppe/Microsoft 365-grupper
            TransportRule=mailregel/mailregler
            InboxRule=indbakkeregel/indbakkeregler
            Recipient=modtager/modtagere
            MailContact=mailkontakt/mailkontakter
            AcceptedDomain=maildomæne/maildomæner
            DkimSigningConfig=DKIM/DKIM
            QuarantineMessage=mail i karantæne/mails i karantæne
            MgUser=Entra-bruger/Entra-brugere
            MgGroup=Entra-gruppe/Entra-grupper
            MgGroupMember=medlem af Entra-gruppe/medlemmer af Entra-gruppe
            MgDevice=Entra-enhed/Entra-enheder
            MgUserLicenseDetail=brugerens licenser/brugerens licenser
            Team=team/teams
            TeamUser=medlem af team/medlemmer af team
            SPOSite=SharePoint-site/SharePoint-sites
            LocalUser=lokal bruger/lokale brugere
            LocalGroup=lokal gruppe/lokale grupper
            LocalGroupMember=medlem af lokal gruppe/medlemmer af lokal gruppe
            Service=tjenesten/tjenester
            Process=proces/processer
            Printer=printer/printere
            PrinterDriver=printerdriver/printerdrivere
            PrinterPort=printerport/printerporte
            PrintJob=udskriftsjob/udskriftsjob
            ScheduledTask=planlagt opgave/planlagte opgaver
            NetAdapter=netkort/netkort
            NetFirewallRule=firewallregel/firewallregler
            NetFirewallProfile=firewallprofil/firewallprofiler
            SmbShare=delt mappe/delte mapper
            SmbMapping=netværksdrev/netværksdrev
            Volume=drev/drev
            Disk=disk/diske
            PhysicalDisk=fysisk disk/fysiske diske
            Partition=partition/partitioner
            VM=virtuel maskine/virtuelle maskiner
            VMSwitch=virtuel switch/virtuelle switche
            VMSnapshot=VM-checkpoint/VM-checkpoints
            Module=PowerShell-modul/PowerShell-moduler
            WindowsFeature=Windows-funktion/Windows-funktioner
            WindowsOptionalFeature=Windows-funktion/Windows-funktioner
            AppxPackage=app/apps
            Package=program/programmer
            WindowsUpdate=Windows-opdatering/Windows-opdateringer
            GPO=gruppepolitik/gruppepolitikker
            DhcpServerv4Lease=DHCP-lease/DHCP-leases
            DhcpServerv4Scope=DHCP-scope/DHCP-scopes
            DnsServerResourceRecord=DNS-post/DNS-poster
            Certificate=certifikat/certifikater
            Item=fil/filer
            ItemProperty=registreringsværdi/registreringsværdier
            Job=job/job");

        static readonly Regex Helper = new Regex(@"^(?:Where|ForEach|Select|Sort|Group|Measure|Format|Out|Tee|Compare|ConvertTo|ConvertFrom|Write|Join|Split|Import-Module|Import-Csv|Get-Date|Read-Host)\b", RegexOptions.IgnoreCase);
        static readonly Regex Named = new Regex(@"\s-(?:Identity|Name|UserPrincipalName|UserId|ComputerName|DisplayName|GroupName|PrinterName|TargetName|Path|LiteralPath)\s+(""[^""]*""|'[^']*'|[^\s|;-][^\s|;]*)", RegexOptions.IgnoreCase);

        // CMD og Linux: første mønster der passer.
        static readonly string[][] Lines = new[] {
            @"^ipconfig\s+/flushdns|Tøm DNS-cache", @"^ipconfig\s+/release|Frigiv IP-adresse", @"^ipconfig\s+/renew|Hent ny IP-adresse", @"^ipconfig\s+/registerdns|Registrér pc i DNS", @"^ipconfig\s+/all|Vis alle netværksindstillinger", @"^ipconfig|Vis IP-adresse",
            @"^sfc\b.*/scannow|Reparér Windows-systemfiler", @"^dism\b.*/restorehealth|Reparér Windows-image", @"^dism\b.*/startcomponentcleanup|Ryd op i Windows-komponenter", @"^dism\b.*/(?:check|scan)health|Tjek Windows-image",
            @"^chkdsk\b.*/[fr]\b|Tjek og reparér disk", @"^chkdsk|Tjek disk", @"^gpupdate\b.*/force|Gennemtving gruppepolitik", @"^gpupdate|Opdatér gruppepolitik", @"^gpresult|Vis gældende gruppepolitikker",
            @"^net\s+user\s+(\S+)\s.*/active:no|Deaktivér brugeren $1", @"^net\s+user\s+(\S+)\s.*/active:yes|Aktivér brugeren $1", @"^net\s+user\s+(\S+)\s.*/add|Opret lokal bruger $1", @"^net\s+user\s+(\S+)\s.*/delete|Slet lokal bruger $1", @"^net\s+user\s+(\S+)\s+\S|Skift adgangskode for $1", @"^net\s+user\s+(\S+)|Vis brugeren $1", @"^net\s+user|Vis lokale brugere",
            @"^net\s+localgroup\s+(?:""([^""]+)""\|(\S+))\s.*/add|Tilføj medlem til $1$2", @"^net\s+localgroup|Vis lokale grupper", @"^net\s+use\s+(\w:).*/delete|Fjern netværksdrev $1", @"^net\s+use\s+(\w:)|Tilslut netværksdrev $1", @"^net\s+use|Vis netværksdrev", @"^net\s+share|Vis delte mapper",
            @"^net\s+(?:start)\s+""?([^""\s]+)|Start tjenesten $1", @"^net\s+(?:stop)\s+""?([^""\s]+)|Stop tjenesten $1", @"^sc\s+query|Vis tjenester",
            @"^netsh\s+winsock\s+reset|Nulstil Winsock", @"^netsh\s+int(?:erface)?\s+ip\s+reset|Nulstil TCP/IP", @"^netsh\s+wlan\s+show\s+profiles?.*key=clear|Vis gemt wifi-kode", @"^netsh\s+wlan\s+show\s+profiles?|Vis gemte wifi-netværk", @"^netsh\s+advfirewall|Ret eller vis firewall",
            @"^ping\b.*-t\b|Ping uafbrudt", @"^ping|Ping", @"^tracert|Spor rute", @"^pathping|Test rute for pakketab", @"^nslookup\b.*-(?:type|q|querytype)=(\w+)|Slå $1-post op i DNS", @"^nslookup|Slå op i DNS", @"^netstat|Vis åbne forbindelser", @"^arp\s+-a|Vis MAC-adresser på nettet", @"^route\s+print|Vis rutetabel", @"^getmac|Vis MAC-adresse",
            @"^robocopy\b.*/mir\b|Spejl mappe", @"^robocopy|Kopiér mappe", @"^xcopy|Kopiér mappe", @"^shutdown\b.*/r\b|Genstart pc", @"^shutdown\b.*/a\b|Annullér nedlukning", @"^shutdown\b.*/s\b|Luk pc ned",
            @"^systeminfo|Vis oplysninger om pc", @"^tasklist|Vis processer", @"^taskkill\b.*/im\s+(\S+)|Luk programmet $1", @"^taskkill|Luk proces", @"^whoami\b.*/groups|Vis mine grupper", @"^whoami|Vis hvem jeg er logget på som", @"^quser|Vis brugere på serveren", @"^qwinsta|Vis sessioner på serveren",
            @"^dsregcmd\b.*/status|Vis Entra-tilknytning", @"^dsregcmd\b.*/leave|Frakobl pc fra Entra", @"^manage-bde\b.*-status|Vis BitLocker-status", @"^manage-bde\b.*-protectors\s+-get|Vis BitLocker-nøgle", @"^repadmin\b.*/syncall|Synkronisér domænecontrollere", @"^repadmin|Vis AD-replikering", @"^dcdiag|Tjek domænecontroller",
            @"^winget\s+upgrade\b.*--all|Opdatér alle programmer", @"^winget\s+upgrade|Vis programopdateringer", @"^winget\s+install\s+(?:.*--id[= ])?(\S+)|Installér $1", @"^winget\s+uninstall|Afinstallér program", @"^powercfg\b.*batteryreport|Lav batterirapport", @"^powercfg|Strømindstillinger", @"^slmgr|Windows-aktivering", @"^klist\s+purge|Ryd Kerberos-billetter", @"^w32tm\b.*/resync|Synkronisér ur", @"^w32tm|Vis tidsserver", @"^cmdkey|Gemte loginoplysninger",
            @"^sudo\s+apt(?:-get)?\s+update|Hent pakkelister", @"^sudo\s+apt(?:-get)?\s+(?:full-|dist-)?upgrade|Opdatér Linux", @"^(?:sudo\s+)?apt(?:-get)?\s+install\s+(?:-\S+\s+)*(\S+)|Installér $1",
            @"^(?:sudo\s+)?systemctl\s+restart\s+(\S+)|Genstart tjenesten $1", @"^(?:sudo\s+)?systemctl\s+start\s+(\S+)|Start tjenesten $1", @"^(?:sudo\s+)?systemctl\s+stop\s+(\S+)|Stop tjenesten $1", @"^(?:sudo\s+)?systemctl\s+status\s+(\S+)|Status på tjenesten $1", @"^(?:sudo\s+)?journalctl|Vis systemlog",
            @"^tar\s+-?\w*c|Pak filer i arkiv", @"^tar\s+-?\w*x|Pak arkiv ud", @"^ssh\s+(?:-\S+\s+)*(?:\S+@)?([\w.\-]+)|SSH til $1", @"^scp|Kopiér filer over SSH", @"^df\b|Vis diskplads", @"^du\b|Vis mappestørrelser", @"^docker\s+ps|Vis containere", @"^docker\s+logs|Vis containerlog", @"^docker\s+compose\s+up|Start containere", @"^docker\s+compose\s+down|Stop containere", @"^git\s+pull|Hent ændringer med Git", @"^git\s+push|Send ændringer med Git", @"^git\s+clone|Hent Git-projekt",
        }.Select(x => { int i = x.LastIndexOf('|'); return new[] { x.Substring(0, i).Replace(@"\|", "|"), x.Substring(i + 1) }; }).ToArray();

        public static IEnumerable<string> Names { get { return Whole.Keys; } }
        static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Dansk navn på en cmdlet, vi kender, ellers null.</summary>
        public static string Danish(string cmdlet)
        {
            string r, verb, noun;
            if (Known.TryGetValue(cmdlet, out r)) return r;
            int dash = cmdlet.IndexOf('-');
            if (!Whole.TryGetValue(cmdlet, out r) && dash > 0 && Verbs.TryGetValue(cmdlet.Substring(0, dash), out verb) && Nouns.TryGetValue(cmdlet.Substring(dash + 1), out noun))
                r = (verb + " " + noun.Split('/')[verb == "Vis" ? 1 : 0]).Replace("tjenesten", "tjeneste");
            return Known[cmdlet] = r;
        }

        /// <summary>Op til tre forslag, bedste først.</summary>
        public static List<string> Suggest(string text, string shell)
        {
            var res = new List<string>();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 20000) return res;
            var lines = CmdRef.StripPrompt(text).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return res;

            // Har scriptet selv en overskrift, er den bedst.
            var head = Regex.Match(lines[0], @"^(?:#+|::|rem\s)\s*(\p{L}.{3,80})\z", RegexOptions.IgnoreCase);
            if (head.Success && lines.Count > 1) Add(res, head.Groups[1].Value);

            string first = lines.FirstOrDefault(l => !Regex.IsMatch(l, @"^(?:#|::|rem\s)", RegexOptions.IgnoreCase)) ?? "";
            string code = lines.Count > 1 && first.EndsWith("|") ? string.Join(" ", lines) : first;
            if (shell == CmdRef.PlainText || shell == "" || shell == null)
            {
                Add(res, Regex.Replace(first.TrimEnd('.', ':', ','), @"\s+", " "));
                return res;
            }
            if (!FromPowerShell(res, lines, code))
                foreach (var p in Lines)
                {
                    var m = Regex.Match(code, p[0], RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string name = p[1].StartsWith("Slå $1") ? "Slå " + m.Groups[1].Value.ToUpperInvariant() + "-post op i DNS" : m.Result(p[1]);
                    // Et felt som {bruger} siger intet i et navn.
                    Add(res, Regex.Replace(name, @"\s*(?:for |til |på )?\S*\{[^}]*\}?\S*", ""));
                    string target = Regex.IsMatch(p[1], "^(?:Ping|Spor|Test|Slå)") ? code.Split(' ').LastOrDefault(t => Regex.IsMatch(t, @"^[\w.\-]+\.[\w\-]+\z")) : null;
                    if (target != null) Add(res, name + (name.StartsWith("Slå") ? ": " : " ") + target);
                    break;
                }
            if (res.Count == 0)
            {
                string d = CmdRef.OfflineText(code, shell);
                if (d != null) Add(res, Regex.Split(d, @"(?<=\w)[.;:](?:\s|\z)")[0]);
                var tok = code.Split(' ');
                Add(res, tok[0] + (tok.Length > 1 && Regex.IsMatch(tok[1], @"^[a-z][a-z\-]+\z") ? " " + tok[1] : ""));
            }
            return res;
        }

        static bool FromPowerShell(List<string> res, List<string> lines, string code)
        {
            var parts = Split(code);
            if (!parts.Any(p => p.Key != null) && lines.Count > 1) parts = lines.SelectMany(Split).ToList();
            var cmds = parts.Where(p => p.Key != null).ToList();
            if (cmds.Count == 0) return false;
            bool csv = cmds.Any(c => c.Key.Equals("Export-Csv", StringComparison.OrdinalIgnoreCase));
            var work = cmds.Where(c => !Helper.IsMatch(c.Key) && !c.Key.StartsWith("Export-", StringComparison.OrdinalIgnoreCase)).ToList();
            var main = work.Count > 0 ? work[work.Count - 1] : cmds[0];
            string target = Target(main) ?? (work.Count > 0 ? Target(work[0]) : null);
            string source = work.Count > 0 ? work[0].Value : main.Value;
            bool many = target == null && (Regex.IsMatch(source, @"\s-(?:Filter|All|ResultSize|SearchBase|LDAPFilter)\b", RegexOptions.IgnoreCase) || !Regex.IsMatch(source, @"\{|\s-(?:Identity|Name|UserId)\b|\$", RegexOptions.IgnoreCase) && main.Key.StartsWith("Get-", StringComparison.OrdinalIgnoreCase));
            string tail = csv ? " og gem som CSV" : "";

            string name;
            if (!Whole.TryGetValue(main.Key, out name))
            {
                int dash = main.Key.IndexOf('-');
                string verb, noun, rawNoun = main.Key.Substring(dash + 1);
                if (!Verbs.TryGetValue(main.Key.Substring(0, dash), out verb)) verb = main.Key.Substring(0, dash);
                if (Nouns.TryGetValue(rawNoun, out noun))
                {
                    var np = noun.Split('/');
                    noun = many ? np[1] : np[0];
                    if (rawNoun.Equals("Service", StringComparison.OrdinalIgnoreCase) && target == null && !many) noun = "tjeneste";
                }
                else noun = rawNoun;
                name = verb + " " + noun;
            }
            if (target != null) Add(res, name + (Whole.ContainsKey(main.Key) ? ": " : " ") + target + tail);
            Add(res, name.Replace("tjenesten", "tjeneste") + tail);
            Add(res, main.Key + (target == null ? "" : " " + target));
            return true;
        }

        /// <summary>Deler ved | og ; uden for anførselstegn og klammer. Nøglen er cmdlettens navn, eller null.</summary>
        static List<KeyValuePair<string, string>> Split(string s)
        {
            var res = new List<KeyValuePair<string, string>>();
            int depth = 0, from = 0;
            char q = '\0';
            for (int i = 0; i <= s.Length; i++)
            {
                char c = i < s.Length ? s[i] : '|';
                if (i < s.Length)
                {
                    if (q != '\0') { if (c == q) q = '\0'; continue; }
                    if (c == '"' || c == '\'') { q = c; continue; }
                    if ("({[".IndexOf(c) >= 0) depth++; else if (")}]".IndexOf(c) >= 0) depth--;
                    if (depth > 0) continue;
                }
                if (c != '|' && c != ';') continue;
                string part = s.Substring(from, i - from).Trim();
                from = i + 1;
                var m = Regex.Match(part, @"^(?:\$[\w:]+\s*=\s*)?([A-Za-z]+-[A-Za-z][A-Za-z0-9]+)(?![\w\-])");
                res.Add(new KeyValuePair<string, string>(m.Success ? m.Groups[1].Value : null, m.Success ? part.Substring(m.Groups[1].Index) : part));
            }
            return res;
        }

        static string Target(KeyValuePair<string, string> cmd)
        {
            var m = Named.Match(cmd.Value);
            string v = m.Success ? m.Groups[1].Value : null;
            if (v == null)
            {
                m = Regex.Match(cmd.Value, @"^\S+\s+(""[^""]*""|'[^']*'|[^\s|;-][^\s|;]*)");
                if (m.Success) v = m.Groups[1].Value;
            }
            if (v == null) return null;
            v = v.Trim('"', '\'');
            return v.Length == 0 || v.Length > 40 || v.IndexOfAny("{}$*()@[]".ToCharArray()) >= 0 && !Regex.IsMatch(v, @"^[\w.\-]+@[\w.\-]+\z") ? null : v;
        }

        static void Add(List<string> res, string s)
        {
            s = s.Trim();
            if (s.Length > 60) s = s.Substring(0, 57).TrimEnd() + "...";
            if (s.Length < 2) return;
            s = char.ToUpper(s[0]) + s.Substring(1);
            if (res.Count < 3 && !res.Contains(s, StringComparer.CurrentCultureIgnoreCase)) res.Add(s);
        }
    }
}
