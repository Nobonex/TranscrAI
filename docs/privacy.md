# Privacy and data storage

## Recording and transcription

TranscrAI records audio and transcribes it on your device. After the [model download](models.md), transcription and optional speaker analysis work offline. Speaker numbers are estimates within a recording. The app does not keep voice profiles.

Tell participants about recording in advance and obtain consent where required. On Windows, system audio includes other apps using the selected output.

> **Teams:** Muting yourself in Teams does not mute the microphone in TranscrAI. Teams does not notify participants about this local recording. [Automatic recording](user-guide.md#automatic-teams-recording) is off by default.

## What is saved

- **Recordings:** Turn on **Audio bewaren** to keep audio for playback or re-transcription. With this setting off, TranscrAI deletes temporary audio after successful transcription and storage. If transcription fails or produces no text, the audio remains available in **Sessies** for recovery or deletion.
- **Notes on Windows:** `notities.json` in the session folder holds the page content. Edited pages also retain Markdown and formatting. `notitieprojecten.json` in app data holds the project hierarchy, recording links and MCP permissions. Existing plain-text notes remain readable.
- **Session deletion:** Re-transcribing or deleting audio preserves notes. Deleting a whole session also removes its associated notes. Deleting only a note leaves its recording intact.
- **Dictation on Windows:** The app removes temporary dictation audio after processing. A standalone dictation creates no session or note. Its text stays in memory until you clear it, start another dictation or exit. Clearing it in TranscrAI leaves the Windows clipboard unchanged.
- **Personal dictionary:** Windows stores your terms in `woordenboek.json` in app data. Adding a spelling does not train the speech model.
- **Exports:** Files saved outside the app, including Android audio exports, are separate copies. Uninstalling the Android app deletes local app data.

## Local search and MCP

Windows chat and grammar correction run locally. Global chat can use saved private projects, unassigned notes and recordings. The optional local knowledge index covers these sources too. Treat `knowledge.db` in app data as sensitive: it contains vectors and a word index and has no separate encryption. Removing it and the E5 model preserves the originals.

The Windows MCP server communicates with local clients over standard input and output. Projects start private. Sharing a project makes its saved pages and linked transcripts available to **all local MCP clients running under your Windows account**. A recording and its note have separate project assignments. Transcripts are always read-only.

The server checks permissions on every request, including searches. It excludes unassigned notes, unlinked recordings, audio, draft documents, accounts and arbitrary files. A client may send retrieved text to an external model provider. Changing a project back to **Privé** blocks future access. The client may retain content it already received.

See [connect an AI assistant](user-guide.md#connect-an-ai-assistant) and the [MCP permissions reference (Dutch)](mcp.md#rechten).

## Online features

Model downloads and app update checks require network access. Generating meeting minutes, reports or summaries uses OpenAI. Review the displayed transcript text before selecting **Concept genereren** (Generate draft). That action sends the text to OpenAI using the selected account or API billing route. Previewing the text alone does not start generation.

See [creating a document](user-guide.md#create-a-document) for the available workflows and verification status.
