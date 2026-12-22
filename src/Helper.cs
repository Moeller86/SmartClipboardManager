using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SmartClipboard
{
    /// <summary>Et forslag: enten en færdig kommando med felter, eller bare navnet på en kommando.</summary>
    public sealed class Hint
    {
        public string Name { get; set; }   // overskriften i listen
        public string About { get; set; }
        public string Text;                // det, der indsættes
        public string Shell { get; set; }
        public string Badge { get { return Shell == CmdRef.Ps ? "PS" : Shell == CmdRef.Cmd ? "CMD" : "SHELL"; } }
        public bool Ready;                 // færdig opskrift
        public string Search;
        public override string ToString() { return Name + ", " + About; }
    }

    /// <summary>Finder kommandoer ud fra, hvad man vil gøre. Alt ligger i programmet og virker uden net.</summary>
    public static class Finder
    {
        // Hvad ; ekstra søgeord ; kommando. P er PowerShell, C er CMD. Felter udfyldes, når kommandoen bruges.
        const string Recipes = @"
P;Forbind til Exchange Online;mail outlook 365 login;Connect-ExchangeOnline
P;Forbind til Microsoft Graph;entra azure login 365;Connect-MgGraph -Scopes 'User.ReadWrite.All','Group.ReadWrite.All'
P;Giv fuld adgang til postkasse;delt mailbox rettigheder fællespostkasse;Add-MailboxPermission -Identity {postkasse} -User {bruger} -AccessRights FullAccess -InheritanceType All
P;Giv Send som-rettighed;send as mailbox;Add-RecipientPermission -Identity {postkasse} -Trustee {bruger} -AccessRights SendAs
P;Giv Send på vegne af;send on behalf mailbox;Set-Mailbox -Identity {postkasse} -GrantSendOnBehalfTo @{Add='{bruger}'}
P;Vis hvem der har adgang til postkasse;mailbox rettigheder;Get-MailboxPermission -Identity {postkasse} | Where-Object { $_.User -notlike 'NT AUTHORITY*' } | Select-Object User, AccessRights
P;Giv adgang til kalender;calendar rettigheder del;Add-MailboxFolderPermission -Identity '{postkasse}:\{mappe=Kalender}' -User {bruger} -AccessRights Editor
P;Vis adgang til kalender;calendar rettigheder;Get-MailboxFolderPermission -Identity '{postkasse}:\{mappe=Kalender}'
P;Vis størrelse på alle postkasser;mailbox plads kvote;Get-Mailbox -ResultSize Unlimited | Get-MailboxStatistics | Select-Object DisplayName, TotalItemSize, ItemCount | Sort-Object DisplayName
P;Sæt autosvar på postkasse;fravær ferie out of office;Set-MailboxAutoReplyConfiguration -Identity {postkasse} -AutoReplyState Enabled -InternalMessage '{besked}' -ExternalMessage '{besked}'
P;Slå autosvar fra;fravær ferie out of office;Set-MailboxAutoReplyConfiguration -Identity {postkasse} -AutoReplyState Disabled
P;Opret delt postkasse;shared mailbox fællespostkasse;New-Mailbox -Shared -Name '{navn}' -PrimarySmtpAddress {adresse}
P;Konvertér postkasse til delt;shared mailbox fratrådt;Set-Mailbox -Identity {postkasse} -Type Shared
P;Vis indbakkeregler;videresend hacket regler;Get-InboxRule -Mailbox {postkasse} | Select-Object Name, Enabled, ForwardTo, RedirectTo, DeleteMessage
P;Find postkasser med videresendelse;forward hacket;Get-Mailbox -ResultSize Unlimited | Where-Object { $_.ForwardingSmtpAddress -or $_.ForwardingAddress } | Select-Object DisplayName, ForwardingSmtpAddress, ForwardingAddress
P;Log bruger ud af alle enheder;hacket kompromitteret session token;Revoke-MgUserSignInSession -UserId {bruger}
P;Vis licenser i tenant;365 licens sku;Get-MgSubscribedSku | Select-Object SkuPartNumber, ConsumedUnits, @{Name='Købt';Expression={$_.PrepaidUnits.Enabled}}
P;Vis AD-bruger;active directory konto;Get-ADUser -Identity {bruger} -Properties *
P;Find låste AD-konti;active directory låst;Search-ADAccount -LockedOut | Select-Object Name, SamAccountName
P;Lås AD-konto op;active directory låst unlock;Unlock-ADAccount -Identity {bruger}
P;Nulstil adgangskode i AD;active directory password reset;Set-ADAccountPassword -Identity {bruger} -Reset -NewPassword (Read-Host -AsSecureString 'Ny adgangskode')
P;Kræv ny adgangskode ved næste login;active directory password skift;Set-ADUser -Identity {bruger} -ChangePasswordAtLogon $true
P;Deaktivér AD-bruger;active directory fratrådt luk konto;Disable-ADAccount -Identity {bruger}
P;Tilføj medlem til AD-gruppe;active directory rettigheder;Add-ADGroupMember -Identity '{gruppe}' -Members {bruger}
P;Vis brugerens AD-grupper;active directory medlemskab;Get-ADPrincipalGroupMembership -Identity {bruger} | Select-Object Name | Sort-Object Name
P;Vis medlemmer af AD-gruppe;active directory;Get-ADGroupMember -Identity '{gruppe}' -Recursive | Select-Object Name, SamAccountName
P;Find AD-brugere, der ikke har logget på længe;active directory inaktive gamle;Search-ADAccount -AccountInactive -TimeSpan 90.00:00:00 -UsersOnly | Select-Object Name, LastLogonDate, Enabled
P;Kør Entra Connect-synkronisering;azure ad sync aad;Start-ADSyncSyncCycle -PolicyType Delta
P;Test om en port er åben;forbindelse firewall telnet;Test-NetConnection -ComputerName {server} -Port {port=443}
P;Vis IP-adresser;netværk ip;Get-NetIPAddress -AddressFamily IPv4 | Select-Object InterfaceAlias, IPAddress, PrefixLength
P;Sæt fast IP-adresse;netværk statisk ip;New-NetIPAddress -InterfaceAlias '{netkort=Ethernet}' -IPAddress {ip} -PrefixLength {prefix=24} -DefaultGateway {gateway}
P;Sæt DNS-servere;netværk;Set-DnsClientServerAddress -InterfaceAlias '{netkort=Ethernet}' -ServerAddresses {dns}
P;Slå op i DNS;netværk mx txt spf;Resolve-DnsName -Name {domæne} -Type {type=MX}
P;Vis diskplads;ledig plads drev fuld;Get-Volume | Where-Object DriveLetter | Select-Object DriveLetter, FileSystemLabel, @{Name='LedigGB';Expression={[math]::Round($_.SizeRemaining/1GB,1)}}, @{Name='StørrelseGB';Expression={[math]::Round($_.Size/1GB,1)}}
P;Find de største filer;diskplads ryd op stor;Get-ChildItem -Path '{mappe=C:\}' -Recurse -File -ErrorAction SilentlyContinue | Sort-Object Length -Descending | Select-Object -First 20 FullName, @{Name='MB';Expression={[math]::Round($_.Length/1MB)}}
P;Ryd printerkø;udskrift hænger spooler print;Stop-Service Spooler; Remove-Item ""$env:SystemRoot\System32\spool\PRINTERS\*"" -Force; Start-Service Spooler
P;Tilføj netværksprinter med IP;print tcp port driver;Add-PrinterPort -Name 'IP_{ip}' -PrinterHostAddress {ip}; Add-Printer -Name '{navn}' -DriverName '{driver}' -PortName 'IP_{ip}'
P;Vis printere;print udskrift;Get-Printer | Select-Object Name, DriverName, PortName, PrinterStatus
P;Genstart en tjeneste;service;Restart-Service -Name {tjeneste}
P;Vis tjenester, der er stoppet, men burde køre;service fejl;Get-CimInstance Win32_Service | Where-Object { $_.StartMode -eq 'Auto' -and $_.State -ne 'Running' } | Select-Object Name, DisplayName, State
P;Vis fejl i hændelsesloggen;event log eventviewer;Get-WinEvent -FilterHashtable @{LogName='System'; Level=1,2; StartTime=(Get-Date).AddDays(-1)} | Select-Object TimeCreated, ProviderName, Id, Message
P;Vis installerede programmer;software afinstallér liste;Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object DisplayName | Select-Object DisplayName, DisplayVersion, Publisher | Sort-Object DisplayName
P;Vis serienummer og model;pc computer bios service tag;Get-CimInstance Win32_ComputerSystem | Select-Object Manufacturer, Model; (Get-CimInstance Win32_BIOS).SerialNumber
P;Vis hvornår pc'en sidst blev genstartet;oppetid uptime boot;(Get-CimInstance Win32_OperatingSystem).LastBootUpTime
P;Vis BitLocker-status;kryptering disk;Get-BitLockerVolume | Select-Object MountPoint, VolumeStatus, ProtectionStatus
P;Kør kommando på fjerncomputer;remote winrm;Invoke-Command -ComputerName {computer} -ScriptBlock { Get-ComputerInfo }
P;Gem resultat som CSV til Excel;eksport regneark;Get-Service | Export-Csv -Path '{fil=C:\temp\liste.csv}' -NoTypeInformation -Encoding UTF8 -Delimiter ';'
P;Gør noget for hver linje i en CSV-fil;løkke import foreach mange brugere;$liste = Import-Csv -Path '{fil=C:\temp\liste.csv}' -Delimiter ';'¤foreach ($r in $liste) {¤    Write-Host $r.Navn¤}
P;Prøv, og vis en pæn fejl;try catch fejlhåndtering script;try {¤    # Skriv kommandoen her¤    Get-Item 'C:\findes-ikke' -ErrorAction Stop¤}¤catch {¤    Write-Warning ""Det mislykkedes: $($_.Exception.Message)""¤}
P;Start på et nyt script;skabelon param overskrift;# Hvad gør scriptet?¤param(¤    [Parameter(Mandatory)][string]$Navn¤)¤$ErrorActionPreference = 'Stop'¤¤Write-Host ""Starter for $Navn""
C;Vis alle netværksindstillinger;ip dns mac;ipconfig /all
C;Tøm DNS-cache;netværk;ipconfig /flushdns
C;Hent ny IP-adresse;dhcp netværk;ipconfig /release & ipconfig /renew
C;Gennemtving gruppepolitik;gpo;gpupdate /force
C;Gem rapport over gruppepolitikker;gpo gpresult;gpresult /h ""%USERPROFILE%\Desktop\gpo.html"" /f
C;Reparér Windows-systemfiler;sfc dism fejl;DISM /Online /Cleanup-Image /RestoreHealth & sfc /scannow
C;Kopiér mappe med rettigheder;robocopy flyt server;robocopy ""{fra}"" ""{til}"" /E /COPYALL /R:1 /W:1 /MT:16 /LOG:""%TEMP%\robocopy.txt"" /TEE
C;Tilslut netværksdrev;map drev share;net use {drev=Z:} ""{sti}"" /persistent:yes
C;Genstart fjerncomputer;remote reboot;shutdown /r /m \\{computer} /t 60 /c ""{besked=Pc'en genstarter om et minut}""
C;Vis Entra-tilknytning på pc;azure join hybrid;dsregcmd /status
C;Vis hvem der er logget på;bruger session;quser
C;Vis gemte wifi-netværk;trådløst wlan;netsh wlan show profiles
C;Tjek domænereplikering;ad dc;repadmin /replsummary
C;Opdatér alle programmer med winget;software upgrade;winget upgrade --all";

        static readonly Lazy<List<Hint>> Ready = new Lazy<List<Hint>>(() => Recipes.Split('\n').Select(l => l.Trim()).Where(l => l != "").Select(l =>
        {
            var p = l.Split(new[] { ';' }, 4);
            string text = p[3].Replace("¤", Environment.NewLine);
            return new Hint { Ready = true, Shell = p[0] == "P" ? CmdRef.Ps : CmdRef.Cmd, Name = p[1], About = p[3].Replace("¤", " "), Text = text, Search = p[1] + " " + p[2] + " " + p[3] };
        }).ToList());
        public static List<Hint> All { get { return Ready.Value; } }

        static bool Has(string s, string w) { return s != null && s.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0; }

        /// <summary>Færdige kommandoer først, så kommandoer med dansk navn, og til sidst resten på engelsk.</summary>
        public static List<Hint> Find(string q, string shell, int max = 60)
        {
            var words = (q ?? "").Split(new[] { ' ', ',', '?' }, StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1 && !Filler.Contains(w)).ToList();
            if (words.Count == 0) return Ready.Value.OrderBy(h => h.Shell == shell ? 0 : 1).ToList();
            // Endelser må gerne være forskellige: "kalenderen" finder "kalender".
            Func<string, string, bool> near = (s, w) => Has(s, w) || w.Length > 5 && Has(s, w.Substring(0, w.Length - 2));
            var ready = Ready.Value.Select(h => new { h, n = words.Count(w => near(h.Search, w)), t = words.Count(w => near(h.Name, w)) })
                .Where(x => x.n == words.Count || words.Count > 2 && x.n >= words.Count - 1).OrderByDescending(x => x.n * 10 + x.t * 3 + (x.h.Shell == shell ? 1 : 0)).Select(x => x.h);
            var names = CmdRef.All(shell).Select(e => new { e, dk = shell == CmdRef.Ps ? Namer.Danish(e.Key) : null }).Where(x => words.All(w => Has(x.e.Key, w) || Has(x.dk, w) || Has(x.e.Value, w)))
                .OrderBy(x => x.dk != null && words.Any(w => Has(x.dk, w)) ? 0 : words.Any(w => Has(x.e.Key, w)) ? 1 : 2).ThenBy(x => x.e.Key.Length).Select(x => Of(x.e.Key, x.e.Value, x.dk, shell));
            return ready.Concat(names).Take(max).ToList();
        }
        static readonly HashSet<string> Filler = new HashSet<string>("en et den det de at på til af for med og eller som jeg vil kan hvordan man skal en i alle min mit mine".Split(' '), StringComparer.CurrentCultureIgnoreCase);

        static Hint Of(string name, string text, string dk, string shell) { return new Hint { Name = name, Text = name, Shell = shell, About = dk == null ? text : text == "" ? dk : dk + ". " + text }; }

        /// <summary>Forslag, mens der skrives. De kendte og de korte navne først.</summary>
        public static List<Hint> Complete(string start, string shell, int max = 8)
        {
            if (start.Length < 2) return new List<Hint>();
            var all = CmdRef.All(shell);
            var hits = all.Where(e => e.Key.StartsWith(start, StringComparison.OrdinalIgnoreCase)).ToList();
            // "aduser" finder også Get-ADUser.
            if (shell == CmdRef.Ps && start.Length > 3 && start.IndexOf('-') < 0 && hits.Count < max) hits.AddRange(all.Where(e => e.Key.IndexOf("-" + start, StringComparison.OrdinalIgnoreCase) > 0));
            return hits.OrderBy(e => e.Key.StartsWith(start, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(e => shell == CmdRef.Ps && Namer.Danish(e.Key) != null ? 0 : 1).ThenBy(e => e.Key.Length).ThenBy(e => e.Key)
                .Take(max).Select(e => Of(e.Key, e.Value, shell == CmdRef.Ps ? Namer.Danish(e.Key) : null, shell)).ToList();
        }

        /// <summary>Ordet foran markøren, hvis der skrives på en kommando dér. Ellers tomt.</summary>
        public static string Word(string text, int caret, string shell)
        {
            int from = caret;
            while (from > 0 && (char.IsLetterOrDigit(text[from - 1]) || "-_.".IndexOf(text[from - 1]) >= 0)) from--;
            if (caret < text.Length && (char.IsLetterOrDigit(text[caret]) || text[caret] == '-')) return "";
            string word = text.Substring(from, caret - from);
            if (word.Length < 2 || !char.IsLetter(word[0])) return "";
            int line = text.LastIndexOf('\n', Math.Max(0, from - 1), from == 0 ? 0 : from) + 1;
            string before = from == 0 ? "" : text.Substring(line, from - line);
            if (Regex.IsMatch(before, shell == CmdRef.Cmd ? @"^\s*(rem\s|::)" : @"(^|\s)#", RegexOptions.IgnoreCase)) return "";
            // Inde i en tekststreng er det ikke en kommando.
            if (before.Count(c => c == '"') % 2 == 1 || shell != CmdRef.Cmd && before.Count(c => c == '\'') % 2 == 1) return "";
            if (shell == CmdRef.Ps && word.IndexOf('-') > 0) return word;
            return Regex.IsMatch(before, @"(^|[|;&({=]|\b(do|else|sudo))\s*$") ? word : "";
        }
    }

    /// <summary>Listen under markøren i feltet Indhold.</summary>
    public static class Completer
    {
        public static void Attach(Window w, TextBox box, Func<string> shell)
        {
            var res = Application.Current.Resources;
            var list = new ListBox { Focusable = false, MaxHeight = 250, Margin = new Thickness(4), ItemTemplate = (DataTemplate)res["HintRow"] };
            var foot = new TextBlock { Text = "Tab indsætter, pil ned vælger, Esc lukker", FontSize = 11, Foreground = (Brush)res["Muted"], Margin = new Thickness(12, 0, 12, 7) };
            var stack = new StackPanel(); stack.Children.Add(list); stack.Children.Add(foot);
            var pop = new Popup
            {
                PlacementTarget = box, Placement = PlacementMode.Bottom, StaysOpen = true, AllowsTransparency = true, VerticalOffset = 2,
                Child = new Border { Width = 500, Background = (Brush)res["Raised"], BorderBrush = (Brush)res["Line"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Child = stack }
            };
            System.Windows.Documents.TextElement.SetFontFamily(pop.Child, (FontFamily)res["Ui"]);
            string word = "";
            bool moved = false, setting = false;

            Action close = () => { pop.IsOpen = false; moved = false; };
            Action<Hint> take = h =>
            {
                int at = box.CaretIndex;
                setting = true;
                box.Select(at - word.Length, word.Length); box.SelectedText = h.Text;
                box.CaretIndex = at - word.Length + h.Text.Length;
                setting = false;
                close(); box.Focus();
            };
            box.TextChanged += (s, e) =>
            {
                if (setting || !box.IsKeyboardFocused) return;
                // Kun når der skrives ét tegn ad gangen, ikke ved indsætning.
                bool typing = e.Changes.Count == 1 && e.Changes.All(c => c.AddedLength <= 1 && c.RemovedLength <= 1);
                word = typing && shell() != CmdRef.PlainText ? Finder.Word(box.Text, box.CaretIndex, shell()) : "";
                var hits = word == "" ? new List<Hint>() : Finder.Complete(word, shell());
                if (hits.Count == 0 || hits.Count == 1 && hits[0].Text.Equals(word, StringComparison.OrdinalIgnoreCase)) { close(); return; }
                list.ItemsSource = hits; list.SelectedIndex = 0; moved = false;
                pop.PlacementRectangle = box.GetRectFromCharacterIndex(box.CaretIndex - word.Length);
                pop.IsOpen = true;
            };
            box.PreviewKeyDown += (s, e) =>
            {
                if (!pop.IsOpen) return;
                if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.Key == Key.Down ? moved ? 1 : list.Items.Count > 1 ? 1 : 0 : -1)));
                    moved = true; list.ScrollIntoView(list.SelectedItem);
                }
                // Enter skal være et almindeligt linjeskift, medmindre man har valgt på listen.
                else if (e.Key == Key.Tab || e.Key == Key.Enter && moved) take((Hint)list.SelectedItem);
                else if (e.Key == Key.Escape) close();
                else { if (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Home || e.Key == Key.End || e.Key == Key.Enter) close(); return; }
                e.Handled = true;
            };
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var d = e.OriginalSource as DependencyObject;
                while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
                if (d != null) { take((Hint)((ListBoxItem)d).DataContext); e.Handled = true; }
            };
            box.LostKeyboardFocus += (s, e) => { if (!(e.NewFocus is ListBoxItem)) close(); };
            w.LocationChanged += delegate { close(); }; w.Deactivated += delegate { close(); }; w.Closed += delegate { close(); };
        }
    }

    /// <summary>Vinduet "Find kommando".</summary>
    public static class FindDialog
    {
        public static Hint Ask(App app, Window owner, string shell)
        {
            var w = Ui.Load<Window>("Find.xaml");
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon; w.Owner = owner;
            var q = w.Get<TextBox>("Query"); var list = w.Get<ListBox>("List"); var ok = w.Get<Button>("Ok"); var view = w.Get<TextBlock>("Preview"); var about = w.Get<TextBlock>("About");
            var ps = w.Get<RadioButton>("TypePs"); var cmd = w.Get<RadioButton>("TypeCmd"); var other = w.Get<RadioButton>("TypeOther");
            (shell == CmdRef.Cmd ? cmd : shell == CmdRef.Other ? other : ps).IsChecked = true;
            Func<string> now = () => cmd.IsChecked == true ? CmdRef.Cmd : other.IsChecked == true ? CmdRef.Other : CmdRef.Ps;
            Hint result = null;
            Action fill = () =>
            {
                w.Get<TextBlock>("Hint").Show(q.Text == "");
                list.ItemsSource = Finder.Find(q.Text, now());
                list.SelectedIndex = list.Items.Count > 0 ? 0 : -1;
                if (list.Items.Count > 0) list.ScrollIntoView(list.SelectedItem);
                w.Get<TextBlock>("Empty").Show(list.Items.Count == 0);
            };
            // Vent på en kort pause, så listen ikke sinker den, der skriver hurtigt.
            var soon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            soon.Tick += delegate { soon.Stop(); fill(); };
            q.TextChanged += delegate { w.Get<TextBlock>("Hint").Show(q.Text == ""); soon.Stop(); soon.Start(); };
            Action take = () => { if (soon.IsEnabled) { soon.Stop(); fill(); } if (list.SelectedItem != null) { result = (Hint)list.SelectedItem; w.DialogResult = true; } };
            foreach (var t in new[] { ps, cmd, other }) t.Checked += delegate { fill(); };
            list.SelectionChanged += delegate
            {
                var h = list.SelectedItem as Hint;
                ok.IsEnabled = h != null;
                view.Inlines.Clear();
                if (h != null) Look.Paint(view, h.Text, h.Shell, true);
                about.Text = h == null ? "" : h.Ready ? Fields.In(h.Text).Count > 0 ? "Færdig kommando. Felterne udfyldes, når du bruger den." : "Færdig kommando." : h.About;
            };
            list.MouseDoubleClick += delegate { take(); };
            ok.Click += delegate { take(); };
            q.PreviewKeyDown += (s, e) =>
            {
                int by = e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : e.Key == Key.PageDown ? 7 : e.Key == Key.PageUp ? -7 : 0;
                if (by == 0 || list.Items.Count == 0) return;
                list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + by));
                list.ScrollIntoView(list.SelectedItem); e.Handled = true;
            };
            fill();
            w.ContentRendered += delegate { w.Activate(); q.Focus(); };
            w.ShowDialog();
            return result;
        }
    }
}
