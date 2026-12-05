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

De eerste bouwmijlpaal bevat de MAUI-werkruimte, navigatie en onthouden thema-instelling. Zie [BACKLOG.md](BACKLOG.md) voor de overige mijlpalen.
