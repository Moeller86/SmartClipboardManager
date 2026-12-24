# Smart Clipboard

Udklipshistorik til Windows 11 med IT-handlinger. Kræver ingen installation og ingen administratorrettigheder; .NET Framework 4.8 følger med Windows 11.

## Kom i gang
1. Hent og kør `SmartClipboard.msi` under Releases. Den installerer kun for dig og kræver ikke administrator. Vil du ikke installere, kan du bruge `SmartClipboard.exe` alene.
2. Hverken MSI-filen eller programmet er signeret, så SmartScreen kan advare første gang.
3. Tryk **Ctrl + ½** for at åbne historikken. Genvejen kan ændres i Indstillinger.

## Taster i popuppen
| Tast | Gør |
|---|---|
| Skriv | Søger i tekst, navn og type (fx `ip`) |
| Enter | Indsætter i det program, du kom fra |
| Ctrl + C | Kopierer uden at indsætte. Er der markeret tekst i et felt, kopieres kun den |
| Ctrl + B | Lægger billedet på udklipsholderen til en kunde |
| Ctrl + K | Ny kommando |
| Ctrl + G | Ny kode, der er nem at sige (se nedenfor) |
| Ctrl + N | Går til Noter. Er du der allerede, oprettes en ny note |
| Alt + K | Kører en PowerShell- eller CMD-kommando (se nedenfor) |
| Ctrl + S | Gemmer linjen til Fælles |
| Ctrl + D | Lægger linjen til en kunde (se nedenfor) |
| Ctrl + T | Skriver teksten som tastetryk (se nedenfor) |
| Højreklik | Alle valg for rækken: indsæt, kopiér, gem med navn og beskrivelse, handlinger og slet |
| Alt + bogstav | Kører handlingen, der står på knappen |
| Alt + F | Favorit til/fra |
| Shift + Delete eller krydset | Sletter linjen, også fra udklipsholderen, hvis den ligger der. Gemte ting skal bekræftes ved klik på krydset |
| Ctrl + Shift + Delete | Rydder hele historikken og tømmer udklipsholderen. Tryk to gange i popuppen. Det gemte bliver |
| Tab | Skifter mellem historik, favoritter, kommandoer, fælles, kunder og noter |

## Opdatering
Programmet søger kun efter en ny version, når du selv beder om det: **Søg efter opdatering** i Indstillinger eller i menuen ved uret. Findes der en, hentes den, og programmet genstarter i den nye version med det samme. Ændringer i Indstillinger, der ikke er gemt, går tabt ved genstarten.

Filen godtages kun fra dette lager, når kontrolsummen fra GitHub passer, og versionen er nyere. Ligger programmet et sted, du ikke må skrive, fx Program Files, opdaterer det ikke sig selv.

## Kommandoer
- Kopierede PowerShell-, CMD- og Linux-kommandoer genkendes automatisk. **Ny kommando** eller **Gem kommando** lægger dem under Kommandoer. De bliver kun favoritter, hvis du selv sætter stjernen.
- Når du gemmer, foreslår programmet op til tre navne ud fra kommandoen. Klik på et for at bruge det. Det sker uden net, og adgangskoder tages ikke med i navnet.
- **Forklar** bruger et indbygget opslag med ca. 14.000 kommandoer og virker uden net. Kendes kommandoen ikke, søges der online. **Gem som beskrivelse** gemmer forklaringen.
- **Eksempler online** henter eksempler fra tldr-pages. **Dokumentation** åbner den officielle side i browseren.
- Ved onlineopslag sendes kun kommandoens navn, aldrig parametre eller resten af teksten.
- Programmet kører aldrig kommandoer. En gemt kommando indsættes uden afsluttende linjeskift. Består den af flere linjer, kan terminalen køre de første med det samme.
- Beskrivelserne er på engelsk, og nogle AD- og Exchange-tekster er fra 2021-2022. Tjek dokumentationen, før du kører noget, der ændrer data.

## Felter
Skriv `{bruger}` eller med standardværdi `{server=srv01}` i en favorit eller gemt kommando. Når du bruger den, bliver du spurgt om værdierne og ser den færdige tekst, før den indsættes.

- Samme felt må bruges flere gange; du bliver kun spurgt én gang.
- Alle felter skal udfyldes. **Indsæt uændret** springer felterne over.
- I kommandoer sættes anførselstegn automatisk, når værdien kræver det, fx `Bo Jensen` til `'Bo Jensen'`. Se altid den færdige kommando igennem.
- Sidste værdi foreslås næste gang, indtil programmet lukkes. Felter med navne som `kode`, `password` eller `token` huskes ikke, og den færdige tekst kommer ikke i historikken.

