# TranscrAI

Met TranscrAI voor Windows 11 en Android kun je gesprekken lokaal transcriberen en van een transcript een document maken. Op Windows kun je meeschrijven, dicteren en notities ordenen in projecten met pagina’s, subpagina’s en Mermaid-diagrammen. Je kunt je AI-harness via [MCP](docs/mcp.md) toegang geven tot gekozen projecten. Zie de [MVP-scope](docs/mvp.md) en de goedgekeurde Leesblad-ontwerpen voor [Windows](design/transcrai-leesblad.figcraft) en [Android](design/ANDROID.md).

## Git-controle instellen

Voer na het klonen `npm ci` uit in de repomap met Node.js 22 of nieuwer. Daarmee activeer je de lokale Husky-hook. Bij een commit controleert Secretlint gestagede tekst op onder meer API-sleutels, tokens, privésleutels en lokale Windows-paden. De hook weigert ook gestagede bestanden die volgens Git genegeerd horen te worden, zoals `.env` en releasesleutels.

Met `npm run lint:secrets` controleer je de gestagede wijzigingen ook handmatig. De hook herkent bovendien JKS- en JCEKS-keystores aan hun bestandskop of Base64-waarde, ook na hernoemen. De controle scant geen oudere commits en is geen algemene scanner voor binaire bestanden.

## Automatische builds

Pull requests naar `main` bouwen Windows en maken één Android-release-APK voor ARM64 en x64. De Android-controle draait ook bij wijzigingen in `Platforms/Android`, de Android-buildscripts of de releaseworkflow op een werkbranch. Hij test de updater, controleert het pakket en doorloopt de ondertekening met tijdelijke sleutels. Zo’n APK wordt niet verspreid. Een push of merge naar `main` start op zichzelf geen release.

