# TranscrAI — scope en acceptatiecriteria voor de MVP

## Afgesproken scope

- **Platform:** Windows 11, met .NET 11 MAUI en `CommunityToolkit.Mvvm`. Windows x64 is het eerste testdoel.
- **Transcriptie:** Nederlands en Engels, lokaal en offline zodra het model is geïnstalleerd. Tijdens de opname verschijnt voorlopige tekst. Na stoppen wordt het transcript definitief en kan de gebruiker het corrigeren.
- **Audiobronnen:** microfoon, systeemgeluid van het gekozen Windows-uitvoerapparaat, of beide tegelijk. De app toont vóór en tijdens de opname welke bronnen actief zijn. Voor systeemgeluid kan de app de mix op het gekozen apparaat opnemen, waaronder audio van andere apps. Opname per afzonderlijke app valt buiten deze scope. [Windows ondersteunt opname van deze mix via WASAPI-loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording).
- **Workflows:** vergadernotulen (besluiten en acties), gespreksverslag (onderwerpen en afspraken) en samenvatting met actiepunten (kernpunten en opvolging). Naam en deadline worden alleen ingevuld als ze uit het transcript blijken.
- **OpenAI:** de gebruiker kiest tussen een ChatGPT-abonnement via een rechtstreekse koppeling met OpenAI en een eigen OpenAI API-sleutel. Audio blijft lokaal. Transcripttekst gaat pas naar OpenAI wanneer de gebruiker een documentworkflow start. Bij mislukking blijft het transcript beschikbaar en verandert de app de gekozen betaalroute niet.
- **Geen Codex-server:** geen afhankelijkheid van Codex App Server, Codex CLI, OpenCode of een eigen cloudbackend. Zie [haalbaarheid en voorstel voor de OpenAI-koppeling](openai-integratie.md); de abonnementsroute is gedocumenteerd maar nog niet live bewezen.
- **Uitvoer:** het OpenAI-model levert de inhoud en grafiekspecificaties; de app valideert en rendert die lokaal. De gebruiker controleert het concept en kan dezelfde inhoud exporteren als bewerkbaar Word-bestand (`.docx`) en PDF. Grafieken en tabellen worden toegevoegd wanneer de gegevens in het transcript ze ondersteunen. Geen door het model gegenereerde code uitvoeren.
- **Audio bewaren:** de gebruiker kiest dit per opname; standaard wordt audio alleen tijdelijk voor transcriptie gebruikt. Bij fouten blijft de herstelbron zichtbaar beschikbaar totdat de gebruiker de transcriptie herstelt of de audio verwijdert. Zie de [gebruikersflow](gebruikersflow.md).
- **Concept aanpassen:** tekst en actiepunten in de app corrigeren; grafieken controleren en verwijderen. Geen volledige Word-editor of uitgebreide grafiekontwerper.
- **Distributie:** nog te bepalen. [Issue #2](https://github.com/Nobonex/TranscrAI/issues/2) onderzoekt wat de distributiekeuze betekent voor de directe abonnementsroute.

## Acceptatiecriteria voor de eerste versie

- Neem de microfoon en systeemgeluid afzonderlijk op. Neem daarna een Windows-gesprek met beide bronnen tegelijk op en controleer met een hoofdtelefoon dat lokale en externe spraak in het transcript terechtkomen. Controleer ook pauzeren, hervatten en stoppen.
- Doorloop een offline opname nadat het model lokaal is geïnstalleerd. Controleer dat live tekst verschijnt, dat het volledige transcript na stoppen beschikbaar is en dat correcties na heropenen behouden blijven.
- Doorloop met beide OpenAI-koppelingen elk van de drie workflows. Bij een onderbroken verbinding blijft het transcript beschikbaar en kan de gebruiker de workflow opnieuw starten.
- Gebruik voor export één transcript met voldoende cijfergegevens en één zonder. Controleer dat Word en PDF dezelfde inhoud en eventuele visualisaties bevatten, zonder dat ontbrekende waarden worden ingevuld door het model.

### Uitgevoerde proeven — 5 december 2026

- Windows 11 x64 (Ryzen 9 9950X): Whisper Small Q5_1 geïnstalleerd en op integriteit gecontroleerd. Engelse en Nederlandse testspraak verscheen live en werd na stoppen lokaal opgeslagen. Gecontroleerde spraak liep afzonderlijk via systeemgeluid en de virtuele Sonar-microfoon, en daarna tegelijk via beide WASAPI-bronnen. De bronlabels bleven correct vóór en na hervatten; een zin afgespeeld tijdens pauze ontbrak.
- Bij de korte systeemgeluidproef verscheen de zin circa 4,2 s na het einde van het afspelen terwijl de opname nog liep. Stoppen en opslaan duurde circa 0,2 s. Dit was één Windows-proef zonder bruikbare HTTP-proxy. In een aparte versnelde verwerking bleven alle 30 spraakmomenten op elk van twee WAV-sporen van 60 minuten herkenbaar; de verwerking duurde 2 min 14 s. Vijf korte synthetische bronbestanden scoorden 0% woordfouten na normalisatie van geschreven getallen en leestekens. Dit meet niet de kwaliteit van de fysieke opnameketen.
- Windows UI Automation bevestigde tijdelijke-audio-opruiming na opslag, het heropenen van een sessie, een blijvende titelcorrectie en documentcontrole met afdrukpagina en bronverwijzing.
- Bij 1024 × 768 zijn de gestapelde documentinstellingen, exclusieve workflowkeuze, vaste generatieknop en het openen van een concept in licht en donker gecontroleerd.
- Een onderbroken sessie met synthetische testspraak kon zonder werkende HTTP-proxy worden afgespeeld, gepauzeerd en hersteld. Het herstelde transcript behield de oorspronkelijke tijdsverwijzing; de bewaarde WAV bleef staan tot bevestigde verwijdering van de proefsessie.
- Met gesimuleerde Responses API-antwoorden leverden beide betaalroutes voor elk van de drie workflows een concept op. Een afgebroken stream leverde geen concept op. Een tijdelijk onbereikbaar abonnement bleef op dezelfde betaalroute. De lokale uitvoerproef genereerde een valide, bewerkbare Word-export en PDF met en zonder grafiek; na een bestandsconflict kon alleen PDF opnieuw worden geschreven, terwijl de Word-export byte-identiek bleef.
- Extra controles: tekst en actiepunten bewerkt en opgeslagen vanuit de app; daardoor verviel de goedkeuring, en opnieuw controleren maakte export weer mogelijk. Uitgelezen Word en PDF bevatten dezelfde getoetste tekst en cijfers, met een grafiekbeeld alleen als het concept er een bevatte. Niet uit het transcript te onderbouwen verantwoordelijken, deadlines en tabelcijfers kwamen niet in de export terecht.
- De zelfstandige Windows x64 Release startte zonder `DOTNET_ROOT` en herkende het geïnstalleerde model. De [bouwhandleiding](development.md#publish-for-windows) vermeldt de getoetste publicatieopdracht.
- Nog te valideren: verstaanbare Nederlandstalige en Engelstalige spraak via een fysieke microfoon, een echt gesprek met twee bronnen en hoofdtelefoon, een opname met het netwerk uitgeschakeld, de duur- en kwaliteitsdoelen hieronder op de referentiehardware, en live generatie met beide OpenAI-koppelingen.

### Nederlandse spraakproef — 12 december 2026

De gedeelde transcriptiecode draaide met de modellen uit de app op Linux x64 en .NET 11. De vergelijking met `cf23b7d` gebruikt [FLEURS, Nederlands](https://huggingface.co/datasets/google/fleurs/viewer/nl_nl/test) (versie `70bb2e84`). De tabel geeft het aantal woordfouten en het woordfoutpercentage (WER). Een lagere waarde is beter.

| Model | Proef | Referentiewoorden | Voor | Na |
| --- | --- | ---: | ---: | ---: |
| Whisper Small | 20 losse opnamen | 441 | 135 (30,6%) | 111 (25,2%) |
| Parakeet | 20 losse opnamen | 441 | 72 (16,3%) | 48 (10,9%) |
| Whisper Large v3 | 6 losse opnamen | 113 | 11 (9,7%) | 9 (8,0%) |
| Whisper Small | 6 opnamen achter elkaar | 113 | 32 (28,3%) | 30 (26,5%) |
| Parakeet | 6 opnamen achter elkaar | 113 | 14 (12,4%) | 7 (6,2%) |
| Parakeet | 20 andere opnamen achter elkaar | 464 | 76 (16,4%) | 62 (13,4%) |

- Voor de losse proef zijn de eerste 20 respectievelijk 6 WAV-bestanden uit de testset als afgeronde sporen verwerkt. Voor de livesimulatie zijn rijen 0–5 en apart 20–39 in volgorde samengevoegd (48 kHz, mono, PCM16). De simulatie bood iedere seconde nieuwe audio aan en verwerkte het restant na afsluiten. Alleen rijen 20–39 bleven buiten de afstelling.
- De vergelijking met het veld `transcription` negeert hoofdletters en leestekens. Verschillen in getalnotatie en woordsplitsing tellen mee. De WER is de som van invoegingen, weglatingen en vervangingen gedeeld door het aantal referentiewoorden.
- Ook na de wijziging verzon Whisper Small soms tekst bij bijgeluiden. De steekproeven zijn klein en verschillen per model. De kwaliteit via fysieke apparaten, de vertraging tijdens het opnemen en Engelstalige gesprekken moeten nog worden getoetst.

Controleer de pauzekeuze, tijdmarkeringen en voortgang per WAV met `dotnet run --file scripts/test-speech-window.cs`. Test de meegeleverde Silero-spraakdetectie met `dotnet run --file scripts/test-speech-detection.cs`. Voeg aan die laatste opdracht `-- <spraak.wav>` toe voor een proef met een korte gesproken zin (maximaal 12 s) op de oorspronkelijke sterkte en 27 dB zachter. Beide scripts draaien vanuit de repomap zonder modeldownload.

## Voorlopige meetdoelen voor lokale transcriptie

Deze cijfers zijn startwaarden voor de modelproef in [issue #6](https://github.com/Nobonex/TranscrAI/issues/6), geen gemeten prestaties. Leg daar de werkelijke resultaten en definitieve minimumvereisten vast.

- **Referentiehardware:** een Windows 11 x64-laptop met 16 GB RAM en een CPU vergelijkbaar met een Ryzen 5 5600U, zonder afhankelijkheid van een aparte GPU.
- **Opnameduur:** 60 minuten met beide bronnen actief. Controleer dat geen gesproken passages ontbreken door bijvoorbeeld haperingen of oplopende verwerkingsachterstand.
- **Snelheid:** voor 95% van de gesproken testzinnen verschijnt binnen 8 seconden na het einde van de zin voorlopige tekst. Het definitieve transcript is binnen 20 seconden na stoppen beschikbaar. Meet met een geladen model en zonder internet.
- **Kwaliteit:** streef naar maximaal 20% woordfouten (WER) per taal op handmatig uitgeschreven testfragmenten met goed verstaanbare spraak. Test Nederlands en Engels elk via microfoon en systeemgeluid en leg de resultaten per taal en bron vast.

## Ontwerp en bouw

De schermen en belangrijkste toestanden worden uitgewerkt in ArtCraft FigCraft. Het bewerkbare `.figcraft`-bestand komt in `design/`. De frontend start nadat de opdrachtgever de schermontwerpen expliciet heeft goedgekeurd.

De [gebruikersflow en scherminventaris](gebruikersflow.md) vormen de functionele input. Dit document is geen visueel ontwerp.
