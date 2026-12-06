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
