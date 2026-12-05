# TranscrAI

Windows 11-app voor lokale live transcriptie en het maken van documenten uit een transcript. De [MVP-scope](docs/mvp.md) en het [goedgekeurde Leesblad-ontwerp](design/transcrai-leesblad.figcraft) staan in deze repo.

## Bouwen op Windows

Vereist .NET 11 SDK en de `maui-windows`-workload. Gebruik voor een geïnstalleerde systeem-SDK:

```powershell
dotnet workload install maui-windows
dotnet build TranscrAI.slnx
```

Is de SDK projectlokaal in `.dotnet` geïnstalleerd, gebruik dan `.\.dotnet\dotnet.exe` in beide opdrachten, zodat de workload bij dezelfde SDK terechtkomt.

## Huidige stand

De MAUI-werkruimte bevat de vaste navigatie en een onthouden thema-instelling. In **Nieuwe opname** kun je de microfoon, systeemgeluid of beide kiezen, opnemen, pauzeren en hervatten. Bij een onderbreking kun je de bronnen opnieuw kiezen. Met **Audio bewaren** schrijft de app lokale WAV-fragmenten per bron en opname-interval; na stoppen kun je de opnamemap openen.

Transcriptie is nog niet beschikbaar. Als **Audio bewaren** uit staat, schrijft deze bouwversie geen audio naar schijf. Terugluisteren en het heropenen van sessies vanuit het overzicht zijn nog niet beschikbaar. Zie [BACKLOG.md](BACKLOG.md) voor de overige mijlpalen.
