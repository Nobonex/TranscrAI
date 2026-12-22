# TranscrAI user guide

[Install](installation.md) · [Models](models.md) · [Privacy](privacy.md) · [Downloads](../README.md#download)

The interface uses Dutch labels. This guide pairs them with English descriptions. Recording, reviewing transcripts and creating documents work on both platforms. The [Windows workspace](#windows-workspace) also includes notes, dictation, local chat and project sharing.

## Record a conversation

1. Open **Nieuwe opname** (New recording). On Android, start from **Sessies** (Sessions). Enter a title and select the language, [speech model](models.md) and sources. Choose **Audio bewaren** (Keep audio) if you want to listen back or try a different model later.
2. Check levels and choose **Opname starten** (Start recording). The provisional transcript shows a timestamp and source for each passage. Scroll back to pause automatic scrolling. **Naar nieuwste tekst** returns to the latest passage.
3. Use **Pauzeren → Bronnen kiezen** (Pause → Choose sources) to change devices or sources within the same session.
4. Choose **Stoppen** (Stop). While the transcript is being finalized, return to the recording to skip optional speaker analysis or, on Windows, grammar correction. Choose **Transcript openen** (Open transcript) when ready.

### Windows audio

Use the microphone, system audio or both. **Geluid testen** shows input levels and stops when recording begins. Select the model name at the bottom of the setup screen to change or download a model.

For online meetings, use headphones and choose **Online gesprek**. This selects the default Windows communications devices. Check that the meeting app uses the same devices. The microphone and system audio stay on separate tracks.

Use the sidebar to pause or stop from other screens. During automatic Teams recording the source picker shows the meeting devices and preserves your manual recording preferences.

### Android audio

The microphone is on by default. **App-audio** requires additional permission and only captures media from apps that allow it. Android does not grant general access to system audio or phone calls.

A foreground service keeps recording when you switch apps. You can pause, resume or stop from **Sessies** and **Instellingen** (Settings).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="screenshots/android-recording-dark.png">
  <img src="screenshots/android-recording-light.png" width="270" alt="Android recording with an audio level meter and timestamped English transcript">
</picture>

To save a copy of the original audio, open **Sessies**, select the recording and choose **Audio exporteren**. Use the Android file picker to select a destination. A single fragment produces a WAV file. With multiple sources or pauses, choose one WAV or all fragments in a ZIP. Recovery audio can also be exported. The original session, transcript and edits stay in place.

## Review a transcript

Find the recording in **Sessies**. On Windows the newest recording opens beside the list. Search by title, date, status, project or transcript text. **Project koppelen** links a recording to a new or existing project. Select the project name to change or remove the link.

Edit the text and leave the transcript to save corrections. If transcription failed or produced no text, open the session to recover or delete the audio.

**Re-transcribe:** With saved audio, select the language and model and choose **Opnieuw transcriberen**. Confirming replaces the transcript **including manual corrections**. Existing documents and notes remain available.

**Overlapping speech:** With [speaker analysis](models.md#speech-detection-and-speaker-labels), **meerdere sprekers** means a passage may contain several voices. Simultaneous text on separate tracks is marked **overlap**. Speech on a single track can be lost when people talk over each other. When a new voice is distinct, TranscrAI may retry from that point. Search for **overlap** and review the suggestions. Only additions you accept with **Toevoegen** go into a document.

## Create a document

1. Open **Documenten** in the transcript. Choose meeting minutes for decisions and open questions, a report for positions and agreements by topic, or a summary with a separate action list.
2. Choose a ChatGPT subscription or your own OpenAI API key. Model and account support determine whether you can adjust the reasoning level. The default lets OpenAI choose.
3. Review the displayed transcript. **Concept genereren** (Generate draft) sends this text to OpenAI. Local chat is a separate feature.
4. Review the draft, especially who owns each action and when it is due. The app checks whether details appear in the cited passage. Verify that they belong to the right action.
5. Scroll through the print preview or select a page. **Pagina passend** fits a page; **Paginabreedte** fits its width. Export to Word, PDF or both. Android uses its system file picker. If only one format fails, only that format remains selected for retry.

Both routes have been tested with simulated responses. Live OpenAI access and eligibility for subscription-based distribution still need verification. See the [integration notes (Dutch)](openai-integratie.md) and [Android validation (Dutch)](android-acceptatie.md#nog-te-verifiëren).

## Windows workspace

[Notes](#notes-and-projects) · [Dictation](#dictation) · [Corrections](#dictionary-and-grammar) · [Chat](#ask-questions-locally) · [MCP](#connect-an-ai-assistant) · [Teams](#automatic-teams-recording)

### Notes and projects

Open **Notities → Nieuw project**. Use the plus beside a project to create a page, or the plus beside a page to add a subpage. Search covers projects, titles and note text. Collapse branches or hide the project column from the title bar.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="screenshots/windows-notes-dark.png">
  <img src="screenshots/windows-notes-light.png" alt="A Windows project page with nested notes, a Mermaid flowchart and a task list">
</picture>

- **Write:** Choose **Nieuwe notitie** or `Ctrl+N` for a standalone note. An empty title defaults to the first line. A new draft is saved once you add content or assign it a position. Changes save automatically; `Ctrl+S` saves immediately.
- **Format:** Edit headings, lists, tasks and links directly. **Meer opmaak** includes tables and code blocks. Use `Ctrl+B` for bold, `Ctrl+I` for italics and `Ctrl+K` for links. Use `Ctrl`+click to open a web address.
- **Draw:** Choose **Mermaid-diagram invoegen**, type `` ```mermaid `` on its own line and press `Enter`, or paste a [Mermaid code block](mcp.md#diagrammen). Choose **Bron bewerken** to edit the source with a live preview. Finish with **Gereed** or `Ctrl+Enter`. Click a wide diagram to zoom.
- **Move:** Drag a page title to a project, another page or **Losse notities** (Loose notes). A highlighted row makes it a child. A line above or below places it at the same level. Subpages move with it. You can also use **Paginaopties → Verplaatsen**.
- **Delete:** Direct children of a deleted page or project move to **Losse notities** with their own subpages intact. Deleting a note preserves the recording. Deleting a session removes its associated notes.
- **Take meeting notes:** During recording, choose **Mijn notities** or, when space permits, **Naast elkaar** for the [side-by-side view](screenshots/windows-recording.png). **Tijd invoegen** inserts the current timestamp. You can write during pauses. Afterward use **Openen in Notities** and **Opname openen** to move between the note and recording.

### Dictation

Choose **Dicteren** in a note or saved recording to insert text at the cursor. **Dictaat stoppen** processes the last words and removes temporary audio. The microphone is reserved during active or paused recordings. Automatic Teams recording waits for dictation to finish.

To dictate for another app, use the floating button that appears after setup. It stays above other windows when TranscrAI is minimized. Drag it to reposition it. Its position is saved. Toggle it under **Instellingen → Zwevend menu**.

1. Place the cursor in the destination app. Hover over or click the button. Within TranscrAI, `Ctrl+Shift+D` opens the menu.
2. Choose **Luisteren** (Listen) to activate the microphone. This uses the microphone from **Nieuwe opname** and the language and model from **Modellen**. System audio is excluded. Listening is unavailable during recording, paused recording or note dictation.
3. Choose **Stoppen** to finish processing and review the text, then **Kopiëren**. Alternatively choose **Stoppen en kopiëren** while listening. Paste with `Ctrl+V`.

Collapsing the menu keeps listening active. **Dictaat annuleren** discards the text. After stopping, use **Laatste dictaat** to return to the last result, including after a failed copy. Copy or clear it before starting over. See [what is saved](privacy.md#what-is-saved).

Use the arrow keys and `Enter` to choose an action. After stopping, `Ctrl+C` copies from the focused dictation window. `Esc` collapses it. Use `Home`, `End`, `Page Up` and `Page Down` to review longer text.

### Dictionary and grammar

In **Woordenboek** (Dictionary), add, search, edit or remove words, names and short phrases. Enter the desired spelling under **Juiste schrijfwijze**, for example `TranscrAI`, and an optional recognized variant under **Herkend als**, such as `trans kraai`. Use one row per variant and one spelling per recognized form.

Select a misrecognized word in a transcript and choose **Woord toevoegen**. **Ook deze selectie vervangen** corrects just that occurrence. Existing recordings and other passages remain unchanged. Review or restore the original passage with **Origineel**.

On future recordings and re-transcription, the models use case-insensitive whole-word and phrase matching. Longer matches take priority. Whisper also uses up to twelve recent spellings as hints. The list does not automatically infer new variants.

For grammar checks, choose **Grammatica** in a transcript. Automatic checks are off by default. Enable **Modellen → Chat en grammatica → Grammatica corrigeren na opname** to run the local Qwen model after the transcript is saved. You can skip the check or cancel a manual check without changing the text.

The model checks verb forms, capitalization and punctuation while retaining speakers and timestamps. TranscrAI skips ambiguous results, altered amounts, dictionary conflicts and long or multiline passages. Review the meaning and use **Origineel** to undo a change.

### Ask questions locally

Enable **Chat over notities en opnames** in setup or **Modellen** and choose a [Qwen model](models.md#chat-grammar-and-search-on-windows). Type a question or pick an example and select **Versturen**.

- **Chat** in the sidebar searches saved notes and transcripts, including private and unassigned sources. Use **Alle bronnen** to limit the scope to notes, recordings or one project. An active recording and its notes become available after it ends. Open a source to inspect it and return via **Chat**. Changing scope starts a new conversation.
- **Chat over opname** answers from the current transcript only. Select a timestamp to jump to the cited passage. Return via **Chat over opname**. Editing the transcript or leaving the session clears this history.

Follow-up questions include up to three recent exchanges. **Chat wissen** clears the current conversation. For long sources, the app selects passages using question terms, previous sources and coverage across documents or timestamps. Chat indicates when it uses a selection. Check the cited passages for correct interpretation.

### Connect an AI assistant

1. Put pages in a project. Link a recording separately via **Sessies → Project koppelen**.
2. Under **Koppelingen → MCP**, change the project from **Privé** (Private) to **Alleen lezen** (Read only) or **Lezen en bewerken** (Read and edit). Editing applies only to notes. [Check who gets access](privacy.md#local-search-and-mcp).
3. Choose **MCP-configuratie kopiëren** and select the format for your local client. Merge the entry into its settings. For clients with separate fields, use the full path to `TranscrAI.exe` and the single argument `--mcp`.
4. Ask the client to call `list_projects` and verify the shared projects. Use **Vernieuwen** in the project column to reload changes.

Optional [semantic search](models.md#chat-grammar-and-search-on-windows) lets clients use `search_knowledge` and `get_context` within shared projects. See the [MCP configuration, tools and examples (Dutch)](mcp.md).

### Automatic Teams recording

> **Before recording:** Inform participants and obtain consent where required. Teams does not notify them. TranscrAI captures your microphone even when you are muted in Teams, and system audio may include other apps.

This feature is off by default. It requires the Windows Teams desktop app and an open or minimized TranscrAI window.

1. Install a speech model and check that Teams uses the default Windows communication devices for both microphone and speaker.
2. Enable **Instellingen → Teams-gesprekken automatisch opnemen**. The setting is saved on this device. Check detection status on the same screen.
3. Join the meeting and look for **Teams-opname loopt** on the recording screen or in the sidebar and title bar. Start manually if detection fails.

TranscrAI uses Windows UI Automation to find an enabled hang-up button in `ms-teams` windows. The [former local Teams API was retired](https://mc.merill.net/message/MC1266901). TranscrAI does not control Teams or read chat. Browser calls and inaccessible or changed toolbars may prevent detection.

Three missed checks (about 3–5 seconds), exiting Teams or disabling the option ends automatic recording. Pause or stop early in the sidebar. After a manual stop, detection waits for the next call. Existing manual recordings continue independently. Find the transcript in **Sessies**. Temporary audio is removed after successful processing and storage.

### Minimize to the system tray

Enable **Instellingen → Bij sluiten minimaliseren naar het systeemvak** to hide the window with **×**. Recording and dictation continue, and the floating menu stays available if enabled. This setting is off by default.

Click the tray icon to restore the window. Check the hidden icons if needed. Right-click and choose **Afsluiten** to exit and install pending updates.
