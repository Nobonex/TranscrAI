# TranscrAI — ontwerprichtingen

## Status en scope

De opdrachtgever heeft de herziene volledige schermset op 5 december 2026 expliciet goedgekeurd. **Leesblad** is de basis voor de MAUI-implementatie: vaste navigatie, compact sessieoverzicht, afzonderlijke ChatGPT- en API-koppelingen en documentcontrole in volledige afdrukweergave. De vier oorspronkelijke richtingen blijven als verkenning bewaard.

Bestandsnamen bevatten geen versienummers. Eén vast pad per artefact; versiegeschiedenis hoort in Git.

Bronnen: `docs/mvp.md`, `docs/gebruikersflow.md` en `docs/openai-integratie.md`.

Dit is een operationele werkapp voor iemand die gesprekken omzet in bruikbare documenten, geen marketingwebsite. Uitgangspunt: Nederlandse interface, toetsenbordbediening en veel leesbare transcripttekst. De toepassingscontext is een werkgesprek; er wordt geen specifieke beroepsgroep verondersteld.

**Wat moet blijven hangen:** de opname wordt een leesbaar manuscript, daarna een volledig controleerbaar document. Globale navigatie blijft vast; taakgebonden bediening hoort bij de inhoud.

**Copyregel van de opdrachtgever:** geen permanente privacyclaims, instructiezinnen die de bediening herhalen of algemene weetjes. Toon alleen inhoud, bediening en taakrelevante status. Leg gevolgen uit op het beslismoment; toon een fout met herstelactie wanneer die optreedt, niet als permanente voetnoot.

**Toon:** aandachtig, bronvast, werkgericht.

## Gemeenschappelijke inhoud

- Sessie: Productoverleg, 30 november 2026.
- Nederlands transcript, microfoon en systeemgeluid, opname loopt 24:18.
- Bronapparaten en afzonderlijke niveaus; geen gefingeerde persoonsnamen.
- Audio bewaren staat uit; tijdelijke audio wordt na geslaagde transcriptie en opslag verwijderd.
- Voorlopige tekst is expliciet gemarkeerd.
- Pauzeren en stoppen blijven makkelijk vindbaar; stoppen rondt eerst het transcript af en verstuurt niets naar OpenAI.
- Uitgeschreven cijfers in het testgesprek: 18 interviews afgerond, nog 6 gepland. Dit zijn demonstratiegegevens, geen modelresultaat.

## A — Werkbank

- Metafoor: een werkbank met gereedschap aan de zijkant en een groot vrij werkvlak.
- Structuur: smalle sessienavigatie links, ruime transcriptkolom midden, bronnen rechts.
- Type: Nunito Sans voor titels, Carlito voor leestekst.
- Palet: koel lichtblauw, donker marine en een duidelijke blauwe primaire knop.
- Gedrag: direct werken binnen één blijvende werkruimte; instellingen rechts zijn dichtbij.
- Constraints: geen schaduwen; alleen de geselecteerde sessie krijgt een gevuld navigatievlak.
- Risico: drie kolommen vragen een voldoende breed venster; smaller moet de bronkolom inklappen.

## B — Regie

- Metafoor: een opname-regietafel met twee herkenbare ingangskanalen.
- Structuur: donkere bron- en transportkolom links, lopend transcript rechts; bronmonitoring is dominant.
- Type: Montserrat voor tijd en opnamekop, Lato voor transcript en bediening.
- Palet: petrol en leigrijs, licht cyaan voor actieve audio; warm geel voor de afrondactie.
- Gedrag: opnamebediening blijft vast; tekst beweegt onafhankelijk in het leesvlak.
- Constraints: uitsluitend vlakke kleurvlakken; geen generieke kaarten rond elk transcriptfragment.
- Risico: bronapparatuur kan te veel aandacht krijgen ten koste van rustig nalezen.

## C — Leesblad

- Metafoor: een spraakopname die direct een leesbaar manuscript wordt.
- Structuur: één brede, gecentreerde tekstkolom met een compacte opnamebalk bovenin en broninformatie in de marge.
- Type: Caladea voor transcript en titel, Open Sans voor bediening.
- Palet: zeer licht rozerood, wijnkleurige inkt en een framboosaccent; geen crème of terracotta.
- Gedrag: de tekst is het werkvlak; terug naar de nieuwste passage is een expliciete leesactie.
- Constraints: geen kaartgrid; geen kader om het transcript. Tijdmarkeringen horen in de marge.
- Risico: opnameapparaten zijn minder prominent; hun status mag nooit alleen in decoratieve tekens verdwijnen.

## D — Traject

- Metafoor: een productieproces met drie werkstations: opnemen, tekst controleren, document maken.
- Structuur: horizontale fasenavigatie, brede transcriptwerkruimte en een vaste bron-/transportstrook onderaan.
- Type: Poppins voor fasekoppen, BIZ UDPGothic voor transcript en bediening.
- Palet: zacht groen, donkergroene inkt en een goudgele primaire actie.
- Gedrag: stapsgewijs verder na afronden van de huidige fase; opnameknoppen blijven onderaan vast.
- Constraints: geen linkernavigatie; afgeronde fasen en toekomstige fasen zijn tekstueel benoemd, niet alleen gekleurd.
- Risico: een te strakke wizard kan bestaande sessies onnodig opsluiten; teruggaan moet later mogelijk blijven.

## Gemeenschappelijke ontwerpregels

