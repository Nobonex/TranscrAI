# TranscrAI — gebruikersflow en functionele uitwerking

**Status:** functionele basis voor het goedgekeurde Leesblad-ontwerp. De opdrachtgever heeft de herziene volledige schermset op 5 december 2026 goedgekeurd. Actueel: `design/transcrai-leesblad.figcraft`; zie `design/NAVIGATIE.md` en `design/SCREENS.md`.

De opdrachtgever heeft gekozen voor:

- Per opname kiezen of de audio bewaard blijft; standaard alleen tijdelijk voor transcriptie.
- Tekst en actiepunten in de app corrigeren vóór export, zonder volledige Word-editor.
- Grafieken controleren en verwijderen, zonder uitgebreide grafiekontwerper.
- Richting C — Leesblad, zowel licht als donker; geen nutteloze weetjes, permanente privacyclaims of overbodige instructies in de UI. Benodigde uitleg verschijnt bij de relevante keuze of fout.

De overige interacties hieronder zijn de uitwerking van de afgesproken MVP. Visuele indeling, stijl en navigatie worden daarna in FigCraft ter goedkeuring voorgelegd.

## 1. Eerste gebruik en sessieoverzicht

De gebruiker kan een opname starten, een bestaande sessie openen of op Windows een losse notitie maken. Bij een opname horen de titel, opnametijd, bronnen, het transcript en eventuele notities en documentversies. Op Windows opent **Sessies** de nieuwste opname naast de lijst met opnames. De lijst doorzoekt titels, datums, statussen, projecten en transcripttekst.

- Op Windows opent **Nieuwe notitie** (`Ctrl+N`) een leeg schrijfvlak. **Nieuwe opname** opent de keuze van audiobronnen. Op Android blijft **Nieuwe opname** de primaire actie.
- Voor opname en dictatie moet het lokale transcriptiemodel beschikbaar zijn. Typen kan ook zonder model. Toon bij de eerste download modelnaam, downloadgrootte en doelmap; downloaden begint pas na een bewuste actie.
- De app onderscheidt downloaden, controleren, laden, gereed, mislukt en onvoldoende schijfruimte. Een niet-gecontroleerd of onvolledig model wordt niet gebruikt.
- Opnemen vereist geen OpenAI-login. Internet is alleen nodig voor modeldownload en later voor AI-documentgeneratie.
- Verwijderen van een sessie vraagt bevestiging en benoemt welke lokale audio, transcripties, notities en documentversies worden verwijderd. Zelf geëxporteerde bestanden buiten de app worden niet stilzwijgend verwijderd.

### Notities op Windows

**Notities** doorzoekt pagina’s, projecten en notitietekst. Een losse notitie krijgt de opgegeven titel of verschijnt onder de eerste tekstregel. Een leeg concept met een subpagina of een handmatig gekozen plek in de volgorde wordt bewaard als **Naamloze notitie**.

- In de projectboom verplaatst de gebruiker een pagina met haar subpagina’s door de titel te verslepen. Een kader markeert de nieuwe bovenliggende pagina of map. Een lijn markeert de plaats in de volgorde op hetzelfde niveau als de doelpagina. De volgorde blijft bewaard na herstart.
- Tijdens een handmatige opname of Teams-gesprek kan de gebruiker wisselen tussen **Transcript**, **Mijn notities** en, bij voldoende ruimte, **Naast elkaar**. Bij verkleinen vanuit de gedeelde weergave blijft het schrijfvlak open. **Tijd invoegen** gebruikt de tijdlijn van het transcript.
- In een losse notitie of na de opname zet **Dicteren** lokaal herkende microfoonspraak bij de cursor. In **Naast elkaar** blijft het opgeslagen transcript doorzoekbaar. De tijdelijke dictaatopname wordt na verwerking verwijderd. Opname en dictatie gebruiken de microfoon nooit tegelijk.
- Bewaar notities automatisch, bij `Ctrl+S` en voor het verlaten van de sessie. Bij een schrijffout blijft de tekst beschikbaar met **Opnieuw proberen**. Een onleesbare notitie is beveiligd tegen overschrijven.
- Opnieuw transcriberen en audio verwijderen behouden de notities. Als er geen transcript is en de gebruiker het laatste audiofragment verwijdert, blijven de notities als losse notitie beschikbaar. Notities blijven buiten transcriptrevisies, opnamechat en documentgeneratie.
- Via **Project koppelen** kan de gebruiker een opname aan een project toevoegen. Opname en notitie hebben elk een eigen projectkeuze. **Koppelingen → MCP** geeft per project toegang tot de opgeslagen pagina’s en gekoppelde transcripties.
- **Chat** in de hoofdnavigatie beantwoordt vragen over meerdere opgeslagen opnames en notities. De gebruiker kan de bronnen beperken tot één type of project en vanuit een antwoord de aangehaalde pagina of passage openen.

