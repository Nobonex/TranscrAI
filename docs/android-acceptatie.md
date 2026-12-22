# Android-acceptatie

De app is gebouwd in .NET 11 MAUI op basis van het [goedgekeurde Leesblad-ontwerp](../design/ANDROID.md). De installatie- en bouwinstructies staan in de [README](../README.md#android-bouwen-en-installeren).

## Uitgevoerd

- De Android-release-APK voor ARM64 en x64 is gebouwd. De Android-app is op een Android 16/x64-emulator geïnstalleerd; de Windows-doelvariant bouwt eveneens.
- Op Android 10/x64 is het model vanuit de app gedownload. De SHA-256 kwam overeen met de verwachte waarde. Vervolgens is de microfoonbron offline geopend, gepauzeerd en hervat. Na stoppen waren beide intervallen opgeslagen en was de tijdelijke audio verwijderd. De emulatormicrofoon leverde geen testspraak; een aparte opname met de Android-app-audiotoestemming transcribeerde Nederlandse voorbeeldspraak wel offline.
- Met wifi en mobiele data uit zijn de Android-microfoonbron en de toegestane app-audiobron afzonderlijk en tegelijk geopend. Bij pauzeren en hervatten bleven aparte WAV-sporen met de juiste bronlabels beschikbaar. De microfoon van de emulator leverde geen menselijke testspraak.
- Na een onderbroken sessie is Nederlandse voorbeeldspraak uit het bewaarde app-audiospoor hersteld. Een afzonderlijke Engelse opname van toegestane app-audio leverde het verwachte transcript met bronlabel op. Na normale afronding met **Audio bewaren** uit was de tijdelijke WAV verwijderd.
- Een nagebootste opslagfout tijdens het starten gaf de app-audiotoestemming vrij en stopte de Android-opnameservice. Bij een onderbroken sessie met onvolledige metadata toonde de sessielijst de duur uit de WAV; herstel transcribeerde het bewaarde fragment.
- In een versnelde herstelproef herkende Android alle vijf ingevoegde spraakmomenten op elk van twee synthetische WAV-sporen van 60 minuten, met het juiste bronlabel en de juiste tijdvakken. De verwerking duurde 134 seconden op de Android 16/x64-emulator.
- Een testconcept met grafiek is geopend en goedgekeurd vanuit het Android-afdrukvoorbeeld. Via de echte Android-mapkiezer is Word opgeslagen terwijl een bestaand PDF-bestand werd geweigerd. Na expliciet overschrijven is alleen PDF herhaald; de SHA-256 van Word bleef gelijk. Beide documenten zijn gecontroleerd op de tekst en de grafiek.
- Een tekstcorrectie bleef na herstart zichtbaar. Bewerken van een concept maakte export onbeschikbaar totdat het gewijzigde afdrukvoorbeeld en de bronwaarden opnieuw waren gecontroleerd.
- De Android-interface is met een lokale Postman-simulatie getest: browseroverdracht, PKCE en controle van een ondertekend identiteitstoken, invoeren van een testsleutel, modellen laden en alle drie documentworkflows via elk van beide betaalroutes. Vooraf bekijken van de tekst startte geen generatie. Een afgebroken stream leverde geen concept op en de herpoging gebruikte dezelfde route. Beide koppelingen bleven bewaard na herstart. Deze proef stuurde geen transcript naar OpenAI. Zie [OpenAI-koppeling](openai-integratie.md) voor de status van live toegang.

## Nog te verifiëren

- Microfoonspraak in beide talen op een fysiek ARM64-toestel, herkenbare bronnen tegelijk, en realtime gedrag tijdens een opname van 60 minuten.
- De ARM64-APK startte ook onder de ARM-vertaling van de x64-emulator. Die vertaling crashte tijdens de modelinstallatie, dus die proef geldt niet als verificatie van transcriptie op ARM64.
- Directe ChatGPT-aanmelding en generatie met een geschikt abonnement, en generatie met een eigen API-sleutel. Toelating voor distributie via het abonnement is nog niet vastgesteld.

## Extra transcriptiemodellen — 6 december 2026

- De Android 16/x64-emulator herkende offline Nederlandse en Engelse testspraak met Whisper Small, Whisper Large v3 en Parakeet v3. De proef controleerde eveneens bronlabels, tijdmarkeringen en dat al gelezen audio niet nogmaals werd verwerkt.
- In deze emulatorproef duurde de verwerking van één korte Engelse clip met het geladen model circa 68 seconden met Whisper Large v3 en 0,29 seconde met Parakeet v3. Dat is geen meting van realtime gedrag op een telefoon.
- De APK bevat arm64-v8a en x86_64. Op de x64-emulator herkende de geforceerde ARM64-uitvoering Engels met beide Whisper-modellen. De Parakeet-runtime kon niet onder die ARM-vertaling worden geladen; de app vangt die combinatie af. Parakeet op een fysiek ARM64-toestel moet nog worden geverifieerd.

## Android-updates — 20 december 2026

- De universele Release-APK voor `arm64-v8a` en `x86_64` is met drie tijdelijke sleutels ondertekend. `apksigner` verifieerde v3 voor API 29–36 en v3.2 voor API 37. `zipalign` bevestigde de 16 KiB-uitlijning van de APK. Het ondertekenscript weigerde een verkeerde versie, ontbrekende sleutels en een APK met een nagebootst keystorebestand.
- Op afzonderlijke emulators met Android 10, 16 en 17 kreeg de updater een lokaal nagebootste GitHub-release met een echte APK. Alleen het HTTP-transport van de proefversie was vervangen. Na bevestiging in het Android-installatievenster veranderde `0.4.1-rc.2` in `0.4.1`. Op alle drie bleven de eerste installatiedatum en het donkere thema behouden, kwam de SHA-256 van de geïnstalleerde APK overeen met die van het aangeboden bestand en las de nieuwe versie de openbare GitHub-releases.
- **Android 10:** een afwijkende ondertekening en geweigerde installatietoestemming blokkeerden installatie. In een tweede proef is tijdens de toestemmingsvraag één byte van de klaargezette APK gewijzigd. De app verwijderde het gewijzigde bestand na terugkeer uit de Android-instellingen. Na opnieuw downloaden lukte de installatie.
- **Android 16:** op een onbeperkte verbinding werd de update automatisch klaargezet. Na annuleren en herstarten werd de eerder gedownloade APK gecontroleerd en hergebruikt. Bij een datalimiet wachtte de app op **Update downloaden**. Onder geforceerde ARM64-vertaling lukten afwijzing van een verkeerde sleutel, downloaden en openen van de pakketinstaller. Android koos bij de installatie op deze x64-emulator weer `x86_64`. De ARM64-proef vervangt de controle op een fysieke telefoon niet.
- **Android 17:** de app weigerde een APK met een andere versienaam dan de release. Android accepteerde de hybride update en rapporteerde drie certificaten in de ondertekeningsgeschiedenis.
- **Terug naar stabiel:** met **Prereleases ontvangen** aan bood de proefversie `0.4.2-rc.1` de oudere `0.4.1` niet aan. Na uitschakelen verscheen **Terug naar stabiele versie 0.4.1**. Pas na **Update downloaden** werd de APK opgehaald. Op Android 10, 16 en 17 installeerde Android na bevestiging de oudere stabiele versie over de prerelease. De SHA-256, oorspronkelijke installatiedatum, sessies, modelkeuze, het thema en de uitgeschakelde kanaalkeuze zijn daarna gecontroleerd.
- `scripts/test-android-updates.cs` controleert onder meer versie- en kanaalkeuze, hervatten, de overgang naar een verbinding met datalimiet tijdens een download, controlesommen en blokkering tijdens opnemen en afronden.
- Voor een publieke update moeten beide versies met de vaste releasesleutels zijn ondertekend en moet de nieuwe APK bij de juiste GitHub Release staan. Deze lokale proeven gebruiken geen productiesleutels.

## Opnemen en teruglezen — 20 december 2026

De bijgewerkte interface is in licht en donker gecontroleerd op x64-emulators met Android 10, 16 en 17. De proef met de pakketinstaller is op alle drie herhaald. De geïnstalleerde APK kwam op elk apparaat overeen met hetzelfde ondertekende bestand. Eerdere sessies, de modelkeuze, het geïnstalleerde model en het gekozen thema bleven behouden.

- **Android 10, 360 dp:** in een leeg gebruikersprofiel is Whisper Small vanuit de app geïnstalleerd en de microfoon na toestemming geopend. In een bestaand profiel is de sessielijst met het schermtoetsenbord gefilterd op een deel van de titel, met en zonder resultaat. Zonder ingeschakelde bron bleef starten geblokkeerd. Ook na terugkeer uit de achtergrond, draaien van het scherm en vergroten van de tekst tot 130% bleven bronkeuze, hervatten en stoppen bereikbaar. De twee microfoonfragmenten bleven bij dezelfde sessie.
- **Android 16:** met microfoon, toegestane app-audio, Whisper Small, sprekeranalyse en **Audio bewaren** is de tekstgrootte tijdens opnemen op 115% gezet en tijdens de pauze op 100%. Na hervatten en stoppen vanuit **Instellingen** is de tekst tijdens het afronden op 130% en daarna op 100% gezet. Het proces bleef actief, de opnameservice stopte en Android gaf de mediaprojectie vrij. De opname verscheen pas na afronding in **Sessies**. Na herstart waren beide sporen van beide intervallen en het transcript met sprekerlabels beschikbaar.
- **Android 17:** een afzonderlijke mediaspeler leverde synthetische Engelse spraak. De app toonde geluidsniveau, tijd en bron. Tijdens teruglezen bleef de eerdere tekst in beeld; **Naar nieuwste tekst** sprong ook in liggende stand naar de laatste passage. Na stoppen vanuit de opname opende het transcript en was de tijdelijke audio verwijderd. In een bewaard transcript sprong **Volgende** naar beide treffers voor `budget`.
- **Updates tijdens opname:** de installatieknop van een al klaargezette APK, de kanaalkeuze en de handmatige updatecontrole bleven geblokkeerd tijdens de opname en de pauze, ook na hercreatie van het Android-scherm. Tijdens het afronden bleef de updatecontrole geblokkeerd. Na afloop was de bediening weer beschikbaar.

### Herstel en sprekeranalyse

Met `org.k2fsa.sherpa.onnx` 2.0.3 kon een kort, onbruikbaar spraakfragment het proces beëindigen bij zowel afronden als herstel. Met 2.0.4 is dezelfde opname uit de bewaarde audio hersteld, inclusief sprekerlabels. Ook na een crash bij het stoppen na een wijziging van de tekstgrootte is het transcript uit de bewaarde audio hersteld. De herhaalproef op Android 16 hierboven controleert beide problemen samen.

`scripts/test-speaker-diarization.cs` reproduceerde op Windows met 2.0.3 de procesbeëindiging bij een toon van 100 Hz met een onvolledig laatste analysevenster. Met 2.0.4 leverde die proef geen spreker op, werden vier fragmenten van twee stemmen onderscheiden en slaagde de afzonderlijke overlapproef. `scripts/test-transcript.cs` controleert de gedeelde volgorde van livepassages, gelijke tijdstippen en het bijwerken van sprekerlabels.

## Audio exporteren — 20 december 2026

Op Android 16/x64 is een lokaal ondertekende Release-build van `0.5.0` bijgewerkt naar `0.5.1`. De eerste installatiedatum en alle 14 bestanden van vijf testsessies bleven gelijk. De controles gebruikten synthetische WAV-bestanden.

- **Sessies → Audio exporteren:** een los microfoonfragment, het gekozen app-audiospoor en een herstelfragment zonder transcript zijn via de Android-bestandskiezer opgeslagen in Downloads. Elk bestand kwam byte voor byte overeen met het origineel.
- **Alle fragmenten (ZIP):** het archief bevatte exact de drie oorspronkelijke WAV-bestanden van twee bronnen en twee opname-intervallen. Een sessie zonder audio toonde geen exportknop.
- **Annuleren en fouten:** annuleren in de fragmentkeuze en bestandskiezer liet de sessie intact. Bij het afbreken van een kopie van 512 MiB kon de downloadservice van Android 16 het bestand nog indexeren tijdens het verwijderen. Na aanpassing van de volgorde bleef de service bij vier opeenvolgende annuleringen actief. Ook bij een leeg bronbestand bleef in Downloads geen gedeeltelijk bestand achter. Een bestaand bestand werd behouden. Export naar een nieuwe naam lukte daarna.
- **Weergave:** licht en donker, inclusief 360 dp breed met 130% tekstgrootte. `dotnet run --file scripts/test-audio-export.cs` controleert de bestandsinhoud, selectie, annulering en foutpaden.

## Lokale overdracht naar Windows — 22 december 2026

De proeven gebruikten een Android 16/x64-emulator, synthetische spraak en de Windows-app met een apart testprofiel. De Android-release-APK bevat `arm64-v8a` en `x86_64`. Zie [Van Android naar Windows](../README.md#van-android-naar-windows) voor de bediening.

- **Offline opnemen:** in vliegtuigstand zonder actief netwerk herkende Parakeet de spraak van een lokale testspeler als **App-audio**. Na stoppen stonden het transcript en de gekozen audio op de telefoon. Met automatisch versturen ingeschakeld verscheen **Wacht op pc**. Zodra wifi terug was, leverde Android het transcript op de achtergrond af. Windows behield bron en tijdmarkering en ontving geen WAV. Na handmatig versturen met audio stond er een tweede sessie met het oorspronkelijke audiospoor.
- **Koppelen en openen:** met alle netwerktoegang voor de app geblokkeerd transcribeerde Android een bewaard spraakfragment met het geïnstalleerde Parakeet-model. Daarna is de netwerkblokkade opgeheven en alleen wifi aangezet, met onbereikbare privé-DNS. Android kon geen externe hostnamen opzoeken en markeerde de verbinding als ongevalideerd. Koppelen via de QR-afbeelding van Windows en versturen met audio lukten. **Koppelingen → Sessie openen** opende het juiste oudere transcript. Revisie en SHA-256 van de WAV kwamen overeen. Ook opnieuw transcriberen op Windows met Parakeet lukte.
- **Wachtrij:** twee geselecteerde transcripties bleven bewaard terwijl de pc-app gesloten was. Na herstart van de Windows-app leverde de Android-achtergrondtaak beide zonder audio af. Na een geforceerde stop van de Android-app bleef de selectie beschikbaar en werd deze bij het openen verstuurd. Bij wijziging van **Transcript en audio** naar **Alleen transcript** terwijl wifi uit stond, ontving Windows alleen de laatste keuze. Herhaling liet de bestaande sessie intact.
- **Annuleren en ontkoppelen:** wissen van de wachtrij liet alle telefoonsessies intact. Verwijderen van de audio bij een wachtende opdracht met audio en verwijderen van een wachtende sessie trokken elk de bijbehorende opdracht in. Windows sloot de ontvangstpoort na ontkoppelen. Op Android verschenen de koppelopties weer.
- **Bestand:** een `.transcrai` uit de Android-bestandskiezer is geïmporteerd met de Windows-importcode. Na selectie van het bestand in de Windows-app verscheen **Al ontvangen** en opende **Sessie openen** de juiste versie. Een apart testtranscript behield correctie, sprekerlabel en tijdmarkering.
- **Regressietest:** `dotnet run --file scripts/test-local-transfer.cs` controleert onder meer echte lokale TLS-verbindingen, eenmalige en verlopen QR-codes, certificaatcontrole, intrekken van toegang, mislukte opslag, gewijzigde opdrachten, afgebroken bestanden en behoud van pc-bewerkingen.

**Nog te verifiëren:** live scannen met een fysieke ARM64-telefoon, de lokale-netwerktoestemming op Android 17 en een fysieke router zonder internetverbinding, inclusief terugvinden van de pc na een adreswijziging. Op de emulator zijn de cameratoestemming, het openen en annuleren van de scanner en het uitlezen van een QR-afbeelding gecontroleerd.