## Fælles: del med kolleger
**Opsætning, én gang pr. person**
1. Lav en mappe i SharePoint, og giv kollegerne adgang til at redigere.
2. Åbn mappen i SharePoint, og vælg **Synkroniser**, så den findes på pc'en.
3. Vælg mappen under **Indstillinger**, og skriv dit navn.
4. Anbefales: Højreklik på mappen i Stifinder, og vælg **Behold altid på denne enhed**.

**Brug**
- Højreklik på en kommando eller tekst, og vælg **Gem til Fælles** (Ctrl + S). Du deler en kopi; din egen ændres ikke.
- Alle kan rette og slette. Man ser, hvem der har delt og sidst rettet. Slettede ting kan hentes fra SharePoints papirkurv, og tidligere udgaver ligger i versionshistorikken.
- Retter to personer det samme, spørger programmet. Når ændringer først mødes i skyen, kan OneDrive lave en konfliktkopi; begge vises så.
- Uden net bruges den seneste kopi, og du kan ikke dele, hvis mappen ikke kan nås.

**Sikkerhed**
- Filerne er almindelig læsbar tekst. Alle med adgang til mappen kan læse dem. Kundemapper deles ikke.
- Programmet advarer, hvis teksten ligner en adgangskode, men fanger ikke alt. Brug felter som `{kode}`.
- Se en fælles kommando igennem, før du kører den; en kollega kan have ændret den.

## Hjælp til at skrive kommandoer og scripts
- **Forslag, mens du skriver:** skriv fx `get-adu` i Indhold. **Tab** indsætter det øverste forslag, og pilene vælger et andet. Skriv `aduser` for at finde alle kommandoer om AD-brugere.
- **Find kommando...** søger på, hvad du vil gøre, fx `giv adgang til kalender`. Øverst vises færdige kommandoer med felter som `{bruger}`, derefter resten af opslaget.
- Alt ligger i programmet og virker uden net. Prøv altid en ny kommando af på noget ufarligt først.

## Kør en kommando
**Kør...** (Alt + K) åbner en PowerShell- eller CMD-kommando i et nyt vindue, som bliver stående, så du kan se svaret.

- Du ser altid hele kommandoen, før den køres. Felter som `{bruger}` udfyldes først.
- Programmet advarer, hvis kommandoen fx sletter, genstarter eller henter skjult kode. Så er Enter ikke nok; du skal klikke på Kør. Advarslerne fanger ikke alt.
- **Kør som administrator** giver den almindelige forespørgsel fra Windows.
- Kommandoen står på kommandolinjen og kan derfor ses i logning på pc'en. Skriv ikke adgangskoder direkte i den.
- Hold musen over en kommando, og klik på det grønne play-ikon, for at køre den direkte fra listen. Den vises stadig først.
- Hele scripts køres fra en midlertidig fil i `%LocalAppData%\SmartClipboard\scripts`, som ryddes op efter et døgn. PowerShell-filer køres med RemoteSigned, medmindre virksomheden har en strammere politik.

**Længere scripts:** vælg **Ny kommando** og **Hent fra fil...**, eller sæt scriptet ind. Der er plads til 200.000 tegn. **Gem som fil** (Alt + S) på et script med flere linjer laver en .ps1-, .cmd- eller .sh-fil.

## Kundenoter: midlertidig dokumentation
Saml oplysninger undervejs, og kopiér dem samlet til kundens Word-fil bagefter.

1. Vælg en linje, og tryk **Ctrl + D**, eller højreklik og vælg **Læg til kunde**.
2. Vælg kunden på listen, eller skriv for at søge. Et nyt navn opretter kunden. Udfyld emne (fx Printer) og hvad det er (fx IP-adresse). Kunde og emne huskes til næste gang.
3. Åbn fanen **Kundenoter** i hovedvinduet, og vælg **Kopiér til Word**. Hvert emne bliver en overskrift med en tabel under.
4. Vælg **Færdig**, når det er dokumenteret. Mappen slettes automatisk 30 dage efter.

**Kundenoter i popuppen**
- Fanen **Kundenoter** viser kundemapperne, og til højre ses den valgte kundes note og oplysninger. Enter eller dobbeltklik åbner kunden i listen, og Enter på en oplysning indsætter den. Esc går tilbage.
- Søg på tværs med fx `bager printer`. Skjulte koder vises som prikker, men indsættes rigtigt. Selve koden kan ikke findes ved søgning.
- **Ctrl + C** på en kunde kopierer hele mappen til Word.

**Billeder**
- Tag et skærmklip med Win + Shift + S, åbn popuppen, og tryk **Ctrl + B**.
- På fanen Kundenoter kan du også bruge **Ctrl + V**, **Nyt billede** eller trække filer ind.
- Billederne gemmes krypteret og kommer med til Word under det rigtige emne. Store billeder formindskes til højst 2560 punkter, og skjulte data som GPS-position fjernes.