## 2. Opname voorbereiden

De gebruiker kiest microfoon, systeemgeluid of beide. Bij microfoon en systeemgeluid worden het invoer- en uitvoerapparaat elk expliciet getoond, met een afzonderlijke niveau-indicatie.

- Minstens één bron moet geselecteerd en beschikbaar zijn.
- Kies Nederlands of Engels voor de transcriptie. Een automatische taalkeuze of betrouwbare herkenning van taalwisselingen binnen één opname is nog geen toezegging.
- De schakelaar **Audio bewaren** staat standaard uit en geldt alleen voor deze opname.
- Leg uit: systeemgeluid omvat de mix op het gekozen uitvoerapparaat, niet alleen Teams. Adviseer een hoofdtelefoon om dubbele opname van luidsprekergeluid via de microfoon te beperken; beloof geen automatische echo-onderdrukking.
- Maak duidelijk dat de gebruiker verantwoordelijk is voor toestemming om het gesprek op te nemen.
- **Opname starten** wordt pas beschikbaar als bronnen, model en lokale opslag gereed zijn. Ontbrekende toegang geeft een herstelactie in plaats van alleen een uitgeschakelde knop.

## 3. Opnemen en lokaal transcriberen

Tijdens de opname staan op Windows de bronapparaten, niveaumeters en opnameknoppen onder het werkblad. De duur, het transcriptiemodel en de bewaarinstelling staan bij de titel.

- **Pauzeren** stopt het vastleggen van nieuwe audio voor alle bronnen; eerder opgenomen audio mag nog worden verwerkt. **Hervatten** gaat expliciet verder.
- **Stoppen** beëindigt de audio-opname en rondt het transcript af. Op Windows blijven de notities intussen bewerkbaar.
- Voorlopige tekst is visueel herkenbaar en kan nog veranderen. Transcriptpassages zijn bewerkbaar na het afronden of herstellen van het transcript.
- Live tekst blijft leesbaar wanneer de gebruiker terugscrollt. Een actie **Naar nieuwste tekst** brengt de gebruiker terug; geen gedwongen scroll tijdens nalezen.
- Toon oplopende transcriptievertraging eerlijk. Een bewegende niveau-indicatie alleen betekent niet dat transcriptie bij is.
- Tijdens het navigeren blijft de opname lopen. Op Windows opent **Naar opname** het werkblad weer. Bij het sluiten van het venster kan de gebruiker kiezen tussen **Doorgaan** en **Stoppen en sluiten**. Een geforceerde beëindiging of slaapstand kan de opname onderbreken.

### Onderbrekingen

- Bij wegvallen van een geselecteerde bron pauzeert de app de hele opname, toont de getroffen bron en vraagt opnieuw te kiezen of expliciet met minder bronnen verder te gaan. Geen stille overschakeling naar een ander apparaat.
- Een onderbreking wordt op de sessietijdlijn vastgelegd. Niet-opgenomen tijd verschijnt niet alsof er doorlopend is opgenomen.
- Bij schijfruimtegebrek stopt de opname veilig voor zover mogelijk; toon welke gegevens bewaard zijn. Claim niet dat niet-geschreven audio is hersteld.
- Na een crash biedt de app herstel van reeds opgeslagen fragmenten aan. Ontbrekende fragmenten blijven als onderbreking zichtbaar.

## 4. Transcript controleren en sessie bewaren

Na het stoppen toont de app eerst **Transcript afronden**. Na het opslaan opent **Transcript openen** het bewerkbare transcript met de bijbehorende notities op Windows.

