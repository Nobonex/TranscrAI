# TranscrAI — schermen en prototype

**Status:** herziene schermset expliciet goedgekeurd op 5 december 2026. Zie `NAVIGATIE.md` voor de vastgestelde navigatie en documentcontrole.

Open `design/transcrai-leesblad.figcraft` in ArtCraft FigCraft.

## Indeling van het ontwerpbestand

- **Archief — stijlstudie C:** het oorspronkelijke anker, niet de actuele navigatie.
- **Componenten:** gedeelde knoppen, velden, selecties, maan/zon en typografiestijlen.
- **Schermen — Licht:** de gebruikersflow met lichte kleurmodus.
- **Schermen — Donker:** dezelfde schermen met donkere kleurmodus.

De catalogus bevat toestand-, thema- en voorbeeldvarianten, geen even groot aantal afzonderlijke apppagina's. Aantallen en frame-ID's staan in het manifest; het hoofdmenu heeft overal dezelfde drie ingangen.

De kleuren gebruiken dezelfde collectie `Leesblad`, met modi `Light` en `Dark`. Knoppen en velden zijn echte componentinstanties met tekstproperties, geen ingesloten screenshots. Koppen en leestekst gebruiken Caladea; bediening Open Sans. De themaknop staat op elk scherm rechtsboven.

## Schermgroepen

### Sessies

`sessies-leeg`, `sessies`, `verwijderen`, `sessies-na-verwijderen`, `sessies-opname`, `sessies-herstel-verwijderd`.

Lege en gevulde sessielijst, herstelbare opname, verwijderen met bevestiging en navigatie tijdens een lopende opname. Verwijderen laat andere sessies staan; herstel gebruikt een eigen Teamoverleg-fixture en niet het Productoverleg.

### Transcriptiemodel

`model`, `model-download`, `model-check`, `model-load`, `model-ready`, `model-error`, `model-space`.

Bewuste download met modelnaam, grootte en map; afzonderlijke controles en laden; herstel na netwerkfout of ruimtegebrek.

### Voorbereiden

`voorbereiden`, `voorbereiden-bewaren`, `voorbereiden-engels`, `voorbereiden-microfoon`, `voorbereiden-geen-toegang`, `apparaten`, `broninformatie`.

Titel, Nederlands/Engels, bronkeuze en afzonderlijke niveaus, bewaren aan/uit en herstel bij ontbrekende toestemming. Systeemgeluid en opnametoestemming worden alleen op de opvraagbare informatiepagina uitgelegd, niet in permanente voetnoten.

### Live opname

`opname` en de varianten voor bewaren, Engels, alleen microfoon en pauzeren. Daarnaast `opname-vertraging`, `opname-teruglezen`, `bronverlies`, `bron-herkiezen`, `opname-hervat`, `opname-sluiten`, `schijf-vol`.

Voorlopige tekst, duur, bronstatus en herstel blijven expliciet. Bronverlies pauzeert alle bronnen; hervatten gebeurt na een keuze. Er is geen automatische apparaatomschakeling. Teruglezen forceert geen scroll naar nieuwe tekst.

### Transcript

`transcript-afronden`, `transcript-afronden-audio`, `transcript-opgeslagen`, `transcript`, `transcript-bewerken`, `transcript-audio`, `transcript-audio-pauze`, `transcript-opslagfout`, `herstel`, `herstel-verwijderen`, `herstel-bezig`, `herstel-transcript`. Daarnaast matching varianten voor Engels, alleen microfoon en brononderbrekingen.

Bewerken pas na afronden, opslagstatus, terugluisteren alleen met bewaarde audio, een tijdelijke resultaatmelding na audioverwijdering en expliciet beheer van herstelbestanden. Herstel beweert niet dat ontbrekende audio is teruggevonden.

### Document instellen

`document`, `document-chatgpt`, `document-api` en keuzevarianten voor de drie workflows en uitvoertaal. `modellen`, `modellen-api` en `transcript-verzenden` met routespecifieke terugkeer.

De betaalroute is een bewuste keuze. Transcriptinzage en modelkeuze vanuit de API-route keren niet stil naar een ChatGPT-betaalroute terug. Zonder koppeling is de primaire actie koppelen, niet genereren.