**Godt at vide**
- Koder vises skjult og gemmes krypteret, men **kommer med i klartekst**, når du kopierer til Word.
- En kode, du lægger til en kunde, skjules også i historikken og glemmes der efter 5 minutter, medmindre du selv har gemt den.
- Mapper udløber ikke, før de er markeret som dokumenteret. Efter en uge viser listen, at de venter.
- Mapperne ligger på denne pc og i din datamappe, hvis du har valgt en.

## Noter
- **Generelle noter** ligger på fanen **Noter** med en overskrift og en tekst. **Gem** (Ctrl + S) gemmer med det samme, og noten gemmes også, mens du skriver. Uden overskrift vises første linje i listen.
- Når en note kopieres eller indsættes, kommer kun teksten med, ikke overskriften.
- **Hurtig note:** åbn popuppen, tryk **Ctrl + N**, skriv noten, og tryk Enter. **Ctrl + Enter** gemmer en ny, også når søgningen rammer en eksisterende note.
- I popuppen vises den valgte note i fuld længde til højre. Klik i den, eller tryk **Ctrl + E**, for at rette. Esc går tilbage til søgningen. Enter indsætter noten, og **Ctrl + O** åbner den i hovedvinduet.
- **Noter om en kunde** skrives øverst på kunden i hovedvinduet eller med **Ctrl + E** på kunden i popuppen. De er til dig selv og kommer kun med til Word, hvis du sætter flueben ved **Tag noten med til Word**. Kundens note slettes sammen med mappen.
- Noter gemmes krypteret og udløber ikke. De skjules ikke på skærmen, så læg koder på en kunde i stedet.

## Ny kode
**Ny kode** (Ctrl + G) laver en adgangskode af almindelige danske ord, fx `Kaffehundregn47!!`.

- Koden har et stort bogstav, små bogstaver, 2-3 tal og to ens tegn og er på mindst 12 tegn. Under den står, hvordan den siges i telefonen.
- Ordene er uden æ, ø og å, så de også kan tastes på et fremmed tastatur. Tegnene kan ligge et andet sted.
- Vælg 2, 3 eller 4 ord. To ord er kun til midlertidige koder. Ordene trækkes med Windows' sikre tilfældighedsgenerator.
- Kopieres koden, holdes den ude af historikken, Win + V og skyen. Den gemmes kun, hvis du vælger **Læg til kunde**.
- Findes også som **Lav en kode...**, når du opretter en oplysning på en kunde.

## Vis på mobil
**Vis på mobil** (Alt + Q) viser linjen som en QR-kode. Peg mobilens kamera på den: links kan åbnes, og tekst kan kopieres.

- Koden laves på pc'en, og intet sendes over nettet. Mobilen behøver ingen app eller konto.
- Der er plads til cirka 1.000 tegn. Billeder kan ikke overføres på den måde.
- Findes også på noter og ved højreklik på en kundes oplysning. Alle, der kan se skærmen, kan scanne koden.

## Skriv som tastetryk
Til steder hvor Ctrl + V ikke virker, fx konsoller til virtuelle maskiner, KVM og login-billeder.

1. Vælg linjen, og tryk **Ctrl + T**, eller brug højreklik.
2. Vælg tastaturet i den anden ende: **Som denne pc**, **Engelsk (US)** eller **Kun Windows-programmer**. Det sidste kan skrive alle tegn, men virker normalt ikke i konsoller.
3. Klik dér, hvor teksten skal stå. Skrivningen begynder efter to sekunder. **Esc** stopper.

- Skifter fokus til et andet vindue, stopper skrivningen med det samme.
- Hvert linjeskift bliver til Enter. Programmet spørger først ved flere linjer og ved lange tekster.
- Bliver tegn forkerte, er det næsten altid tastaturvalget. Mangler der tegn, så sæt pausen mellem tastetryk op i Indstillinger.
- Vinduer der kører som administrator, kræver at Smart Clipboard også gør.
- Prøv altid med ufarlig tekst først, især før adgangskoder.

## Privatliv
- Historikken ligger i `%LocalAppData%\SmartClipboard`, krypteret med Windows DPAPI til din bruger. Intet sendes ud af computeren, medmindre du selv vælger ping, DNS, RDP, SSH, et onlineopslag eller åbner et link.
- Kopieringer, som en password manager har mærket som private, registreres ikke.
- Tekst der ligner adgangskoder, CPR- eller kortnumre vises skjult, holdes kun i hukommelsen og glemmes efter 5 minutter. Genkendelsen er et kvalificeret gæt og fanger ikke alle adgangskoder. Gør du sådan en tekst til favorit, gemmes den krypteret.
- Uventede fejl noteres i `fejl.log` samme sted, uden kopieret tekst.
- Resten slettes efter 24 timer. Favoritter og gemte kommandoer bliver.