Push een nieuwe versietag op de gewenste commit uit `main`. De `v` is optioneel. Gebruik bijvoorbeeld `v1.2.3` voor een stabiele release of `v1.2.3-rc.1` voor een release candidate. GitHub markeert versies met een prerelease-aanduiding als **Pre-release**. GitHub Actions publiceert de [GitHub Release](https://github.com/Nobonex/TranscrAI/releases) zodra zowel de Windows-downloads als de ondertekende Android-APK klaar zijn. Na publicatie controleert de workflow het updatekanaal, de bestandsnaam, de grootte en de SHA-256 van het Android-bestand bij GitHub.

- **Windows 11 x64:** installeer met de MSI of `Setup.exe`. Voor gebruik zonder installatie pak je de portable ZIP volledig uit en start je `TranscrAI.exe`.
- **Android ARM64 en x64:** open bij de eerste installatie `TranscrAI-android-arm64-x64.apk` op je telefoon en geef je browser of bestandsbeheerder desgevraagd toestemming voor **Onbekende apps installeren**. Gebruik voor volgende versies de ingebouwde updater.

### Windows-updates

Gebruik je versie 0.3.0 of ouder? Installeer de eerste versie met automatische updates eenmalig handmatig. Daarna controleert TranscrAI bij het starten GitHub Releases en downloadt een nieuwe versie op de achtergrond. Velopack installeert de update zodra je de app afsluit. Bij een open opname rond je eerst de opname af. Onder **Instellingen → App-updates** zie je de versie en de status en kun je zelf op updates controleren.

**Prereleases ontvangen** staat standaard uit. Zet de schakelaar aan om ook testversies te ontvangen. Zet je hem weer uit, dan zoekt TranscrAI direct naar een stabiele versie, ook als die ouder is dan de geïnstalleerde prerelease. Een klaargezette prerelease wordt dan niet geïnstalleerd.

De releaseworkflow publiceert `releases.win.json` en het bijbehorende `*-full.nupkg` naast de installers. Laat beide bestanden bij dezelfde GitHub Release staan. Lokale ontwikkelbuilds zonder Velopack-installatie controleren niet op updates.

### Android-updates

TranscrAI controleert bij het starten op nieuwe versies en bij terugkeer naar de app als de vorige controle ten minste zes uur geleden is. Bij een mislukte controle probeert de app het bij terugkeer na een kwartier opnieuw. TranscrAI kiest de hoogste geschikte versie met een volledig geüploade Android-APK. Windows-releases zonder APK en oude testbestanden tellen niet mee.

Op een verbinding die Android als onbeperkt aanmerkt, downloadt TranscrAI een nieuwere versie automatisch. Bij een datalimiet kies je zelf **Update downloaden**. Tik bij **Sessies** op de update of ga naar **Instellingen → App-updates** en kies **Update installeren**. Geef TranscrAI de eerste keer installatietoestemming en bevestig de update in Android. Een opname onderbreekt een lopende download. Installeren kan zodra de opname is afgerond. Je sessies en modellen blijven bij een normale update bewaard.

**Prereleases ontvangen** staat standaard uit. Zet de schakelaar aan om ook testversies te ontvangen. Zet je hem op een prerelease weer uit, dan biedt TranscrAI de nieuwste beschikbare stabiele Android-versie aan, ook als het versienummer lager is. Teruggaan naar een oudere versie vraagt altijd om een handmatige download. De app onthoudt je kanaalkeuze.

Oudere test-APK’s hebben een debughandtekening. Android weigert een update als de ondertekening verschilt. Exporteer belangrijke documenten en stel benodigde opnamebestanden veilig vóór je zo’n testinstallatie verwijdert. Verwijderen wist de lokale appgegevens.

### Android-releases ondertekenen

Voor een losse, officieel ondertekende APK kies je op GitHub **Actions → Release TranscrAI → Run workflow**, selecteer je `main` en vul je een uniek versienummer in. Download het artefact `release-android` uit de geslaagde run. Deze handmatige build maakt geen tag of GitHub Release aan en wordt dus niet aangeboden aan andere installaties. De workflow stopt als een verplichte sleutel ontbreekt of de ondertekening mislukt.

Android 17 en nieuwer controleren twee handtekeningen via APK Signature Scheme v3.2: ECDSA en ML-DSA-65. Android 10 t/m 16 controleren de v3-handtekening van de oorspronkelijke releasesleutel. Dit werkt voor APK’s uit GitHub Releases. Gebruik voor stabiele versies en prereleases dezelfde drie sleutels. De appbuild gebruikt JDK 21, het ondertekenen gebruikt JDK 25. [Android-specificatie voor v3.2](https://source.android.com/docs/security/features/apksigning/v3-2)

**Eenmalig instellen.** Open PowerShell in een beveiligde map buiten de repo. Gebruik `keytool` uit JDK 25. Heb je al een releasesleutel, maak dan eerst een back-up van die keystore en ga direct naar stap 2 met je bestaande bestand.

1. Maak voor een **nieuwe app** de oorspronkelijke RSA-sleutel aan:

   ```powershell
   keytool -genkeypair -keystore transcrai-release.jks -storetype JKS -alias transcrai -keyalg RSA -keysize 3072 -validity 10000
   ```

2. Voeg de twee nieuwe sleutels toe aan dezelfde keystore. Gebruik voor beide privésleutels hetzelfde sleutelwachtwoord als voor de oorspronkelijke sleutel. Bewaar een beveiligde back-up van het bijgewerkte bestand en de wachtwoorden.

   ```powershell
   keytool -genkeypair -keystore transcrai-release.jks -alias transcrai-hybrid -keyalg EC -groupname secp384r1 -validity 10000
   keytool -genkeypair -keystore transcrai-release.jks -alias transcrai-pqc -keyalg ML-DSA-65 -validity 10000
   ```

3. Bewaar de **hele bijgewerkte keystore** als GitHub Actions Secret. Base64 is geen versleuteling. Houd ook de gecodeerde waarde buiten Git, logs en chat. Onderstaande opdracht stuurt die waarde rechtstreeks naar de geheime instelling met de GitHub CLI.

   ```powershell
   $bestand = (Resolve-Path .\transcrai-release.jks).Path
   [Convert]::ToBase64String([IO.File]::ReadAllBytes($bestand)) | gh secret set ANDROID_KEYSTORE_BASE64 --repo Nobonex/TranscrAI
   ```

   Controleer bij **Settings → Secrets and variables → Actions** ook `ANDROID_KEY_ALIAS` (de oorspronkelijke alias, bijvoorbeeld `transcrai`), `ANDROID_STORE_PASS` (keystorewachtwoord) en `ANDROID_KEY_PASS` (sleutelwachtwoord). De workflow gebruikt de vaste aliassen uit stap 2 voor de hybride handtekeningen.

**Later overstappen.** De oorspronkelijke sleutel ondertekent het rotatiebewijs voor elk van de twee nieuwe sleutels. Zo kan Android 17 een bestaande klassieke installatie in-place bijwerken. Heeft die installatie nog een updater die exact hetzelfde certificaat eist, open dan de eerste hybride APK eenmalig vanuit de officiële GitHub Release en bevestig de update in Android. Publiceer ook een hybride stabiele APK vóór je gebruikers laat terugschakelen vanaf een hybride prerelease.

De versietag bepaalt het zichtbare versienummer en de volgorde van updates (SemVer). Onderling uitwisselbare Android-releases gebruiken dezelfde `versionCode` (1000000). Daardoor kan Android beide kanten van een kanaalwissel over de bestaande installatie heen uitvoeren. Houd opgeslagen sessies en instellingen in prereleases leesbaar voor de stabiele versie. De app controleert de SHA-256 van het GitHub-releasebestand, de pakketnaam, de versienaam, de versiecode en het ondertekeningscertificaat voordat Android de APK opent. Ook een eerder gedownloade APK wordt opnieuw gecontroleerd. Test de updater met `dotnet run --file scripts/test-android-updates.cs`.

## Bouwen op Windows

Vereist de .NET 11 SDK, de `maui-windows`-workload en Node.js 22 of nieuwer met npm. De Windows-build installeert de vastgelegde pakketten uit `src/NoteEditor` en bundelt de editor, lettertypen, Mermaid en licenties in `NoteEditor` naast de app. Op de gebruikers-pc gebruikt de editor de Microsoft Edge WebView2 Runtime van Windows 11 en werkt hij offline. Gebruik voor een geïnstalleerde systeem-SDK:

```powershell
dotnet workload install maui-windows
dotnet build src/TranscrAI/TranscrAI.csproj -p:TargetFrameworks=net11.0-windows10.0.22621.0
```

Is de SDK projectlokaal in `.dotnet` geïnstalleerd, gebruik dan `.\.dotnet\dotnet.exe` in beide opdrachten, zodat de workload bij dezelfde SDK terechtkomt.

### Openen in Visual Studio met een projectlokale SDK

Sluit de oplossing als die al open is en start vanaf de repomap:

```powershell
.\Open-TranscrAI.ps1
```

Visual Studio kan via `global.json` de lokale SDK vinden, maar zonder deze startmethode de MAUI-workload in de systeeminstallatie zoeken. Daardoor blijft `MauiVersion` leeg en meldt NuGet `NU1015` voor `Microsoft.Maui.Controls`. Het script wijst alleen het nieuwe Visual Studio-proces naar de projectlokale SDK en workload. Installeer voor de volledige oplossing zowel `maui-windows` als `maui-android`.

## Lokaal uitvoeren

Maak desgewenst een zelfstandige Windows x64-map, inclusief de runtimes:

```powershell
dotnet publish src/TranscrAI/TranscrAI.csproj -f net11.0-windows10.0.22621.0 -p:TargetFrameworks=net11.0-windows10.0.22621.0 -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true
```

Voor de Windows-installers heeft Velopack ook de x64-runtime van .NET 10 nodig in dezelfde .NET-installatie. Maak de installers met:

```powershell
dotnet tool restore
dotnet vpk pack --packId TranscrAI --packTitle TranscrAI --packAuthors Nobonex --packVersion 0.1.0 --packDir src/TranscrAI/bin/Release/net11.0-windows10.0.22621.0/win-x64/publish --mainExe TranscrAI.exe --runtime win-x64 --msi --outputDir Releases
```

Start `TranscrAI.exe` vanuit de gegenereerde `publish`-map.

### TranscrAI instellen (Windows)

De eerste keer opent de installatiewizard. Je kunt zonder account doorgaan, **Overslaan** kiezen of de wizard later openen via **Instellingen → Installatiewizard openen**. Bij een upgrade blijven bestaande modelkeuzes behouden.

1. **Transcriptie.** Kies een taal en gebruik het advies voor deze pc of selecteer zelf een model. Parakeet en Voxtral schakelen de taal naar **Automatisch**.
2. **Extra functies.** Chat, automatische grammaticacorrectie, sprekerherkenning en automatische Teams-opname zijn optioneel. Chat en grammatica delen één taalmodel. Bij bestaande Teams-automatisering pauzeert de detectie zolang de wizard openstaat.
3. **Audiobronnen.** Kies een microfoon, systeemgeluid of beide. **Geluid testen** meet de geselecteerde bronnen maximaal tien seconden zonder bestanden te maken. De gekozen apparaten worden de standaard voor handmatige opnames. Bij een ontbrekend apparaat kun je later een ander kiezen.
4. **Installatie.** Controleer de keuzes en de totale downloadgrootte. TranscrAI telt alleen ontbrekende of ongeldige modellen mee en hergebruikt een gecontroleerd extern GGUF-bestand. Pas bij **Installeren** start de download. Na annuleren blijven eerder voltooide downloads beschikbaar. De keuzes worden na een geslaagde installatie toegepast.

Onder **Modellen** kun je de keuzes voor transcriptie, chat, grammatica en sprekers aanpassen. Hier staan ook de processor, het geïnstalleerde geheugen en de grafische kaarten. Het advies gebruikt de taalvoorkeur, het RAM en het aantal logische processors. De lokale modellen draaien op de CPU. **Advies toepassen** selecteert de modellen. Je start downloads zelf. Controleer de wizard en adviesregels met `dotnet run --file scripts/test-setup.cs` en `dotnet run --file scripts/test-model-advice.cs`.

Op Windows kies je een lokaal transcriptiemodel via **Modellen**. Op Android kan dat via **Nieuwe opname** en **Instellingen**. Op beide platforms kun je kiezen uit **Whisper Tiny** (32 MB), **Base** (60 MB), **Small** (190 MB), **Medium** (539 MB), **large-v3 Turbo** (574 MB), **large-v3** (1,08 GB), **NVIDIA Parakeet TDT 0.6B v3** (671 MB), **Parakeet Ultra** (671 MB) of **Mistral Voxtral Mini 4B Realtime** (2,83 GB). Whisper ondersteunt Nederlands, Engels en automatische taalherkenning per fragment. Bij korte fragmenten is een vaste taal vaak betrouwbaarder. Beide Parakeet-modellen en Voxtral werken uitsluitend met **Automatisch**. Alle combinaties zijn ook beschikbaar bij opnieuw transcriberen. Download elk gewenst model eenmalig. Daarna werkt transcriptie lokaal zonder account. Zie de [licenties en herkomst van de modellen](src/TranscrAI/Resources/Raw/LocalSpeech-Notices.txt).

**Parakeet Ultra.** Moondream heeft Parakeet v3 verder getraind voor 25 Europese talen, waaronder Nederlands, Engels en Duits. TranscrAI gebruikt de INT8-versie van sherpa-onnx op de CPU. Bij automatische taalkeuze adviseert de Windows-wizard Ultra vanaf 8 GB RAM en vier logische processors. Je bestaande modelkeuze blijft behouden. Je kunt v3 en Ultra naast elkaar installeren en afzonderlijk verwijderen.

**Voxtral op Android.** Het model werkt lokaal op de CPU en vraagt veel geheugen. De live tekst kan flink achterlopen, vooral bij twee audiobronnen. Met **Audio bewaren** kun je na afloop een ander model gebruiken. Kies een kleiner Whisper-model als je telefoon Voxtral niet kan laden.

**Voxtral op Windows 11 x64.** De Windows-build haalt de CPU/Vulkan-runtime van transcribe.cpp 0.6.0 op, controleert SHA-256 en pakt deze met `tar` uit. De map `Voxtral` hoort naast `TranscrAI.exe`. Het Q4_K_M-model wordt apart gedownload. TranscrAI gebruikt een lokaal hulpproces met Vulkan of, als dat niet lukt, de CPU. Op de CPU kan live tekst achterlopen. Twee actieve audiobronnen vragen meer videogeheugen dan één.

Op beide platforms krijgt elk audiospoor bij Voxtral een eigen context. Dit geldt ook voor dicteren op Windows. De tekst verschijnt per spraakpassage met tijdmarkeringen uit de spraakdetectie. Na circa twee minuten verwerkte spraak inclusief pauzemarges begint de volgende passage met een nieuwe context. Het model kan Nederlands en Engels herkennen; korte taalwisselingen blijven foutgevoelig. Met **Audio bewaren** kun je later een ander model proberen.

Voor een lokale integratietest: `dotnet run --file scripts/test-voxtral.cs -- <Windows-buildmap> <GGUF-bestand> <dev-map>`. Gebruik uit [FLEURS nl_nl](https://huggingface.co/datasets/google/fleurs/tree/main/data/nl_nl/audio) de bestanden `dev/15285589950436800967.wav` en `dev/165998319534607478.wav`. De test controleert installatie en verwijdering in een tijdelijke map. Voeg eventueel de map `Models` met Parakeet en Whisper large-v3 en een of meer korte WAV-bestanden (maximaal 16 seconden per stuk) toe om de modellen te vergelijken.

**Modellen verwijderen.** Ga op Windows naar **Modellen** of op Android naar **Instellingen**. Kies onder **Geïnstalleerde modellen** bij het gewenste model **Verwijderen** en bevestig. De twee sprekermodellen verwijder je samen. Met **Loskoppelen** blijft een zelfgekozen GGUF-bestand op je pc staan. Opnames, transcripties, sprekerlabels en notities blijven bewaard. Verwijder je het gekozen transcriptiemodel, kies of download dan een model voordat je weer opneemt.

- **Nieuwe opname:** kies microfoon, systeemgeluid of beide. Als **Audio bewaren** uit staat, verwijdert de app tijdelijke audio na geslaagde transcriptie en opslag.
- **Sessies:** het overzicht toont de nieuwste opnames eerst, met datum, duur en status. Zoek op titel, datum, status, project of transcripttekst. Open een opname om het transcript te lezen. In brede vensters staat de opnamelijst ernaast. Via **Sessies** keer je terug naar het overzicht met je zoekopdracht. Met **Project koppelen** wijs je een opname aan een bestaand of nieuw project toe. Klik op de projectnaam om te wisselen of los te koppelen. Bij het verlaten van het transcript slaat de app correcties op. Bij bewaarde audio vind je **Opnieuw transcriberen** en de taal- en modelkeuze onder **Audio-opties**. Bij bevestiging vervangt het nieuwe transcript ook handmatige correcties. Eerdere documenten blijven beschikbaar.
- **Document maken:** kies een workflow en een betaalroute: ChatGPT-abonnement of eigen OpenAI API-sleutel. Als het gekozen model en de route het ondersteunen, kun je ook het reasoningniveau instellen. Met de standaardkeuze bepaalt OpenAI het niveau. Pas bij **Concept genereren** wordt de getoonde transcripttekst naar OpenAI verstuurd. Controleer het concept en exporteer het als Word, PDF of beide.

### Minimaliseren naar het systeemvak (Windows)

Zet **Instellingen → Bij sluiten minimaliseren naar het systeemvak** aan om met **×** alleen het hoofdvenster te verbergen. Opnames en dictaten lopen door en het zwevende menu blijft beschikbaar als het aanstaat. De optie staat standaard uit.

Klik op het TranscrAI-pictogram in het systeemvak om het venster terug te halen. Het pictogram kan onder **Verborgen pictogrammen weergeven** staan. Klik er met rechts op en kies **Afsluiten** om TranscrAI te sluiten en eventuele gedownloade updates te installeren.

### Dicteren vanuit het zwevende menu (Windows)

Na de installatiewizard verschijnt een ronde knop boven andere vensters, ook als je TranscrAI minimaliseert. Sleep de knop naar een handige plek. TranscrAI onthoudt die positie. Via **Instellingen → Zwevend menu** zet je de knop uit of weer aan.

1. Zet de cursor in een tekstveld, bijvoorbeeld bij je AI-agent. Beweeg de muis over de knop of klik erop. Binnen TranscrAI kun je ook `Ctrl+Shift+D` gebruiken.
2. Kies **Luisteren** en spreek je tekst in. Pas dan gaat de microfoon aan. TranscrAI gebruikt de microfoon van **Nieuwe opname** en de taal en het lokale model uit **Modellen**. Systeemgeluid blijft buiten het dictaat.
3. Kies **Stoppen** om de laatste woorden te laten verwerken en de tekst te controleren. Kies daarna **Kopiëren**, of gebruik tijdens het luisteren meteen **Stoppen en kopiëren**. Plak de tekst met `Ctrl+V`.

Inklappen laat het luisteren doorgaan. **Dictaat annuleren** verwerpt de tekst. Na het stoppen kun je de tekst terugvinden via **Laatste dictaat**. Kopieer of wis de tekst voordat je opnieuw begint. Mislukt het kopiëren, dan blijft de tekst beschikbaar om het nogmaals te proberen.

Met het toetsenbord: open het menu binnen TranscrAI met `Ctrl+Shift+D`, kies met de pijltjestoetsen en bevestig met `Enter`. Na het stoppen kopieer je het dictaat met `Ctrl+C` als het dictaatvenster de focus heeft. `Esc` klapt het venster in. Met `Home`, `End`, `Page Up` en `Page Down` lees je een langer dictaat terug.

Een los dictaat maakt geen sessie of notitie aan. De app verwijdert de tijdelijke audio na afloop en houdt de tekst in het geheugen tot je het dictaat wist, opnieuw begint of de app sluit. Wissen in TranscrAI laat het Windows-klembord ongemoeid. Tijdens een lopende of gepauzeerde opname en tijdens dicteren in een notitie is **Luisteren** niet beschikbaar.

### Notities, projecten en dictatie (Windows)

- **Ordenen.** Open **Notities** en kies **Nieuw project**. Met de plus naast een project maak je een pagina; met de plus naast een pagina maak je een subpagina. De zoekbalk doorzoekt projecten, titels en notitietekst. Je kunt takken inklappen en de projectkolom verbergen via de titelbalk.
- **Schrijven.** **Nieuwe notitie** of `Ctrl+N` maakt een losse notitie. De eerste tekstregel dient als titel als je die leeg laat. TranscrAI bewaart een leeg concept zodra je iets toevoegt of het een vaste plek in de volgorde geeft. TranscrAI slaat automatisch op; `Ctrl+S` bewaart meteen.
- **Opmaak.** Bewerk koppen, tekst, lijsten, taken en links direct in de pagina. Onder **Meer opmaak** staan onder meer tabellen en codeblokken. Gebruik `Ctrl+B` voor vet, `Ctrl+I` voor cursief en `Ctrl+K` voor een link. Open een webadres met `Ctrl`+klik.
- **Diagrammen.** Kies **Mermaid-diagram invoegen**, typ `` ```mermaid `` op een eigen regel en druk op `Enter`, of plak een [Mermaid-codeblok](docs/mcp.md#diagrammen). Met **Bron bewerken** pas je de bron aan. De weergave verandert mee. Kies **Gereed** of druk op `Ctrl+Enter` om verder te schrijven. Klik op een breed diagram om in of uit te zoomen.
- **Verslepen.** Sleep de titel van een pagina naar een project, een andere pagina of **Losse notities**. Laat los op de gemarkeerde rij om de pagina daaronder te plaatsen. Bij een lijn boven of onder een pagina komt de notitie op hetzelfde niveau, vóór of na die pagina. Subpagina’s verhuizen mee. Je kunt ook **Paginaopties → Verplaatsen** gebruiken.
- **Verwijderen.** Verwijder je een pagina of project, dan komen de directe kinderen bij **Losse notities** en behouden zij hun eigen subpagina’s. Een opname blijft bestaan als je alleen de notitie verwijdert.
- **Vergaderen.** Kies tijdens een opname **Mijn notities** of, bij voldoende ruimte, **Naast elkaar**. **Tijd invoegen** zet de tijd van de opname bij de cursor. Ook tijdens een pauze kun je doorschrijven. Ga na afloop via **Openen in Notities** naar de pagina en via **Opname openen** terug naar het gesprek.
- **Dicteren.** Kies **Dicteren** in een notitie of bij een opgeslagen opname. De gekozen microfoon, taal en het lokale transcriptiemodel leveren tekst bij de cursor. **Dictaat stoppen** verwerkt de laatste woorden en verwijdert de tijdelijke audio. Tijdens een lopende of gepauzeerde opname is de microfoon gereserveerd. Automatische Teams-opname wacht tot het dicteren is afgerond.
- **AI-harness.** Onder **Koppelingen → MCP** deel je per project notities en gekoppelde transcripties met een lokaal harness dat bijvoorbeeld een cloudmodel gebruikt. Alleen notities kunnen ook bewerkbaar zijn. Een opname en de bijbehorende notitie koppel je afzonderlijk. Projecten beginnen privé. Zie [MCP instellen, rechten en voorbeelden](docs/mcp.md).

De pagina-inhoud staat in `notities.json` in de sessiemap; `notitieprojecten.json` in de appgegevens bevat de hiërarchie, opnamekoppelingen en MCP-rechten. Bestaande platte notities blijven leesbaar. Bewerkte pagina’s bewaren ook Markdown en de precieze opmaak. Opnieuw transcriberen en audio verwijderen laten notities intact. Bij het verwijderen van de hele sessie verdwijnen ook de bijbehorende notities.

Test met `dotnet run --file scripts/test-quick-dictation.cs`, `dotnet run --file scripts/test-notes.cs`, `dotnet run --file scripts/test-notebooks.cs` en `dotnet run --file scripts/test-notebook-mcp.cs`. Voer na de Windows-build `npm test --prefix src/NoteEditor` uit voor de browsercontroles. Die gebruiken Chrome of Edge; met `CHROME_PATH` wijs je zelf een Chromium-browser aan.

### Opnemen en teruglezen (Windows)

Bij **Nieuwe opname** staan titel, taal en audiobronnen bij elkaar. Met **Geluid testen** controleer je de niveaus van de gekozen apparaten. De test stopt vanzelf bij het starten van de opname. Onderaan kun je via de modelnaam een ander model kiezen of een ontbrekend model downloaden.

Het voorlopige transcript toont per passage de tijd en de bron. De niveaumeters en opnameknoppen staan onder het werkblad. De nieuwste tekst blijft in beeld totdat je terugscrollt. Met **Naar nieuwste tekst** volg je het gesprek weer.

Via **Pauzeren → Bronnen kiezen** kun je tijdens een gesprek van apparaat wisselen. Bij een automatische Teams-opname staan hier de bronnen van het gesprek. Je keuzes voor handmatige opnames blijven bewaard. Ook vanuit andere schermen kun je de opname pauzeren of stoppen via de zijbalk.

Na **Stoppen** rondt de app het transcript af. Via **Naar opname** kun je tijdens het afronden terugkeren om de sprekeranalyse of grammaticacorrectie over te slaan. Met **Transcript openen** kun je de tekst controleren en aanpassen. Als de transcriptie mislukt of geen tekst oplevert, blijft de audio beschikbaar voor herstel via **Sessies**.

### Persoonlijk woordenboek (Windows)

Onder **Woordenboek** kun je woorden, namen en korte uitdrukkingen toevoegen, zoeken, aanpassen en verwijderen. Vul bij **Juiste schrijfwijze** bijvoorbeeld `TranscrAI` in en bij **Herkend als** eventueel `trans kraai`. Ook meerdere varianten van dezelfde naam zijn mogelijk, met één regel per variant. De algemene lijst staat lokaal in `woordenboek.json` in de appgegevens.

Kies via **Algemeen** een bestaand project voor vaktermen, bijvoorbeeld `pull request` bij de herkenning `poll request`. Kies dat woordenboek ook bij **Nieuwe opname**. De projectregels hebben voorrang op de algemene regels. De keuze geldt voor de opname en de nacontrole. Ze koppelt de opname niet aan het project en wijzigt geen MCP-toegang. Automatische Teams-opnamen gebruiken het algemene woordenboek.

Bij opnieuw transcriberen, grammatica controleren of een woord toevoegen vanuit een transcript gebruikt TranscrAI het gekoppelde project. Zonder koppeling geldt de oorspronkelijke woordenboekkeuze. Projectwoorden staan in `woordenboek.<project-id>.json`. Een project verwijderen wist ook die lijst. Eerdere transcripties blijven bewaard.

Selecteer in een transcript het verkeerd herkende woord en kies **Woord toevoegen**. Pas de schrijfwijze aan. Met **Ook deze selectie vervangen** corrigeer je meteen die ene vermelding. Andere passages en bestaande opnames worden niet automatisch herschreven. Via **Origineel** kun je een gecorrigeerde passage bekijken en terugzetten.

Bij volgende opnames en bij opnieuw transcriberen gebruiken Whisper, Parakeet en Voxtral de lijst voor hele woorden en woordgroepen, ongeacht hoofdletters. Langere overeenkomsten gaan voor. Whisper gebruikt daarnaast maximaal twaalf recente schrijfwijzen als herkenningshint. De lijst traint de modellen niet en herkent onbekende varianten niet vanzelf. Test met `dotnet run --file scripts/test-dictionary.cs`.

### Grammatica corrigeren (Windows)

Kies **Grammatica** in een transcript, of zet onder **Modellen → Chat en grammatica** de optie **Grammatica corrigeren na opname** aan. Automatische correctie staat standaard uit. Beide gebruiken hetzelfde lokale Qwen-model als de opnamechat. Na een opname wordt eerst het transcript opgeslagen. Je kunt de correctie overslaan. Bij handmatige controle kun je annuleren en blijft je tekst ongewijzigd.

Het model controleert werkwoordsvormen, hoofdletters en leestekens. De app koppelt elke uitkomst terug aan dezelfde spreker en tijdmarkering. Ze slaat onder meer onduidelijke antwoorden, gewijzigde bedragen, afwijkende woordenboektermen en lange of meerregelige passages over. Dit is geen garantie dat de betekenis gelijk blijft. Controleer de wijzigingen en zet een passage zo nodig via **Origineel** terug. Test met `dotnet run --file scripts/test-grammar.cs`; voeg `-- <pad-naar-GGUF>` toe voor een proef met het lokale model.

### Vragen over notities en opnames (Windows)

Schakel **Chat over notities en opnames** in via de wizard of onder **Modellen**. Vul een vraag in of kies een voorbeeld en klik op **Versturen**.

- **Chat** in de zijbalk doorzoekt lokaal de opgeslagen notities en transcripties, ook uit privéprojecten en zonder project. Kies bij **Alle bronnen** eventueel alleen notities, alleen opnames of één project. Een lopende opname en haar notities komen pas na afloop beschikbaar. Klik op een bron om de notitie of transcriptpassage te openen. Ga via **Chat** terug naar je antwoord. Een andere bronkeuze begint een nieuw gesprek.
- **Chat over opname** in een transcript beperkt de vraag tot dat ene transcript. Met een tijdknop spring je naar de aangehaalde passage. **Chat over opname** brengt je terug bij het antwoord. Na wijziging van het transcript of verlaten van de sessie vervalt deze geschiedenis.

- Kies onder **Modellen** of in de chat eenmalig Qwen 3.5 0.8B (580 MB), 2B (1,4 GB), 4B (3 GB) of 9B (6,17 GB). De kleinere modellen vragen minder geheugen en kunnen meer fouten maken. Met **Bestand kiezen** kun je ook de bijbehorende GGUF-conversie van bartowski gebruiken (`Qwen_Qwen3.5-<grootte>-Q4_K_M.gguf`). Het bestand moet op die plek beschikbaar blijven. TranscrAI controleert de inhoud voor gebruik.
- De chat draait lokaal, zonder account. Voor vervolgvragen gaan maximaal de drie laatste vraag-antwoordparen mee. **Chat wissen** verwijdert de geschiedenis van het huidige gesprek. De aparte documentfunctie gebruikt OpenAI via **Koppelingen**.
- Bij veel tekst selecteert de app passages op basis van vraagwoorden, eerdere bronnen en spreiding over documenten of tijdstippen. De chat geeft aan wanneer een selectie is gebruikt. Controleer de aangehaalde tekst: een bestaande verwijzing garandeert geen juiste interpretatie.
- Test met `dotnet run --file scripts/test-recording-chat.cs`. Voeg `-- "pad-naar-model.gguf"` toe om ook een echt lokaal model te testen op een fictief gesprek.

### Lokale kennisbank voor MCP en chat (Windows)

Onder **Koppelingen → MCP → Lokale kennisbank** kies je [Multilingual E5 Small (487 MB) of Base (1,13 GB)](docs/mcp.md#lokale-kennisbank). Small vraagt minder geheugen. De app geeft advies voor je pc en behoudt je geïnstalleerde model bij updates. Met **Model wisselen** bouw je de index opnieuw op.

Zo vindt TranscrAI ook passages die andere woorden gebruiken dan je vraag. De globale chat gebruikt deze zoekresultaten naast de bestaande bronselectie. MCP-clients krijgen via `search_knowledge` en `get_context` alleen fragmenten uit gedeelde projecten. De lokale index omvat ook privébronnen. Je kunt de index en de modellen samen verwijderen met behoud van de notities en opnames.

### Nederlands en meerdere sprekers

TranscrAI gebruikt de meegeleverde Silero-spraakdetectie om stiltes over te slaan en zinnen bij elkaar te houden. Bij aanhoudende spraak verwerkt de app maximaal 16 seconden tegelijk. Daardoor kan live tekst later verschijnen. Bij stoppen verwerkt de app de resterende audio en bewaart de eerste tekst vóór de optionele controles. De tijdmarkeringen blijven gekoppeld aan de oorspronkelijke opname.

Bij een Nederlandstalige opname probeert Whisper een fragment met veel Engelse functiewoorden een tweede keer. Op Windows vervalt deze voorkeur voor Nederlands bij **Meerdere sprekers**. Kies **Automatisch** voor gesprekken waarin de taal wisselt. Zoek in het transcript op **controleer taal** om gemarkeerde passages na te lopen. Als de app helemaal geen tekst vindt, blijft de audio beschikbaar voor herstel of verwijdering.

Gebruik bij een online gesprek de microfoon én systeemgeluid met een hoofdtelefoon. Met **Online gesprek** selecteer je de twee standaardcommunicatieapparaten van Windows. Controleer of je vergaderapp dezelfde apparaten gebruikt. De twee sporen blijven gescheiden. Bij gelijktijdige tekst op beide sporen staat **overlap**. Pauzeren en stoppen kan ook tijdens het bekijken van andere schermen.

Kies onder **Modellen → Gesprekken met meerdere sprekers** (Android: **Nieuwe opname → Sprekers onderscheiden na afloop**) eenmalig **Downloaden en inschakelen** (circa 33 MB). Bij volgende opnames en bij opnieuw transcriberen werkt deze optionele analyse lokaal. Windows vergelijkt per audiobron duidelijke stukjes spraak uit dezelfde opname om stemmen na een pauze en over blokken van vijf minuten heen hetzelfde nummer te geven. Bij weinig spraak of twijfel kan iemand een nieuw nummer krijgen. De app bewaart geen stemprofielen. Op Android begint de nummering per blok en na een pauze opnieuw met nieuwe nummers.

Op Windows kun je **Meerdere sprekers** bij de opname aan- of uitzetten. Na afloop controleert TranscrAI gericht de audio rond sprekerwissels, ontbrekende reacties, taalwissels en woordenboektermen. Daarvoor gebruikt de app Parakeet Ultra als het is geïnstalleerd, anders het gekozen model. De controle kan bij lange gesprekken enkele minuten duren. **Controle overslaan** behoudt het eerste transcript. De keuze **Audio bewaren** blijft gelden; bij automatische Teams-opnamen blijft de audio tijdelijk.

Een sprekerwissel kan een passage splitsen. Gelijke tekst op microfoon en systeemgeluid telt één keer als ook het geluidspatroon overeenkomt. Een ontbrekende **herkende reactie** vereist dezelfde woorden bij twee uitsneden van de audio. Ook die herkenning kan fouten bevatten. Bij een **alternatief** blijft de eerste tekst staan tot je **Vervangen** kiest.

Bij meerdere stemmen in één passage kan de app **meerdere sprekers** tonen. Bij door elkaar praten op één spoor kunnen woorden ontbreken. Bij een duidelijk invallende stem probeert TranscrAI het fragment vanaf die stem opnieuw te herkennen. Zoek in het transcript op **overlap** om mogelijke aanvullingen te controleren. Pas na **Toevoegen** gaat de extra tekst mee in een document. Kies **Audio bewaren** als je later wilt terugluisteren.

Test de beslisregels met `dotnet run --file scripts/test-conversation.cs`. Voor een lokale audioproef voeg je `-- <appgegevens> <FLEURS-nl_nl-dev> <test_wavs>` toe. Gebruik `15285589950436800967.wav` en [en.wav en de.wav uit de Ultra-export](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8/tree/402e1190ce85b9793118ee223db21fb0d12f52db/test_wavs). Installeer vooraf Ultra en de sprekermodellen. Met `--replies` voegt de lokale Windows-stem Zira zachte en overlappende antwoorden toe. Met `--compare <Windows-buildmap>` vergelijkt de proef ook de geïnstalleerde Parakeet v3, Whisper large-v3 en Voxtral.

### Documenten controleren

Kies **Documenten** in een transcript. Vergadernotulen zetten besluiten en open vragen centraal, een gespreksverslag ordent standpunten en afspraken per thema en de samenvatting geeft de kern met een aparte actielijst. Controleer eigenaar en termijn. De app verifieert of ze in de aangehaalde passage staan, de inhoudelijke koppeling blijft mensenwerk.

Scroll door het afdrukvoorbeeld of kies direct een pagina. Met **Pagina passend** en **Paginabreedte** wissel je tussen overzicht en leesweergave.

Zie [MVP-acceptatie](docs/mvp.md) voor uitgevoerde proeven en de nog openstaande live validatie.

### Teams-gesprekken automatisch opnemen op Windows

Deze optie staat standaard uit. Je kunt haar gebruiken met de Teams-desktopapp voor Windows zolang TranscrAI open is, ook als het venster is geminimaliseerd.

1. Installeer in TranscrAI een lokaal transcriptiemodel. Controleer of Teams de Windows-standaardapparaten voor communicatie gebruikt voor zowel de microfoon als de luidspreker.
2. Schakel in TranscrAI onder **Instellingen** de optie **Teams-gesprekken automatisch opnemen** in. Daar zie je ook de detectiestatus. De keuze blijft bewaard op dit apparaat.
3. Neem deel in de Teams-desktopapp en controleer of **Teams-opname loopt** verschijnt op het opnamescherm of, als je ergens anders werkt, in de zijbalk en de titelbalk. Start zo nodig handmatig.

TranscrAI zoekt via Windows UI Automation naar de ingeschakelde ophangknop in de vensters van `ms-teams`. De [oude lokale Teams-API is uitgefaseerd](https://mc.merill.net/message/MC1266901). TranscrAI bedient Teams niet en leest geen chattekst. Teams in een browser wordt niet herkend. Bij een gewijzigde of ontoegankelijke werkbalk kan detectie mislukken. Na drie controles zonder knop (circa 3–5 seconden), bij afsluiten van Teams of uitschakelen van de optie rondt TranscrAI de automatische opname af. Klik in de zijbalk om te pauzeren of eerder te stoppen. Na een handmatige stop wacht TranscrAI op het volgende gesprek. Een bestaande handmatige opname blijft ongemoeid. Het transcript verschijnt in **Sessies**. Na geslaagde verwerking en opslag wordt de tijdelijke audio verwijderd.

**Let op** — TranscrAI neemt de microfoon ook op als je in Teams gedempt bent. De systeemopname bevat ook geluid van andere apps op dezelfde uitgang. Teams toont deelnemers geen melding van deze lokale opname. Informeer hen vooraf en vraag waar nodig toestemming.

De logica is zonder Teams te testen met `dotnet run --file scripts/test-teams.cs`. Test op een interactief Windows-bureaublad ook de knopdetectie met `powershell -NoProfile -STA -File scripts/test-teams-window.ps1`. Controleer daarnaast een echt gesprek met een hoofdtelefoon, inclusief beide stemmen, dempen, zelf stoppen en opnieuw deelnemen.

## Van Android naar Windows

De overdracht werkt rechtstreeks via het lokale netwerk, zonder account, cloudopslag of internetverbinding. Houd TranscrAI op de pc open, eventueel in het systeemvak. Sluit beide apparaten aan op hetzelfde lokale IPv4-netwerk.

1. Open op Windows **Koppelingen → Telefoon koppelen**. De QR-code is twee minuten geldig en kan één keer worden gebruikt.
2. Kies op Android **Instellingen → Naar pc → QR-code scannen**. Geef zo nodig toegang tot de camera en het lokale netwerk. Met **QR-code uit afbeelding** kun je ook een lokaal opgeslagen afbeelding kiezen.
3. Open een transcript en kies **Naar pc → Alleen transcript**. Met **Transcript en audio** stuur je ook de bewaarde WAV-fragmenten mee. Voor meerdere transcripties tegelijk kies je **Naar pc** in de sessielijst. Die selectie bevat geen audio.

**Opgeslagen op pc** verschijnt na bevestiging door Windows. Open de laatst ontvangen sessie direct via **Koppelingen → Sessie openen**. Alle ontvangen transcripties staan onder **Sessies** met de oorspronkelijke datum, tijdmarkeringen, sprekerlabels en correcties. Concepten, accountgegevens en projecttoegang gaan niet mee. De telefoon behoudt het origineel. Hetzelfde pakket opnieuw versturen laat pc-bewerkingen intact. Een nieuwe versie of een pakket met een andere audiokeuze verschijnt apart.

Onder **Instellingen → Naar pc** kun je nieuwe transcripties automatisch laten versturen. Dit staat standaard uit en verstuurt alleen tekst met sessiegegevens. Bij **Wacht op pc** blijft de opdracht op de telefoon staan. Android bepaalt wanneer de achtergrondtaak mag draaien. Terugkeren naar TranscrAI of **Opnieuw proberen** start ook een poging. Bewerk je intussen de sessie, verstuur de bijgewerkte versie dan opnieuw. **Wachtrij wissen** annuleert wachtende opdrachten en laat de sessies staan.

De app koppelt één telefoon aan één pc. Het certificaat voor de versleutelde verbinding wordt gecontroleerd aan de hand van de QR-code. **Telefoon ontkoppelen** op Windows trekt de toegang in en stopt de ontvanger. **Pc ontkoppelen** op Android verwijdert de lokale koppeling en de wachtrij. Ontkoppel aan beide kanten voordat je opnieuw koppelt.

**Geen verbinding?** Controleer of de apparaten elkaar mogen bereiken. Gastnetwerken blokkeren dit vaak. Sta TranscrAI alleen op een vertrouwd privénetwerk toe in de Windows-firewall (TCP 45731 voor overdracht, UDP 45731 voor terugvinden na een adreswijziging).

**Via USB:** kies op Android in het transcript **Naar pc → Sessie als bestand opslaan**. Bewaar het bestand lokaal, kopieer het naar de pc en kies **Koppelingen → Sessie importeren**. Hiervoor is geen koppeling nodig. Het `.transcrai`-bestand is **onversleuteld** en bevat ook de audio als je die kiest.

Test de overdracht met `dotnet run --file scripts/test-local-transfer.cs`. Zie [Android-acceptatie](docs/android-acceptatie.md) voor de toestelproeven.

## Android bouwen en installeren

Vereist de .NET 11 SDK, de `maui-android`-workload, Android SDK 37, JDK 21 en `tar`. Voor Voxtral haalt de build de broncode van transcribe.cpp 0.6.0 op, controleert SHA-256 en bouwt de bibliotheek met de Android NDK en CMake. De app ondersteunt Android 10 en nieuwer op ARM64 en x64.

```powershell
dotnet workload install maui-android
sdkmanager "ndk;28.2.13676358" "cmake;3.31.6"
dotnet build src/TranscrAI/TranscrAI.csproj -f net11.0-android -p:RuntimeIdentifier=android-arm64
```

Voor een x64-emulator gebruik je `-p:RuntimeIdentifier=android-x64`. De ontwikkel-APK (`com.nobonex.transcrai-Signed.apk`) staat onder `src/TranscrAI/bin/Debug/net11.0-android/<runtime>/`. Installeer die op een testtoestel met `adb install -r <pad-naar-apk>`.
Als de SDK of JDK niet automatisch wordt gevonden, geef de paden mee via `-p:AndroidSdkDirectory="…"`, respectievelijk `-p:JavaSdkDirectory="…"`.

Met `-c Release -p:AndroidPackageFormats=apk` en zonder `RuntimeIdentifier` bouw je één test-APK voor beide architecturen. Die staat onder `src/TranscrAI/bin/Release/net11.0-android/`. Deze lokaal ondertekende testbuild is bedoeld voor installatie buiten de Play Store.

- Kies in **Sessies** voor **Nieuwe opname**. Stel de titel, taal, audiobronnen en **Audio bewaren** in. Ontbreekt het gekozen transcriptiemodel, dan verschijnt **Model downloaden** met de downloadgrootte. De modelkeuze staat ook onder **Instellingen**.
- **Microfoon** staat standaard aan. **App-audio** vereist extra toestemming en werkt alleen voor media waarvan de andere app opname toestaat. Android geeft geen algemene toegang tot systeemgeluid of telefoongesprekken.
- Tijdens de opname zie je per bron het geluidsniveau en bij elke passage de tijd en bron. Terugscrollen onderbreekt het automatisch volgen. Met **Naar nieuwste tekst** volg je het gesprek weer. Via **Pauzeren → Bronnen kiezen** wissel je van bron binnen dezelfde sessie.
- Een Android-voorgrondservice houdt de opname bij als je van app wisselt. Ook vanuit **Sessies** en **Instellingen** kun je pauzeren, hervatten of stoppen. Tijdens het afronden kun je terug naar de opname om de sprekeranalyse over te slaan. Na geslaagde verwerking opent vanuit **Opname** het transcript.
- Open **Sessies → opname → Audio exporteren** om bewaarde audio via de Android-bestandskiezer op te slaan, bijvoorbeeld in **Downloads**. Eén fragment levert een WAV op. Bij meerdere bronnen of pauzes kies je het geselecteerde WAV-bestand of alle fragmenten samen in één ZIP. De kopie bevat alleen de oorspronkelijke audio. De sessie, het transcript en eventuele correcties blijven behouden. Ook audio die nog beschikbaar is voor herstel kun je exporteren.
- Controleer de tekst vóór generatie en het volledige concept vóór export. Android opent zijn eigen bestandskiezer voor Word en PDF; na deeluitval blijven alleen mislukte formaten aangevinkt.

Zie [Android-acceptatie](docs/android-acceptatie.md) voor de uitgevoerde proeven en de nog openstaande toestel- en OpenAI-validatie.