- De gebruiker kan tekst en sessietitel corrigeren. Toon of wijzigingen opgeslagen zijn; bij een opslagfout blijft de tekst in beeld en is opnieuw opslaan mogelijk.
- Segmenteer transcripttekst met tijdmarkeringen. Gebruik bronlabels waar betrouwbaar beschikbaar; **Microfoon** en **Systeemgeluid** zijn geen persoonsnamen.
- Automatische sprekeridentificatie en diarization zijn geen MVP-eis. Bij gespreksverslagen blijft een onbekende spreker onbekend.
- Als bewaren was ingeschakeld, kan de gebruiker de opname lokaal afspelen, pauzeren en naar een tijdstip springen. Audio wordt niet naar OpenAI gestuurd.
- Als bewaren uit stond, verwijdert de app tijdelijke audio pas na geslaagde transcriptie én bevestigde lokale opslag van het transcript. Laat daarna weten dat terugluisteren en opnieuw transcriberen niet meer mogelijk zijn.
- Bij mislukte of onvolledige transcriptie blijft tijdelijke audio alleen beschikbaar voor herstel. Benoem dat expliciet en bied **Transcriptie opnieuw proberen** of **Tijdelijke audio verwijderen** aan; verwijder niet automatisch de enige herstelbron.
- Herstelbewaring is geen onbeperkte bewaartoestemming. Maak achtergebleven herstelbestanden bij heropenen zichtbaar, met hun grootte en verwijderactie. Werk de technische opruimstrategie uit in issue #7.
- Een afgeronde sessie blijft bruikbaar zonder netwerk of gekoppeld OpenAI-account.

## 5. Documentworkflow kiezen en bewust starten

Vanaf een opgeslagen, afgerond transcript kiest de gebruiker **Document maken**.

Er zijn drie workflows:

- **Vergadernotulen:** onderwerpen, besluiten en acties; deelnemers alleen wanneer bekend uit het transcript.
- **Gespreksverslag:** aanleiding, besproken onderwerpen, bevindingen en afspraken.
- **Samenvatting met actiepunten:** korte kernpunten en een expliciete actielijst.

Voor het starten ziet de gebruiker:

- De gekozen transcriptversie, workflow en uitvoertaal (Nederlands of Engels).
- Het actieve OpenAI-account of de API-sleutelverbinding, de betaalroute en een beschikbaar model.
- Welke transcripttekst naar OpenAI gaat. Er gaat geen audio mee en geen tekst uit andere sessies.
- Een herstelactie als nog geen bruikbare koppeling bestaat. Na koppelen keert de gebruiker terug naar dezelfde sessie zonder automatische generatie.

**Concept genereren** is de expliciete verzendactie. Een lege tekst kan niet worden verstuurd. Te grote invoer geeft uitleg; tekst wordt niet stil afgekapt. Eventueel opdelen van lange transcripties moet eerst technisch worden gevalideerd.

Tijdens generatie toont de app voortgang zonder een fictief voltooiingspercentage. **Annuleren** stopt het wachten en verdere verwerking waar mogelijk; het kan al gemaakte providerkosten niet terugdraaien.

De app bewaart de gebruikte transcript- en workflowversie bij het concept. Een nieuwe generatie is een nieuw concept en overschrijft geen bestaande handmatige correcties.

## 6. Documentconcept controleren en bewerken

Een concept wordt pas bewerkbaar en exporteerbaar na succesvolle generatie en inhoudsstructuurvalidatie. Afgebroken streamingtekst is geen voltooid document.

- De gebruiker kan titel, koppen, alinea's en actiepunten corrigeren. Acties bevatten tekst en, indien bekend, een verantwoordelijke en deadline; onbekende waarden blijven leeg.
- Basisbewerkingen zijn tekst wijzigen en actiepunten toevoegen of verwijderen. Vrije paginalay-out, complexe opmaak en een volledige Word-werkbalk horen niet bij de MVP.
- Tabellen en grafieken hebben een controleerbare weergave van hun waarden en relevante transcriptfragmenten. De gebruiker kan een grafiek verwijderen, niet via een uitgebreide ontwerper bewerken.
- Automatisch berekende waarden moeten als afgeleid herkenbaar zijn; gegevens of bronverwijzingen die niet kloppen blokkeren die visualisatie totdat die is verwijderd of een nieuw concept is gemaakt.
- Bewaar wijzigingen lokaal en toon opslagfouten. Een wijziging na **Concept gecontroleerd** trekt die markering in.
- Een transcriptwijziging na generatie markeert het bestaande concept als gebaseerd op een oudere transcriptversie. Het document wordt niet automatisch herschreven; de gebruiker kan het opnieuw controleren of een nieuw concept genereren.
- **Concept gecontroleerd** bevestigt de huidige documentversie als exporteerbaar. Deze inhoudelijke controle is iets anders dan de goedkeuring van de appontwerpen.