### OpenAI koppelen

`koppelingen`, `login`, `login-browser`, `login-klaar`, `login-geen-toestemming`, `login-mislukt`, `login-verlopen`, `api`, `api-controle`, `api-ongeldig`, `limiet`.

Beide routes staan naast elkaar; API-sleutel is gemaskeerd. Browserlogin, ontbrekende planrechten, ongeldige sleutel, verlopen toegang en gebruikslimiet hebben eigen toestanden en herstelacties. De browserpagina zelf hoort bij OpenAI en wordt niet nagetekend. Het enige externe prototypeadres is ChatGPT Usage.

### Generatie en documentconcept

`genereren`, `genereren-api`, annuleerbevestigingen, `generatie-mislukt`, `generatie-ongeldig`, `generatie-geweigerd`. Daarna `concept`, `concept-bewerken`, `concept-gecontroleerd`, `concept-verouderd`, `concepten`, `actie-bewerken`, `visualisatie`, `visualisatie-ongeldig`, `concept-zonder-grafiek`.

Geen fictief generatiepercentage. Ongeldige output is geen exporteerbaar concept. Bewerkingen en inhoudelijke controle zijn afzonderlijke acties. Koppen en alinea's krijgen bewerkvelden; langere inhoud scrolt met vaste acties. Matching conceptfixtures zijn uitgewerkt voor vergadernotulen, gespreksverslag, samenvatting en Engelstalige output. Grafiekwaarden zijn naast hun bronfragment controleerbaar. De ongeldige grafiek bevat bewust een afwijkende waarde en biedt verwijderen of opnieuw genereren, niet ongecontroleerd exporteren.

De prototypevariabelen `workflow` en `diagramRemoved` bewaren de gekozen documentsoort en grafiekverwijdering bij terugkeer uit gedeelde grafiek-, actiepunt- en exportschermen. `connection` bewaart de actieve ChatGPT-/API-route. Document- en grafiekcontrole gebruiken dezelfde volledige afdrukpagina.

### Export

`export`, `export-word`, `export-pdf`, voortgangstoestanden, `export-gedeeltelijk`, `export-klaar`, afzonderlijke enkelbestandsresultaten, `export-map`, `export-overschrijven`, `export-geen-toegang`.

Word, PDF of beide, doelkeuze, bestaande bestanden en resultaat per bestand. Onafhankelijke opties gebruiken keuzevakken, niet meerdere geselecteerde radioknoppen. Na gedeeltelijk succes wordt alleen PDF opnieuw uitgevoerd, ook als een andere PDF-map gekozen wordt; er is geen nieuwe generatie nodig. Het openen van Word verandert een mislukte PDF niet in een geslaagd bestand.

### Instellingen en kleiner venster

`instellingen` en expliciete compacte versies van sessies, voorbereiden, transcript en documentinstelling op **1024 × 768**. De overige schermen zijn ontworpen op **1440 × 960**.

Compact gebruikt een smallere menukolom en heringedeelde inhoud, zonder het lettertype te verkleinen. Documentinstellingen stapelen in plaats van de velden te laten overlappen. Langere inhoud scrolt binnen het leesvlak; de primaire bediening blijft buiten dat vlak staan. Dit zijn expliciete venstervarianten, geen bewijs dat een MAUI-app al op willekeurige venstergroottes werkt.

## Prototype gebruiken

Kies op een schermpagina een flowstart in FigCraft en start Present.

- **Eerste gebruik:** model downloaden → controleren → laden → opname voorbereiden.
- **Opnemen en document maken:** sessies → nieuwe opname → pauzeren/hervatten → afronden → transcript controleren → document instellen.
- **ChatGPT-route:** koppelen → aanmelden → wachten op browser → gekoppeld → terug naar document → expliciet genereren.
- **API-route:** koppelen → sleutel controleren → terug naar document → expliciet genereren.
- **Bronverlies herstellen:** alle bronnen gepauzeerd → opnieuw kiezen of alleen microfoon → hervatten.
- **Alleen PDF herstellen:** Word opgeslagen, PDF mislukt → alleen PDF opnieuw → beide bestanden opgeslagen.

