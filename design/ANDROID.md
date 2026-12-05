# TranscrAI voor Android — Leesblad

**Status:** de opdrachtgever heeft de Android-ontwerpen in licht en donker op 5 december 2026 goedgekeurd.

Open [transcrai-android.figcraft](transcrai-android.figcraft) in FigCraft. **Android — Licht** en **Android — Donker** bevatten dezelfde klikbare flow op 412 × 917. Vijf controleframes per thema laten belangrijke schermen ook op 360 × 800 zien. **Componenten** bevat de gedeelde Leesblad-knoppen, velden, thema-iconen en typografie.

## Van opname naar bestand

- **Sessies, Opname en Instellingen** staan vast onderaan. Tijdens opname blijven pauzeren en stoppen boven de Android-gebarenzone bereikbaar. Als je weg navigeert, brengt de opnamevermelding je terug naar dezelfde sessie, ook als die gepauzeerd is.
- **Na stoppen** volgt eerst de afronding en daarna alleen het transcript. Documenten openen apart. De afdrukweergave toont de volledige witte pagina in beide thema’s; bij grafiekcontrole blijft dezelfde pagina als miniatuur boven de waarden en het bronfragment zichtbaar.
- **Document maken** houdt ChatGPT-abonnement en API-sleutel als aparte betaalroutes. **Te versturen tekst bekijken** staat direct boven **Concept genereren**, ook op het compacte scherm. Aanmelden en teruggaan levert nog geen generatie op.
- **Exporteren** gebruikt onafhankelijke Word- en PDF-keuzes. Als Word al is opgeslagen, biedt het herstelpad alleen opnieuw opslaan van PDF aan.

## Android-keuzes

Microfoon is de standaardbron en **Audio bewaren** staat standaard uit. **App-audio** is optioneel: Android vraagt toestemming via het systeem en alleen daarvoor geschikte afspeelbare media zijn beschikbaar. Telefoon- en andere gespreksaudio of door apps geblokkeerde audio wordt niet beloofd. Bij verlies van toestemming pauzeert de opname en kiest de gebruiker expliciet hoe die verdergaat. Zie de [Android-documentatie over AudioPlaybackCapture](https://developer.android.com/media/platform/av-capture).

Toestemming, modeldownload, browseraanmelding, OpenAI-generatie, Android-bestandskiezer en delen zijn **prototypestappen met voorbeeldgegevens**. De ontwerpen doen geen echte opnames, aanmelden of export. Het Android-bestand staat los van de goedgekeurde Windows-versie.

## Controle

De 194 frames zijn in FigCraft gerenderd en gecontroleerd op lettertypen, geometrie en zichtbaarheid van de vaste bediening. De audit meldt alleen inhoud die bewust scrolt en de verkleinde paginaminiaturen; waarden en bronpassages staan daarnaast op leesbare grootte. De opgeslagen prototypeverbindingen zijn in beide thema’s doorlopen voor opname en pauze, herstel, tekstinzage, beide betaalroutes en alleen-PDF-herstel.
