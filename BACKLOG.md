# TranscrAI — backlog op hoofdlijnen

**Status:** backlog goedgekeurd en gepubliceerd als [GitHub-issues #1–#13](https://github.com/Nobonex/TranscrAI/issues)

## Doel van de eerste versie

Neem op Windows 11 live microfoon- en systeemgeluid op en zie tijdens de opname automatisch een Nederlands of Engels transcript ontstaan op je eigen apparaat. Controleer de tekst, kies een ingebouwde workflow en laat een OpenAI-model er een document van maken. Bewaar hetzelfde resultaat als bewerkbaar Word-bestand (`.docx`) en als PDF, met grafieken of tabellen als de inhoud daar aanleiding toe geeft.

Opnemen en transcriberen werken na installatie van het lokale model ook offline en zonder OpenAI-account. De app verstuurt pas tekst naar OpenAI wanneer de gebruiker een workflow start. De audio blijft lokaal.

## GitHub-issues

### Voorbereiding en ontwerp

1. **[Doelplatform en MVP afbakenen.](https://github.com/Nobonex/TranscrAI/issues/1)** Windows 11, Nederlands en Engels, microfoon en systeemgeluid, en drie ingebouwde workflows. Zie [MVP-scope en acceptatiecriteria](docs/mvp.md) voor de uitwerking en voorlopige meetdoelen.
2. **[Haalbaarheid van ChatGPT-abonnementsgebruik valideren.](https://github.com/Nobonex/TranscrAI/issues/2)** Documentatieonderzoek en technische richting staan in [OpenAI-koppeling — haalbaarheid en voorstel](docs/openai-integratie.md). De rechtstreekse route is gedocumenteerd, maar distributietoelating en live werking moeten nog worden bewezen. Geen Codex-server of CLI-afhankelijkheid.
3. **[Schermen en klikbaar prototype maken in ArtCraft FigCraft.](https://github.com/Nobonex/TranscrAI/issues/3)** Afgerond: de opdrachtgever heeft de herziene [Leesblad-schermset](design/transcrai-leesblad.figcraft) expliciet goedgekeurd op 5 december 2026.

### Lokale opname en transcriptie

4. **[.NET 11 MAUI-app opzetten volgens MVVM.](https://github.com/Nobonex/TranscrAI/issues/4)** Bouw de goedgekeurde schermen in .NET MAUI met `CommunityToolkit.Mvvm`. Views verzorgen weergave en bindings; ViewModels beheren schermstatus en commands; geïnjecteerde services verzorgen audio, opslag, AI en export.
5. **[Live microfoon- en systeemgeluid opnemen.](https://github.com/Nobonex/TranscrAI/issues/5)** Neem de microfoon en het gekozen Windows-uitvoerapparaat afzonderlijk of tegelijk op. Ondersteun starten, pauzeren en stoppen, toon de actieve bronnen en handel ontbrekende toegang en onderbrekingen af.
6. **[Live transcriberen met een lokaal model.](https://github.com/Nobonex/TranscrAI/issues/6)** Kies een model voor Nederlands en Engels op basis van kwaliteit, snelheid en hardwarevereisten. Toon tekst tijdens het opnemen en rond het transcript automatisch af na het stoppen. Valideer de [voorlopige meetdoelen](docs/mvp.md#voorlopige-meetdoelen-voor-lokale-transcriptie).
7. **[Opnamesessies lokaal beheren.](https://github.com/Nobonex/TranscrAI/issues/7)** Sla transcripties lokaal op, maak ze opnieuw te openen en te corrigeren, en laat de gebruiker sessies verwijderen. Laat per opname kiezen of audio bewaard wordt (standaard uit), met terugluisteren bij bewaarde audio en expliciet herstelbeheer bij transcriptiefouten.

### Van transcript naar document

8. **[Verbinden via een OpenAI API-sleutel.](https://github.com/Nobonex/TranscrAI/issues/8)** Laat de gebruiker een eigen sleutel instellen, veilig opslaan en verwijderen. Maak zichtbaar dat dit gebruik apart via het OpenAI Platform wordt gefactureerd.
9. **[Verbinden via een ChatGPT-abonnement.](https://github.com/Nobonex/TranscrAI/issues/9)** Realiseer de abonnementsroute uit [issue #2](https://github.com/Nobonex/TranscrAI/issues/2), inclusief in- en uitloggen en herstel bij een verlopen sessie. Laat dezelfde documentworkflows werken met beide routes, zonder ongemerkt naar API-facturering over te schakelen.
10. **[Ingebouwde documentworkflows aanbieden.](https://github.com/Nobonex/TranscrAI/issues/10)** Definieer de instructies en verwachte uitvoer voor vergadernotulen, een gespreksverslag en een samenvatting met actiepunten, vergelijkbaar met skills. Laat de gebruiker een workflow kiezen en het concept controleren.
11. **[Grafieken en tabellen toevoegen waar ze iets verklaren.](https://github.com/Nobonex/TranscrAI/issues/11)** Laat het OpenAI-model bepalen of een visualisatie helpt en het type, de labels en de waarden voorstellen op basis van de beschikbare brongegevens. Valideer de gegevens en verwerk dezelfde visualisatie in Word en PDF.
12. **[Exporteren naar Word en PDF.](https://github.com/Nobonex/TranscrAI/issues/12)** Genereer een bewerkbare `.docx` en een PDF uit hetzelfde gecontroleerde concept, met consistente inhoud, opmaak en visualisaties.
13. **[De eerste versie van opname tot export valideren.](https://github.com/Nobonex/TranscrAI/issues/13)** Doorloop de hele flow met beide OpenAI-koppelingen en controleer lokale transcriptie zonder internet, herstel na een fout bij documentgeneratie en de leesbaarheid van beide exports.

## Open besluit

Distributie is nog niet gekozen. Dit bepaalt mede welke officiële abonnementsroute beschikbaar is; zie [issue #2](https://github.com/Nobonex/TranscrAI/issues/2).

## Volgorde en goedkeuring

1. De opdrachtgever keurt deze backlog goed.
2. De voorgestelde items worden als issues aangemaakt in [`Nobonex/TranscrAI`](https://github.com/Nobonex/TranscrAI) en daarna samen uitgewerkt.
3. De schermen worden eerst in ArtCraft FigCraft ontworpen en in de repo opgeslagen.
4. De frontend wordt pas gebouwd nadat de opdrachtgever de FigCraft-ontwerpen expliciet heeft goedgekeurd.