## Installation med MSI
- Uden videre installeres programmet i `%LocalAppData%\Programs\Smart Clipboard` med genvej i startmenuen. Her virker **Søg efter opdatering** som ellers.
- **Udrulning til alle, fx med Intune:** `msiexec /i SmartClipboard.msi ALLUSERS=1 MSIINSTALLPERUSER="" /qn`. Programmet ligger så i Program Files, og nye versioner skal rulles ud på samme måde.
- **Udrulning til den enkelte bruger:** `msiexec /i SmartClipboard.msi /qn` i brugerens egen kontekst.
- Afinstallation fjerner programmet, men lader dine data ligge i `%LocalAppData%\SmartClipboard`.

## Dine data og backup
Fra start ligger alt i `%LocalAppData%\SmartClipboard` på denne pc og er låst til din Windows-bruger. Dør pc'en, er det væk, også selv om programfilen ligger i OneDrive.

**Datamappe**
1. Åbn **Indstillinger**, vælg **Datamappe...**, og vælg en mappe, fx din OneDrive. Den skal kun være din egen.
2. Vælg en adgangskode, og gem den i din password manager. Uden den kan ingen åbne mappen på en ny pc.
3. På en ny pc vælger du den samme mappe og skriver koden. Så hentes det hele.

- Med kommer kunder, billeder, noter, favoritter og gemte kommandoer. Historikken og indstillingerne bliver på pc'en.
- Pc'en har altid sin egen kopi, så alt virker uden net. Ændringer lægges i mappen efter få sekunder, og nyt fra andre pc'er hentes hvert halve minut.
- Retter to pc'er det samme, beholdes begge udgaver.
- Filerne er krypteret med AES-256 og kontrolleret med HMAC. Nøglen låses med adgangskoden (PBKDF2-SHA512).
- Datamappen beskytter ikke mod, at du selv sletter noget: sletningen følger med. Brug versionshistorikken i OneDrive til at gå tilbage.
- Læg helst selve programmet i en lokal mappe, så to pc'er ikke opdaterer den samme fil.

## Begrænsninger
- Kun tekst. Billeder, filer og formatering gemmes ikke.
- Windows tillader ikke indsætning i programmer, der kører som administrator. Teksten ligger klar til Ctrl + V.

## Byg selv
Åbn `SmartClipboard.csproj` i Visual Studio, eller kør `dotnet build -c Release` på Windows. XAML-filerne i `ui` indlæses ved start.

- `installer` MSI-pakken og afprøvningen af den
- `src\Detector.cs` genkender typer
- `src\Actions.cs` handlinger
- `src\CmdRef.cs` genkendelse, forklaring og onlineopslag af kommandoer
- `src\Customers.cs`, `src\CustomerViews.cs` kundemapper
- `src\Notes.cs` noter
- `src\Vault.cs` datamappen: kryptering, fletning og synkronisering
- `src\Qr.cs` QR-kode til mobilen
- `src\Helper.cs` forslag og færdige kommandoer
- `src\Runner.cs` kør kommandoer
- `src\Pictures.cs` billeder og Word-formatet
- `src\Shared.cs` den fælles mappe
- `src\Fields.cs` felter i gemte tekster
- `src\Namer.cs` navneforslag
- `src\Updater.cs` opdatering fra GitHub
- `src\Store.cs` historik, favoritter, kryptering
- `src\Native.cs` Win32
- `src\Look.cs` ikoner, farver og syntaksfarvning
- `src\Typer.cs` skriv som tastetryk
- `src\Views.cs` popup, hovedvindue, indstillinger
- `src\App.cs` opstart, ikon ved uret, genvejstast

## Kilder
Det indbyggede opslag (`ui\commands.gz`) er uddrag, forkortet og renset for formatering, fra Microsofts dokumentation (PowerShell-Docs, windows-powershell-docs, office-docs-powershell, windowsserverdocs) og tldr-pages (tldr-pages team og bidragydere). Begge er udgivet under CC BY 4.0: https://creativecommons.org/licenses/by/4.0/

## Udgiv en ny version
1. Ret `<Version>` i `SmartClipboard.csproj` og versionen i `app.manifest`, og beskriv ændringerne øverst i `CHANGELOG.md`.
2. Send ændringerne til `main`, og vent til bygningen er grøn.
3. Gå til **Actions**, **Byg**, **Run workflow** på GitHub. Så bygges programmet, og udgivelsen oprettes med teksten fra `CHANGELOG.md`.

Lageret skal være offentligt, for at programmet kan hente opdateringer uden login.
