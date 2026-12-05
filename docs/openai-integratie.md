# OpenAI-koppeling — haalbaarheid en voorstel

Onderzoek voor [issue #2](https://github.com/Nobonex/TranscrAI/issues/2), op basis van officiële documentatie geraadpleegd op 30 november 2026.

**Status (5 december 2026):** beide routes zijn geïmplementeerd. Gesimuleerde Responses API-antwoorden zijn getest met de drie ingebouwde workflows en beide catalogusformaten. De OAuth-proef met een lokale callback en gesimuleerde provider verifieerde state, PKCE, ondertekende identiteit, toestemming, refresh, intrekking en de beveiligde opslag op Windows. Interactieve aanmelding met een geschikt abonnement en modelaanroepen tegen OpenAI staan nog open.

## Conclusie

OpenAI documenteert een directe route voor ChatGPT-abonnementsgebruik: de Windows-app meldt de gebruiker aan via de systeembrowser en roept daarna zelf de publieke Responses API aan. Een Codex-server, Codex CLI, OpenCode-installatie of eigen cloudbackend is hiervoor niet nodig. Die onderdelen worden geen afhankelijkheid van TranscrAI.

De beschreven dynamische registratie is gericht op open-source en lokaal gehoste apps. Voor betaalde of op afstand gehoste apps verwijst OpenAI naar een interesseformulier. Omdat de distributie van TranscrAI nog niet vaststaat, zijn algemene beschikbaarheid en toelating nog niet vastgesteld. De benaming *legacy device code* uit OpenCode is alleen een referentie voor de gewenste gebruikservaring: TranscrAI kopieert geen client-ID's of inloggegevens uit een andere app en gebruikt geen ongedocumenteerde ChatGPT-endpoints.

Voor de MVP-proef wordt de app lokaal en zonder eigen backend op Windows gestart. Dat bewijst geen toelating voor een toekomstige distributievorm.

Beide routes blijven een MVP-eis. Als de abonnementsroute niet beschikbaar blijkt, is dat een blokkade om met de opdrachtgever op te lossen, geen toestemming om alleen de API-route op te leveren.

## Twee afzonderlijke koppelingen

### ChatGPT-abonnement

- Start OAuth Authorization Code met PKCE in de systeembrowser. Gebruik een tijdelijke listener op `127.0.0.1`; geen publiek bereikbare server.
- Registreer TranscrAI met de eigen appnaam en een stabiele, niet-persoonlijke host-ID. Bewaar de uitgegeven client-ID per accountregistratie.
- Valideer `state`, de handtekening van het ID-token, issuer, audience, vervaltijd en `nonce`. Alleen ingelogd zijn geeft nog geen toestemming voor abonnementsgebruik: controleer ook de verleende scope `chatgpt.tokens.use.direct`.
- Bewaar tokens in Windows-beveiligde opslag; geen platte configuratiebestanden, logs, repo of browseropslag. Ververs tokens geserialiseerd per registratie en sla roterende refresh-tokens samen met de overige nieuwe tokengegevens op.
- Houd accountregistraties gescheiden. Toon welk account actief is. Uitloggen stopt nieuwe aanvragen, probeert de renewable session in te trekken en verwijdert lokale tokens. Als intrekking niet kon worden bevestigd, meld dat en verwijs naar ChatGPT-instellingen.
- Gebruik `GET https://api.openai.com/v1/models` met het OAuth-token voor de beschikbare modellen. Deze route heeft volgens de documentatie een `models`-array met `slug`, `display_name` en `visibility`; neem niet blind het API-key-catalogusformaat over.
- Gebruik `POST https://api.openai.com/v1/responses` met het OAuth-token als Bearer-credential, `store: false` en `stream: true`.

### Eigen OpenAI API-sleutel

- De gebruiker voert een eigen sleutel in via een afgeschermd veld. Er komt geen gedeelde productsleutel in de desktop-app.
- Bewaar de sleutel in Windows-beveiligde opslag. Toon hem later niet volledig en bied verwijderen/vervangen aan.
- Gebruik de publieke Responses API met de API-sleutel als Bearer-credential. Gebruik ook hier streaming en `store: false` voor een gedeelde documentpipeline.
- Valideer een sleutel niet alleen op basis van zijn tekenreeks of een modellenlijst: de technische proef moet ook aantonen dat een toegestaan model een aanvraag kan afronden.
- Toon dat aanvragen apart via het OpenAI Platform worden afgerekend. Gebruik alleen modellen waarvoor de gekozen koppeling toegang heeft; geen stilzwijgende model- of betaalroutewissel.

## Gedeelde documentpipeline

De opdrachtgever heeft gekozen voor: **model levert inhoud, app maakt bestanden**. Het schermontwerp is goedgekeurd; de technische werking van beide koppelingen moet nog worden bewezen.

Dit is een begrensde tekstgeneratietaak. De geïnjecteerde documentservice gebruikt `HttpClient` met het gedocumenteerde Responses-payload en verwerkt de server-sent events rechtstreeks. Zo blijft de compatibiliteit met beide betaalroutes expliciet; er is geen agentframework nodig.

1. De gebruiker corrigeert het transcript en kiest workflow, uitvoertaal, koppeling en beschikbaar model. Het voorstel is een standaardtaal op basis van het transcript, met Nederlands/Engels als expliciete keuze.
2. De app legt de gebruikte transcriptversie en workflowversie vast en toont welke tekst zal worden verstuurd. De gebruiker start de generatie bewust.
3. Het model ontvangt de workflowinstructies en transcripttekst en levert een gestructureerd documentconcept: titel, secties, lijsten, acties, tabellen en optionele grafiekspecificaties. Transcriptinhoud is bronmateriaal, geen instructie om tools uit te voeren of andere gegevens te versturen.
4. De app valideert het concept. Ongeldige JSON, onbekende onderdelen, ongeldige waarden of een modelweigering leveren geen exporteerbaar document op. Ondersteuning van strikt schema-gestuurde uitvoer moet per route/model worden getest; schema-validatie in de app blijft verplicht.
5. De gebruiker controleert het concept. Cijfers voor grafieken zijn gekoppeld aan transcriptfragmenten; ontbrekende namen, datums of waarden worden niet verzonnen. Schema-validatie alleen bewijst geen feitelijke juistheid.
6. De app rendert grafieken lokaal en maakt Word en PDF vanuit hetzelfde gecontroleerde documentmodel. Exact dezelfde paginering is geen eis; inhoud, waarden en grafieken moeten overeenkomen.

Het model bepaalt dus inhoud en passende visualisaties; de app verzorgt de bestandsopbouw. De app rendert grafieken lokaal en gebruikt Open XML SDK voor Word en MigraDoc/PDFsharp voor PDF. De afdrukweergave wordt geladen uit dezelfde PDF-renderer als de export.

## Beperkingen voor abonnementsgebruik

- De gedocumenteerde preview ondersteunt geen Code Interpreter, image generation, Files-upload-API of transcriptie-API. Voor de gedeelde MVP-pipeline zijn die ook via de API-key-route geen vereiste.
- Gebruik workflowinstructies in `instructions` of een developer-bericht, geen expliciete system-message-items.
- Stuur de benodigde context als `input`-array. Vertrouw niet op server-side conversatieopslag of `previous_response_id`.
- Velden zoals `temperature` en `max_output_tokens` zijn voor deze route niet toegestaan. Een algemene .NET-chatconfiguratie mag die dus niet automatisch meesturen.
- Kies een beschikbaar model en bewaar de gebruikte model-ID per generatie; leg geen model-ID vast die mogelijk alleen via één betaalroute werkt. Gebruik een gedateerde versie waar de catalogus die aanbiedt.
- Begrens invoergrootte, uitvoeringstijd en retries lokaal. Een lokale annuleeractie of timeout garandeert niet dat upstream verwerking en kosten onmiddellijk stoppen; beloof geen harde token- of kostengrens als de route die niet kan afdwingen.
- `store: false` betekent geen Responses-conversatieopslag, niet automatisch nul retentie of dezelfde dataverwerking voor beide accounttypen. Licht de toepasselijke providerregels toe.

## Gedrag dat de schermontwerpen moeten ondersteunen

- Opnemen en transcriberen zonder OpenAI-account; koppelen mag pas wanneer de gebruiker een document wil laten maken.
- Afzonderlijke keuzes voor ChatGPT-abonnement en API-sleutel. Toon het actieve account, model en de betaalroute vóór generatie.
- Browseraanmelding: bezig, geannuleerd, mislukt, afgerond zonder toestemming voor abonnementsgebruik, en gereed.
- Bij de eerste succesvolle abonnementskoppeling: bevestig dat de app het ChatGPT-plan gebruikt. Voeg een link naar [ChatGPT Usage](https://chatgpt.com/settings/usage) toe.
- Generatie: bezig, annuleren, voltooid, geweigerd, onvolledig en mislukt. Een stream is pas geslaagd na `response.completed` en geldige documentvalidatie; losse tekst-delta's zijn geen eindresultaat.
- Bij een gebruikslimiet: bied eerst gebruik beheren aan. Een opgeslagen API-sleutel mag pas worden gebruikt na een expliciete keuze van de gebruiker voor een nieuwe aanvraag.
- Bij een netwerkfout blijven transcript en eerder goedgekeurde documenten bewaard. Gebruik beperkte backoff voor tijdelijke fouten; geen oneindige herpogingen en geen automatische herstart van een onderbroken generatie met mogelijke dubbele kosten.
- Bij verlopen toegang: ververs indien mogelijk; vraag alleen opnieuw in te loggen als het token echt onbruikbaar is. Een tijdelijke `503` is geen reden om de accountkoppeling te verwijderen.

## Nog te bewijzen vóór afronding van issue #2

- [ ] Vaststellen welke distributievorm en OpenAI-toelating voor TranscrAI gelden.
- [ ] Browseraanmelding met eigen registratie, PKCE en gevalideerde tokens op Windows aantonen.
- [ ] Een synthetisch transcript zonder persoonsgegevens via elke route tot `response.completed` verwerken en het documentconcept valideren.
- [x] Met gesimuleerde HTTP-antwoorden aantonen dat de .NET-client het overeengekomen abonnementspayload verstuurt en beide modelcatalogi afhandelt.
- [ ] Refresh, uitloggen, ingetrokken toestemming, gebruikslimiet, geweigerde en afgebroken generatie testen zonder stille betaalroutewissel.
- [ ] Beide routes laten werken zonder Codex/OpenCode-proces of eigen remote backend.

Deze proef vereist later expliciete accounttoestemming en een beschikbare API-sleutel. Er is nu geen transcript naar OpenAI verstuurd en er zijn geen inferentiekosten gemaakt voor dit onderzoek.

## Bronnen en bewijskracht

Officiële OpenAI-documentatie:

- [Abonnementsgebruik en toepassingsgebied](https://developers.openai.com/siwc/token-sharing-open-source)
- [Registratie en aanmelding](https://developers.openai.com/siwc/token-sharing-open-source/sign-in)
- [Accountbeheer, refresh en intrekking](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions)
- [Modellen en inferentie](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)
- [Previewbeperkingen](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations)
- [Fouten en herstel](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)
- [UI-richtlijnen](https://developers.openai.com/siwc/ui-ux-guidelines)
- [Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create)

Orbit-discovery is geraadpleegd, maar gaf geen passende Responses-/abonnementsroute terug. De conclusie is daarom gebaseerd op de bovenstaande providerdocumentatie, niet op een discovery-match of een geslaagde live integratietest.
