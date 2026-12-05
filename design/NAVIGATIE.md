# TranscrAI — vaste navigatie en documentcontrole

**Status:** herziene navigatie en documentcontrole goedgekeurd op 5 december 2026. Dit vervangt de eerdere paginagebonden menustructuur.

## Vaste werkruimte

Links staan op ieder actueel scherm dezelfde drie ingangen, in dezelfde volgorde:

1. **Sessies** — opnames terugvinden, transcript openen en documenten maken.
2. **Nieuwe opname** — bronnen kiezen, opnemen en het transcript afronden.
3. **Instellingen** — weergave, transcriptiemodel en opgeslagen OpenAI-koppelingen beheren.

Het menu heeft een eigen oppervlak en een doorlopende scheidingslijn op 224 px. Het actieve onderdeel is gemarkeerd. Bij een kleiner venster wordt dit 200 px. De header bevat alleen de appnaam, het paginapad en de kleine maan-/zonknop; geen wisselende actieknoppen.

Status, opnametijd, audiobronnen en documentinformatie staan binnen de inhoud of in een benoemde inspectiekolom rechts. Ze vervangen geen hoofdmenu-items. Tijdens een lopende opname blijft bij navigatie naar andere onderdelen een compacte opnamestatus onder de drie menu-ingangen zichtbaar. Opnieuw Nieuwe opname kiezen opent dan de bestaande opname, ook bij pauze of bronverlies; er wordt niet ongemerkt een tweede opname gestart.

## Hoe je bij de hoofdschermen komt

- **Sessies → opname openen → Transcript.** Daar staat de actie **Document maken**. De inhoudswerkbalk **Documenten** opent de bestaande documentconcepten van die sessie.
- **Document maken** toont workflow en uitvoertaal links, de actieve AI-koppeling rechts. Daarna **Concept genereren**.
- **Document** is de volledige afdrukweergave. **Tekst bewerken** opent de inhoudsvelden met dezelfde documentpagina ernaast. **Concept gecontroleerd** maakt de huidige versie exporteerbaar.
- **Exporteren** volgt vanuit het gecontroleerde document; Word, PDF of beide worden expliciet gekozen.
- **Nieuwe opname → Opname starten → Stoppen en afronden → Transcript.** De opnameknoppen staan bij de inhoud, niet in de globale header.
- **Instellingen → OpenAI-koppelingen → account of sleutel beheren.** Deze beheerroute keert terug naar Instellingen. Koppelen vanuit Document maken keert juist terug naar dat document.

Fouttoestanden zoals bronverlies, modeldownloadfout en gedeeltelijk mislukte export verschijnen bij die gebeurtenis. Het zijn geen aanvullende hoofdmenu-opties. Hun losse FigCraft-flowstarts dienen om herstel te kunnen beoordelen.

## ChatGPT-abonnement versus API

Het rechter paneel van Document maken noemt de betaalroute expliciet:

- **ChatGPT-abonnement:** gekoppeld ChatGPT-account en een keuzelijst met een model uit dat account. Geen sleutelveld of API-afrekening binnen deze geselecteerde route.
- **API-sleutel:** API-verbinding, toegestaan API-model en afrekening via OpenAI Platform.
- **Niet gekoppeld:** alleen de relevante koppelactie. Er wordt niet gegenereerd voordat die route bruikbaar is.

De voorbeeldhoofdflow start met een opgeslagen ChatGPT-verbinding. Een bewuste eerste-gebruik-flow start zonder koppeling. De prototypevariabele `connection` bewaart de gekozen route na aanmelden of sleutelcontrole; opnieuw Document maken openen vraagt dus niet blind opnieuw om koppelen.

`recordingActive` en `activeRecording` bewaren opnamecontext bij globale navigatie; terugkeren verliest taal, audiobewaring, pauze of onderbreking niet.

Modelnamen, accounttype en sleutelmasker blijven ontwerpfixtures, geen bewijs van werkende OpenAI-toegang.

## Volledig document in plaats van losse grafieken

De controleweergave toont de hele voorbeeldpagina: titel, tekst, besluiten, grafiek en actiepunten in één afdrukopmaak. Papier blijft wit in beide app-thema's, zodat dezelfde exportinhoud beoordeeld wordt.

Een grafiek selecteren laat die documentpagina staan en opent waarden en bronfragmenten in de inspectiekolom. **Selectie sluiten** verwijdert alleen de selectie. Grafiekverwijdering is zichtbaar in het document en blijft behouden bij controle en export.

**Pagina passend** toont de hele pagina. De vergrote leesweergave laat het volledige document scrollen; het is geen losse grafiekpagina. De gestructureerde editor toont tekstvelden naast het documentvoorbeeld.

Dit is een volledig opgemaakte FigCraft-voorbeeldpagina, nog geen geïmplementeerde Word-/PDF-renderer.

## Dichtheid

Het sessieoverzicht gebruikt een lijst met kolommen voor opname, datum, duur en status. Rijen zijn 52 px hoog; op 1440 × 960 passen tien voorbeeldopnames tegelijk. Er is geen grote kaart per opname.

Paginatitels zijn 32 px en transcripttekst 20 px, met behoud van Caladea/Open Sans. Hoofdacties blijven 48 px hoog. Kleinere vensters gebruiken echte herindeling en scrollen; tekst wordt niet onleesbaar verkleind.

## Prototypegrenzen

De Productoverleg-fixture demonstreert de volledige opname-/document-/exportflow. Extra rijen in de opnamelijst openen eigen, correct benoemde leesfixtures om de lijst en navigatie te kunnen beoordelen; ze zijn geen afzonderlijk uitgewerkte AI-workflowsets.

De oorspronkelijke stijlstudie staat onder **Archief — stijlstudie C**. Alleen **Schermen — Licht** en **Schermen — Donker** zijn de actuele navigatievoorstellen. Geen frontendcode of echte provider-/audio-/exportactie is uitgevoerd.