## 7. Word en PDF exporteren

De gebruiker kiest een doelmap en bestandsnaam en kan Word, PDF of beide exporteren.

- Export gebeurt lokaal vanuit de gecontroleerde documentversie en dezelfde grafiekgegevens; er is geen nieuwe OpenAI-aanvraag nodig.
- Bestaande bestanden worden niet zonder bevestiging overschreven.
- Toon het resultaat per bestand. Als Word lukt maar PDF mislukt, is de export niet volledig geslaagd; bied alleen de mislukte export opnieuw aan zonder opnieuw te genereren.
- Bij een onbeschrijfbare map, volle schijf of geopend doelbestand blijft het concept bewaard. Bied een andere locatie of opnieuw proberen aan.
- Succes biedt **Bestand openen** en **Map openen**. Word kan buiten de app verder worden bewerkt; zulke wijzigingen worden niet automatisch teruggesynchroniseerd naar het concept of de eerdere PDF.

## 8. Te ontwerpen schermen en toestanden

Dit is een inhoudsinventaris, geen vastgestelde schermindeling:

1. Sessies: leeg, gevuld, onvolledige opname en verwijderen.
2. Lokaal model instellen: download, controleren/laden, gereed en fouten.
3. Opname voorbereiden: bronkeuze, taal, niveaus en audio bewaren.
4. Live opname: lopend, gepauzeerd, vertraging en bronverlies.
5. Transcript: afronden, corrigeren, opslaan, optioneel terugluisteren en herstel.
6. Document instellen: workflow, taal, tekstverzending, model en betaalroute.
7. OpenAI-koppelingen: beide routes, browserlogin, onvoldoende toestemming, limiet en opnieuw inloggen.
8. Documentconcept: generatie, correctie, visualisaties, oudere transcriptversie en controle.
9. Export: doelkeuze, beide bestanden geslaagd, gedeeltelijk geslaagd en herstel.

Het FigCraft-prototype moet ten minste de offline opnameflow, documentgeneratie via beide betaalroutes en twee herstelpaden (bronverlies en mislukte PDF-export) klikbaar maken. Toets Windows-toetsenbordbediening, zichtbare focus, schaalbaarheid en statusmeldingen zonder alleen kleur.

## 9. Acceptatiescenario's voor de verdere uitwerking

- Zonder OpenAI-account een Nederlandstalige microfoonopname maken, transcript corrigeren en opnieuw openen zonder internet.
- Een Engelstalig gesprek met beide bronnen opnemen, pauzeren, hervatten en stoppen; beide bronnen verschijnen in het transcript.
- Een bron verwijderen tijdens opname; de app pauzeert en hervat pas na expliciete keuze. De onderbreking is terug te zien.
- Met standaardinstelling een transcript afronden: tijdelijke audio is pas weg na geslaagde opslag. Met **Audio lokaal bewaren** aan blijft terugluisteren mogelijk.
- Transcriptie laten mislukken: de app toont herstelbare audio en maakt geen aanspraak op een compleet transcript.
- Een van de drie workflows via elke OpenAI-route starten, corrigeren en controleren. Een gebruikslimiet wisselt nooit stil naar een andere betaalroute.
- Na handmatige correcties opnieuw genereren: het eerdere concept met correcties blijft beschikbaar. Transcript aanpassen markeert oudere concepten.
- Word laten slagen en PDF laten mislukken: alleen PDF opnieuw exporteren, met dezelfde gecontroleerde inhoud en zonder nieuwe AI-aanvraag.

Deze volledige MVP-scenario's zijn nog niet uitgevoerd. De eerste MAUI-mijlpaal verifieert de werkruimte, navigatie en thema-instelling.