Grid: 8 px; type: 12/14/16/20/24/32/40/48. Body-regelhoogte ongeveer 1,5. Geen kleine lichtgrijze hoofdtekst, automatische scroll tijdens teruglezen of verzonnen voortgangspercentages.

De lettertypen zijn aanwezig in FigCraft zelf (OFL-licentiebestanden bij de installatie); er worden geen fonts geïnstalleerd. De daadwerkelijke familienamen zijn gecontroleerd met `text.fonts`. Source Sans 3 bleek niet beschikbaar en is daarom niet gebruikt.

Elke richting krijgt eigen kleurvariabelen met dezelfde semantische namen. Bron- en opname-indicatoren zijn eigen bewerkbare geometrie, geen screenshot, stockillustratie of iconpakket.

De eerste richtingen zijn statische ankerontwerpen, geen volledige prototypeflow. Hover, focus, fouten, compacte vensters en de rest van de gebruikersflow worden uitgewerkt na de richtingskeuze. Deze beperking moet bij de presentatie duidelijk blijven.

## Bestanden en controle

- Bewerkbaar ontwerp: `design/transcrai-richtingen.figcraft`.
- Renders: `design/richting-a.png` tot en met `design/richting-d.png`.
- Reproductie: `design/build_directions.py`; gebruikt de lokaal geïnstalleerde FigCraft-CLI, geen appfrontend. Opnieuw uitvoeren vervangt de gegenereerde ontwerpbestanden; bewaar handmatige wijzigingen eerst onder een andere naam.
- Alle vier renders visueel gecontroleerd. FigCraft meldt geen ontbrekende fonts en geen bevindingen bij de ingebouwde toegankelijkheidsaudit. Dit bewijst geen werkende toetsenbordbediening of toegankelijke MAUI-implementatie; die bestaan nog niet.
- Richtingskeuze en het herziene volledige klikbare ontwerp zijn goedgekeurd.

## Gekozen richting — herziene lichte en donkere variant

- Actueel bestand: `design/transcrai-leesblad.figcraft`, renders `design/leesblad-light.png` en `design/leesblad-dark.png`.
- Reproductie: `design/build_leesblad.py`. De oorspronkelijke compositie en typografie van C worden hergebruikt.
- Verwijderd: de privacy-/instructievoetnoot, de uitleg over tijdelijke audio, de permanente aanduiding lokale transcriptie en de dubbele opnameduur onderaan.
- Behouden: titel, taal, actieve bronnen en apparaten, niveaus, bewaarinstelling, duur, opnamestatus en voorlopige tekst.
- Eén variabelencollectie `Leesblad` met echte modi `Light` en `Dark`. Beide hebben dezelfde geometrie en typografie; donker is opnieuw gekozen, niet automatisch geïnverteerd.
- Light: achtergrond `#FAF7F9`, tekst `#402535`, secundair `#735A67`, accent/actie `#972D5D`, tint `#F3E5ED`, bedieningsrand `#9E7C8D`.
- Dark: achtergrond `#211B21`, tekst `#F3E7EE`, secundair `#C5AAB9`, accent `#ECA2C3`, actie `#E6A0C2` met tekst `#321F2A`, tint `#452F3E`, bedieningsrand `#927B88`.
- Op verzoek van de opdrachtgever staat de themaknop klein rechtsboven: een maantje in licht thema, een zonnetje in donker thema. Geen zichtbaar tekstlabel of themaknop in de bladmarge. Het pictogram is 24 px met een klikdoel van 44 × 44 px; bij implementatie krijgt het een tooltip en toegankelijke actienaam.
- De themaknop schakelt in het FigCraft-prototype tussen beide ankers. Het prototype is nog geen uitgewerkte instellingenpagina.
- Dit anker is de stijlstudie; de goedgekeurde schermset staat op **Schermen — Licht** en **Schermen — Donker**.

## Uitgewerkte schermen

Het actieve bestand bevat **Componenten**, **Schermen — Licht** en **Schermen — Donker**. De oude ankerpagina heet **Archief — stijlstudie C** en is niet de actuele navigatie. Zie [de herziening van navigatie en documentcontrole](NAVIGATIE.md) en [scherminventaris en prototypehandleiding](SCREENS.md).

De oorspronkelijke kleurcollectie, typografie en goedgekeurde ankers zijn hergebruikt. Aanvullende semantische kleuren:

- Fout: licht `#9B2736` op `#FBEAEE`; donker `#FFA3B0` op `#432A33`.
- Succes: licht `#216343`; donker `#A6D8BC`.
- Knop hover: licht `#80234E`; donker `#F0B4CF`.
- Knop ingedrukt: licht `#681B40`; donker `#D98DB2`.
- Uitgeschakeld: licht tekst `#6F5964` op `#E5DAE0`; donker tekst `#B6A1AE` op `#3A3038`.
- Afdrukvoorbeeld in beide modi: papier `#FFFFFF`, inkt `#2C2630`, secundair `#666066`, lijn `#C7BEC5`, grafiek `#7C3657` en `#B396A6`. Papier wordt niet met de app-thema's geïnverteerd.

Knoppen hebben default-, hover-, pressed-, disabled-, focus- en loadingvarianten; velden default, focus, fout en disabled. Beweging blijft beperkt tot korte toestandsovergangen. Implementatie moet de systeemvoorkeur voor verminderde beweging volgen en daarvoor direct wisselen.
