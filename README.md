# TranscrAI

Windows 11-app voor lokale live transcriptie en het maken van documenten uit een transcript. De [MVP-scope](docs/mvp.md) en het [goedgekeurde Leesblad-ontwerp](design/transcrai-leesblad.figcraft) staan in deze repo.

## Bouwen op Windows

Vereist .NET 11 SDK en de `maui-windows`-workload. Gebruik voor een geïnstalleerde systeem-SDK:

```powershell
dotnet workload install maui-windows
dotnet build TranscrAI.slnx
```

Is de SDK projectlokaal in `.dotnet` geïnstalleerd, gebruik dan `.\.dotnet\dotnet.exe` in beide opdrachten, zodat de workload bij dezelfde SDK terechtkomt.

### Openen in Visual Studio met een projectlokale SDK

Sluit de oplossing als die al open is en start vanaf de repomap:

```powershell
.\Open-TranscrAI.ps1
```

Visual Studio kan via `global.json` de lokale SDK vinden, maar zonder deze startmethode de MAUI-workload in de systeeminstallatie zoeken. Daardoor blijft `MauiVersion` leeg en meldt NuGet `NU1015` voor `Microsoft.Maui.Controls`. Het script wijst alleen het nieuwe Visual Studio-proces naar de projectlokale SDK en workload.

## Lokaal uitvoeren

Maak desgewenst een zelfstandige Windows x64-map, inclusief de runtimes:

```powershell
dotnet publish src/TranscrAI/TranscrAI.csproj -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true
```

Start `TranscrAI.exe` vanuit de gegenereerde `publish`-map. Installeer bij het eerste gebruik **Whisper Small Q5_1** (circa 190 MB) via **Instellingen** of **Nieuwe opname**. Daarna werkt Nederlandse en Engelse transcriptie lokaal, zonder OpenAI-account.

- **Nieuwe opname:** kies microfoon, systeemgeluid of beide. Als **Audio bewaren** uit staat, verwijdert de app tijdelijke audio na geslaagde transcriptie en opslag.
- **Sessies:** open en corrigeer transcripties, luister bewaarde audio terug of herstel een onderbroken sessie.
- **Document maken:** kies een workflow en een betaalroute: ChatGPT-abonnement of eigen OpenAI API-sleutel. Pas bij **Concept genereren** wordt de getoonde transcripttekst naar OpenAI verstuurd. Controleer het concept en exporteer het als Word, PDF of beide.

Zie [MVP-acceptatie](docs/mvp.md) voor uitgevoerde proeven en de nog openstaande live validatie.
