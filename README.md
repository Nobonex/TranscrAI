# TranscrAI

App voor Windows 11 en Android voor lokale live transcriptie en het maken van documenten uit een transcript. Zie de [MVP-scope](docs/mvp.md) en de goedgekeurde Leesblad-ontwerpen voor [Windows](design/transcrai-leesblad.figcraft) en [Android](design/ANDROID.md).

## Git-controle instellen

Voer na het klonen `npm ci` uit in de repomap met Node.js 22 of nieuwer. Daarmee activeer je de lokale Husky-hook. Bij een commit controleert Secretlint gestagede tekst op onder meer API-sleutels, tokens, privésleutels en lokale Windows-paden. De hook weigert ook gestagede bestanden die volgens Git genegeerd horen te worden, zoals `.env` en releasesleutels.

Met `npm run lint:secrets` controleer je de gestagede wijzigingen ook handmatig. De controle is lokaal en scant geen binaire inhoud of oudere commits.

## Automatische builds

Pull requests naar `main` compileren de Windows- en Android-app zonder distributiepakketten te maken. Een push of merge naar `main` start op zichzelf geen build.

Push een nieuwe versietag op de gewenste commit uit `main`. De `v` is optioneel. Gebruik bijvoorbeeld `v1.2.3` voor een stabiele release of `v0.1.0-rc.1` voor een release candidate. GitHub markeert versies met een prerelease-aanduiding als **Pre-release**. Zodra beide platformbuilds slagen, koppelt GitHub Actions de downloads aan de [GitHub Release](https://github.com/Nobonex/TranscrAI/releases) van die tag:

- **Windows 11 x64:** installeer met de MSI of `Setup.exe`. Voor gebruik zonder installatie pak je de portable ZIP volledig uit en start je `TranscrAI.exe`.
- **Android ARM64 en x64:** installeer `TranscrAI-android-arm64-x64-test.apk` met `adb install`. De debughandtekening kan per build verschillen. Bij een handtekeningconflict kan Android de bestaande installatie niet bijwerken.

## Bouwen op Windows

Vereist .NET 11 SDK en de `maui-windows`-workload. Gebruik voor een geïnstalleerde systeem-SDK:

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

Start `TranscrAI.exe` vanuit de gegenereerde `publish`-map. Kies via **Instellingen** of **Nieuwe opname** een lokaal transcriptiemodel: **Whisper Small Q5_1** (de standaard, circa 190 MB), **Whisper Large v3 Q5_0** (circa 1,08 GB) of **NVIDIA Parakeet TDT 0.6B v3 INT8** (circa 671 MB). Download elk model dat je wilt gebruiken eenmalig. Daarna werkt Nederlandse en Engelse transcriptie lokaal, zonder OpenAI-account. Parakeet herkent de gesproken taal automatisch; met Whisper kies je de taal vooraf. Whisper Large v3 kan op Android flink achterlopen. Zie de [licenties en herkomst van de modellen](src/TranscrAI/Resources/Raw/LocalSpeech-Notices.txt).

- **Nieuwe opname:** kies microfoon, systeemgeluid of beide. Als **Audio bewaren** uit staat, verwijdert de app tijdelijke audio na geslaagde transcriptie en opslag.
- **Sessies:** open en corrigeer transcripties, luister bewaarde audio terug of herstel een onderbroken sessie.
- **Document maken:** kies een workflow en een betaalroute: ChatGPT-abonnement of eigen OpenAI API-sleutel. Als het gekozen model en de route het ondersteunen, kun je ook het reasoningniveau instellen. Met de standaardkeuze bepaalt OpenAI het niveau. Pas bij **Concept genereren** wordt de getoonde transcripttekst naar OpenAI verstuurd. Controleer het concept en exporteer het als Word, PDF of beide.

Zie [MVP-acceptatie](docs/mvp.md) voor uitgevoerde proeven en de nog openstaande live validatie.

### Teams-gesprekken automatisch opnemen op Windows

Deze optie staat standaard uit. Je kunt haar gebruiken met de Teams-desktopapp voor Windows zolang TranscrAI open is, ook als het venster is geminimaliseerd.

1. Installeer in TranscrAI een lokaal transcriptiemodel. Controleer of Teams de Windows-standaardapparaten voor communicatie gebruikt voor zowel de microfoon als de luidspreker.
2. Open in Teams **Instellingen → Privacy → API beheren** en schakel de [API voor apparaten van derden](https://support.microsoft.com/office/connect-third-party-devices-to-teams-aabca9f2-47bb-407f-9f9b-81a104a883d6) in. Als deze instelling ontbreekt of door de organisatie is geblokkeerd, kun je in TranscrAI handmatig opnemen.
3. Schakel in TranscrAI onder **Instellingen** de optie **Teams-gesprekken automatisch opnemen** in. Daar zie je ook de verbindingsstatus. De keuze blijft bewaard op dit apparaat.

TranscrAI leest de gespreksstatus van de lokale Teams-API. Bij deelname verschijnt **Teams-opname loopt** in de zijbalk en de venstertitel. Klik in de zijbalk om te pauzeren of eerder te stoppen. Na een handmatige stop wacht TranscrAI op het volgende gesprek. Een bestaande handmatige opname blijft ongemoeid. Bij ophangen, uitschakelen van de optie of verlies van de lokale verbinding rondt TranscrAI de automatische opname af. Het transcript verschijnt in **Sessies**. Na geslaagde verwerking en opslag wordt de tijdelijke audio verwijderd.

**Let op** — TranscrAI neemt de microfoon ook op als je in Teams gedempt bent. De systeemopname bevat ook geluid van andere apps op dezelfde uitgang. Teams toont deelnemers geen melding van deze lokale opname. Informeer hen vooraf en vraag waar nodig toestemming.

De logica is zonder Teams te testen met `dotnet run --file scripts/test-teams.cs`. Controleer op Windows ook een echt gesprek met een hoofdtelefoon, inclusief beide stemmen, dempen, zelf stoppen en opnieuw deelnemen.

## Android bouwen en installeren

Vereist de .NET 11 SDK, de `maui-android`-workload naast de Windows-workload, Android SDK 37 en JDK 21. De app ondersteunt Android 10 en nieuwer op ARM64 en x64.

```powershell
dotnet workload install maui-android
dotnet build src/TranscrAI/TranscrAI.csproj -f net11.0-android -p:RuntimeIdentifier=android-arm64
```

Voor een x64-emulator gebruik je `-p:RuntimeIdentifier=android-x64`. De ontwikkel-APK (`com.nobonex.transcrai-Signed.apk`) staat onder `src/TranscrAI/bin/Debug/net11.0-android/<runtime>/`. Installeer die op een testtoestel met `adb install -r <pad-naar-apk>`.
Als de SDK of JDK niet automatisch wordt gevonden, geef de paden mee via `-p:AndroidSdkDirectory="…"`, respectievelijk `-p:JavaSdkDirectory="…"`.

Met `-c Release -p:AndroidPackageFormats=apk` en zonder `RuntimeIdentifier` bouw je één test-APK voor beide architecturen. Die staat onder `src/TranscrAI/bin/Release/net11.0-android/`. Deze lokaal ondertekende testbuild is bedoeld voor installatie buiten de Play Store.

- Installeer bij het eerste gebruik een lokaal transcriptiemodel. **Microfoon** staat standaard aan; **App-audio** vereist extra toestemming en werkt alleen voor geschikte afspeelbare media. Systeemgeluid en telefoongesprekken zijn geen beschikbare Android-bronnen.
- De navigatie onderaan brengt je terug naar dezelfde lopende of gepauzeerde sessie. Een Android-voorgrondservice houdt de actieve opname bij als je van app wisselt.
- Controleer de tekst vóór generatie en het volledige concept vóór export. Android opent zijn eigen bestandskiezer voor Word en PDF; na deeluitval blijven alleen mislukte formaten aangevinkt.

Zie [Android-acceptatie](docs/android-acceptatie.md) voor de uitgevoerde proeven en de nog openstaande toestel- en OpenAI-validatie.