Andere fouten hebben eigen flowstarts; geen kunstmatige knoppen “simuleer fout” in de appinterface. Korte tijdgestuurde overgangen representeren verwerking. Ze doen geen netwerk-, audio- of bestandswerk.

## Voorbeeldgegevens en grenzen

- Alle gegevens zijn ontwerpfixtures. `Whisper small`, 466 MB en `GPT-5.1` zijn voorbeelden, geen gekozen of bewezen libraries/modellen en geen garantie dat een account toegang heeft.
- Geen echte aanmelding, API-aanvraag, microfoonopname of export uitgevoerd. Koppelingshaalbaarheid blijft de afzonderlijke technische proef uit `docs/openai-integratie.md`.
- Het prototype demonstreert vaste toestanden, geen complete applicatiestatusmachine. Vrij typen, systeembestanden openen, Windows-instellingen en alle mogelijke combinaties van workflow/taal/bewaarinstelling zijn nog geen werkende implementatie.
- De hoofdconceptfixture is vergadernotulen; daarnaast zijn gespreksverslag, samenvatting en Engelse uitvoer als afzonderlijke voorbeeldconcepten opgenomen. Het prototype is geen volledige toestandsmachine voor elke combinatie van instellingen.
- De voorbeeldflow exporteert aanvankelijk bewust gedeeltelijk, zodat de PDF-herstelactie beoordeeld kan worden. Dit is geen fout in een bestaande exportbibliotheek.
- Toetsenbordvolgorde en toegankelijke namen staan als FigCraft-annotaties bij de schermen; focusvormen staan in de componentbibliotheek. Native toetsenbordbediening, screenreader en Windows-schaalfactoren moeten later in de MAUI-app worden getoetst.

## Verificatie en reproductie

- `screens.manifest.json` koppelt schermnamen aan frame-ID's en renders in `screens/`.
- Het lokale `verification.json` bevat de geometrie-, font- en prototypecontroles en de paden naar de contactbladen voor visuele review.
- Toegankelijkheidsaudit wordt per scherm uitgevoerd om de interne tekstmeetlimiet van één grote documentaudit te vermijden.
- De audit kan een expliciet scrolvlak als afsnijden melden. Dat wordt alleen als bedoeld scrollen aangemerkt wanneer de native documentdata daadwerkelijk `overflow: vertical` bevat.
- `python design/build_pages.py` breidt de goedgekeurde ankerbasis uit. Een hashcontrole weigert onbekende handmatige wijzigingen te overschrijven; de vorige inhoud wordt buiten de repo veiliggesteld.
- Bij een schone checkout reconstrueert het script de ankerbasis uit `leesblad.commands.json` en bewaart die lokaal in `.screens-anchor.figcraft`. De tijdelijke back-up en gegenereerde logbestanden horen niet in Git.
- `python design/review_pages.py` controleert de uitvoer. De contactbladen gebruiken Windows System.Drawing; geen extra Python-packages nodig.

## Onafhankelijke review

Een aparte reviewer heeft de hoofdschermen, compacte versies, contactbladen en native prototypeverbindingen beoordeeld. De eerste ronde vond zes blokkerende inconsistenties in exportstatus, sessie-identiteit, instellingenbehoud, bronherstel, bewerkvelden en radio-/checkboxgebruik. Die zijn hersteld en opnieuw beoordeeld.

De opdrachtgever wees daarna de inhoudelijke opzet af op vijf punten: losse grafieken, onduidelijke menugrens, lage dichtheid, onduidelijke abonnementskoppeling en inconsistente navigatie. De herziening in `revise_workspace.py` voert één werkruimte door in alle actuele schermen. Een nieuwe, onafhankelijke visuele/IA-review vond geen hoge of middelzware bevindingen tegen die vijf punten. Dit is nadrukkelijk geen gebruikersgoedkeuring of native toegankelijkheidstest.

Versies horen in Git, niet in de bestandsnaam. Het actieve ontwerp blijft `transcrai-leesblad.figcraft`.
