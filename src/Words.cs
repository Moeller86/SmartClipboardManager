using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace SmartClipboard
{
    /// <summary>
    /// Laver koder af almindelige danske ord, fx Kaffehundregn47!!. Styrken kommer af, at ordene trækkes tilfældigt.
    /// Listen er offentlig, og det må den gerne være. Derfor regnes styrken, som om en angriber kender den.
    /// </summary>
    public sealed class EasyCode
    {
        // Korte ord uden æ, ø og å, som staves, som de siges, og som ikke kan støde nogen.
        static readonly string List = @"
aften agurk ahorn albue alf altan ananas anemone anker antenne april arm august avis bacon bad badekar bager balje balkon ballon bamse banan bane
banner batteri ben beton bil bille billede biograf birk bison bjerg blad blomme blyant bog bolt bomuld bor bord brev brik bro bronze bruser bugt
bukser burger bus busk bustur butik byg cirkel cirkus citron cykel cykelsti dadel dal dam damp dans dart december delfin diamant digt dild drage
drivhus dronning drossel drue dug dukke dyne edderkop egern ekko elefant falk farfar farmor februar ferie fersken fest festival film filt finger
firben firkant fisker fjord flag flamingo flaske flue fly fod fodbold fodspor frakke fredag frost frugt fyr gade gaffel galakse garage gardin gartner
gave giraf glas globus golf gople gran gruppe grus gryde gryn guitar gul guld guldsmed gulerod gummi gynge hagl hale hammer hamster hare harpe hat
have havfrue havkat havn hegn hest hestesko hockey honning hotel hue humle humlebi hummer hund hundehus hylde hytte isvaffel jakke januar jul juli
juni jupiter kabel kaffe kage kajak kakao kaktus kalender kalv kam kamel kamera kamin kanal kande kanel kanin kano kapitel kaptajn karamel karry
kasket kasse kat kegle kerne kikkert kiks kilde kiosk kirke kiste kiwi kjole klaver klippe klit klokke klovn klub klud knallert knap kniv koala kobber
kogle kok kokos kolibri komet kommode kompas kompost konge kontor kop kort kost kostald krage kran kridt krone krukke krus kube kuffert kugle kulde
kurv kutter kylling kyst lade lagen lakrids laks lama lampe land landmand lanterne lastbil lava lego lejr ler lilje lilla lim lime lineal linje liste
lomme lup lygte lyng lys madpakke magnet maj majs makrel maler maling mandag mandel mango mappe mark marmor mars marsvin marts maske mast matros mel
melodi melon metal middag minut model morgen mos mosaik mose moster motor muffe mur mursten mus museum musik musling mynte myre nabo nat nattog nektar
nisse november nummer oase odder oktober oliven onkel onsdag ost ovn pakke panda pande papegoje papir paraply park pasta pastel pause peber pedal pejs
pelikan pensel perle pilot pindsvin pingvin pirat pizza plade plads planet planke plastik pokal pollen pony popcorn porre port postbud postkort pote
potte prik prins pude pumpe punkt radio radise raket ramme raps ravn reb rede regn regnbue reje rejse reol ridder ring ris rive robot rod rokke roman
ror rosa rose rosin rumskib rundtur safari saft saks salat salt sand sandal sang sardin saturn sav selleri seng sennep side signal sild silke silo
skab skak ske skema ski skitur skjorte skole skorsten skov skovl skovtur skrue skuffe skulder sky slange slik slot smed smil sne snebold snegl snemand
snor snude sodavand sofa sofapude sok sol solsikke solskin solsort solur sommer sovs spade spand spejl spil spinat spor spurv stadion stald stamme
start station stempel sten sti stige stik stjerne stol stork storm strand stribe stue sukker sump suppe svamp svane tablet tag tagsten tanke tape
taske tavle teater tekst telefon telt tennis terning tiger time tirsdag titel toast tog togtur tomat torden tornado torsdag torsk torv traktor trappe
trekant trold tromle trompet tulipan tun tunnel tur turban turist uge ugle uld ulv vaffel vand vandfald vanilje vante varme vase vej ventil vest
vimpel vindue vinge vinter violet violin vippe vogn vulkan weekend zebra";

        public static readonly string[] Words = List.Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        // Tegn, som også er til at finde på et tastatur og sige i telefonen.
        static readonly string[] Signs = { "!!", "##", "**", "++" }, SignNames = { "to udråbstegn", "to havelåger", "to stjerner", "to plustegn" };
        /// <summary>Et bogstav, et tal og et tegn er altid med. Kortere end dette afvises mange steder.</summary>
        public const int MinLength = 12;

        public readonly string[] Parts;
        public readonly string Number, Sign, Joint;
        EasyCode(string[] parts, string number, string sign, string joint) { Parts = parts; Number = number; Sign = sign; Joint = joint; }

        public string Text { get { return string.Join(Joint, Parts) + Joint + Number + Sign; } }
        /// <summary>Sådan læses koden op, fx i telefonen.</summary>
        public string Spoken
        {
            get
            {
                return Parts[0] + " med stort " + Parts[0][0] + ", " + string.Join(", ", Parts.Skip(1)) + ", " + string.Join(" ", Number.ToCharArray())
                    + (Joint == "" ? "" : ", alle med bindestreg imellem") + ", " + SignNames[Array.IndexOf(Signs, Sign)];
            }
        }

        public static EasyCode New(int words, bool hyphen)
        {
            while (true)
            {
                var p = new List<string>();
                while (p.Count < words) { string w = Words[Pick(Words.Length)]; if (!p.Contains(w)) p.Add(w); }
                p[0] = char.ToUpperInvariant(p[0][0]) + p[0].Substring(1);
                // To eller tre cifre. Alle tal fra 10 til 999 er lige sandsynlige.
                var c = new EasyCode(p.ToArray(), (10 + Pick(990)).ToString(), Signs[Pick(Signs.Length)], hyphen ? "-" : "");
                if (c.Text.Length >= MinLength) return c;
            }
        }

        /// <summary>Et tilfældigt tal fra 0 til n - 1 fra Windows' sikre generator. Resten kasseres, så alle er lige sandsynlige.</summary>
        internal static int Pick(int n)
        {
            var b = new byte[4];
            uint limit = uint.MaxValue - uint.MaxValue % (uint)n;
            using (var r = new RNGCryptoServiceProvider())
                while (true) { r.GetBytes(b); uint v = BitConverter.ToUInt32(b, 0); if (v < limit) return (int)(v % (uint)n); }
        }
    }

    public static class CodeDialog
    {
        // Huskes, så længe programmet kører.
        static int words = 3;
        static bool hyphen;

        /// <param name="use">Teksten på knappen, der bruger koden og lukker vinduet, eller null.</param>
        /// <returns>Koden, hvis der blev trykket på den knap, ellers null.</returns>
        public static string Ask(App app, Window owner, string use, bool toCustomer)
        {
            var w = Ui.Load<Window>("Code.xaml");
            Native.DarkFrame(w, false); w.Icon = app.WindowIcon;
            if (owner != null) w.Owner = owner;
            else { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Topmost = true; Native.PlaceAtCursor(w); }
            var shown = w.Get<TextBlock>("Shown"); var say = w.Get<TextBlock>("Say"); var status = w.Get<TextBlock>("Status"); var advice = w.Get<TextBlock>("Advice");
            Button ok = w.Get<Button>("Ok"), copy = w.Get<Button>("Copy"), cust = w.Get<Button>("Cust"), again = w.Get<Button>("Again");
            var dash = w.Get<CheckBox>("Hyphen");
            var count = new[] { w.Get<RadioButton>("W2"), w.Get<RadioButton>("W3"), w.Get<RadioButton>("W4") };
            EasyCode code = null; string result = null;

            Action make = () =>
            {
                code = EasyCode.New(words, hyphen);
                shown.Inlines.Clear();
                // Skiftende farver viser, hvor det ene ord slutter, og det næste begynder.
                for (int i = 0; i < code.Parts.Length; i++)
                    shown.Inlines.Add(new Run(code.Parts[i] + code.Joint) { Foreground = (Brush)w.FindResource(i % 2 == 0 ? "Fg" : "Accent") });
                shown.Inlines.Add(new Run(code.Number) { Foreground = Look.Ink(Kind.Command) });
                shown.Inlines.Add(new Run(code.Sign) { Foreground = Look.Ink(Kind.Secret) });
                System.Windows.Automation.AutomationProperties.SetName(shown, code.Text);
                say.Text = code.Spoken;
                advice.Text = words == 2 ? "To ord er kun til midlertidige koder, som skal skiftes ved første login."
                    : words == 3 ? "Tre ord passer til almindelige logins, helst sammen med totrinsgodkendelse." : "Fire ord er til wifi, administratorer og andet, der skal holde længe.";
                status.Text = "";
            };
            for (int i = 0; i < count.Length; i++) { int n = i + 2; count[i].IsChecked = n == words; count[i].Checked += delegate { words = n; make(); }; }
            dash.IsChecked = hyphen;
            dash.Click += delegate { hyphen = dash.IsChecked == true; make(); };
            again.Click += delegate { make(); };
            copy.Click += delegate { status.Text = app.Copy(code.Text, true) ? "Kopieret" : "Kunne ikke kopiere. Prøv igen."; };
            cust.Click += delegate { if (FactDialog.Ask(app, w, "", null, new ClipItem { Text = code.Text, Kind = Kind.Secret }) != null) status.Text = "Lagt til kunden"; };
            ok.Click += delegate { result = code.Text; w.DialogResult = true; };
            ok.Show(use != null); ok.Content = use; cust.Show(toCustomer);
            if (use == null) { copy.Style = (Style)w.FindResource("Primary"); copy.IsDefault = true; }
            w.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
                else if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control || e.Key == Key.F5) { make(); e.Handled = true; }
            };
            make();
            w.ContentRendered += delegate { w.Activate(); (use != null ? ok : copy).Focus(); if (owner == null) Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(w).Handle); };
            w.ShowDialog();
            return result;
        }
    }
}
