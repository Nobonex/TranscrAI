# <img src="src/TranscrAI/Resources/AppIcon/appicon.svg" width="36" alt=""> TranscrAI

[![Latest stable release](https://img.shields.io/github/v/release/Nobonex/TranscrAI)](https://github.com/Nobonex/TranscrAI/releases/latest)
[![Windows and Android builds](https://github.com/Nobonex/TranscrAI/actions/workflows/build.yml/badge.svg)](https://github.com/Nobonex/TranscrAI/actions/workflows/build.yml)

**Transcribe conversations offline on Windows 11 and Android.** Download a speech model once and record in English or Dutch without an account.

On Windows, take notes alongside the live transcript and mark decisions with timestamps. Later, ask a question across several meetings and open the passages cited in the answer.

[**Download the latest release**](https://github.com/Nobonex/TranscrAI/releases/latest) · [First recording](#your-first-recording) · [User guide](docs/user-guide.md) · [Build from source](docs/development.md)

![TranscrAI on Windows showing an English transcript and a timestamped note side by side](docs/screenshots/windows-recording.png)

The interface is currently in Dutch. The English guides include the Dutch button names so you can find them in the app.

## Download

| Platform | Stable downloads | Installation |
| --- | --- | --- |
| Windows 11 · x64 | [Setup.exe](https://github.com/Nobonex/TranscrAI/releases/latest/download/TranscrAI-win-Setup.exe) · [MSI](https://github.com/Nobonex/TranscrAI/releases/latest/download/TranscrAI-win.msi) · [Portable ZIP](https://github.com/Nobonex/TranscrAI/releases/latest/download/TranscrAI-win-Portable.zip) | Run an installer or extract the entire ZIP and open `TranscrAI.exe`. |
| Android 10+ · ARM64 and x64 | [Android APK](https://github.com/Nobonex/TranscrAI/releases/latest/download/TranscrAI-android-arm64-x64.apk) | Open the APK and allow installation from your browser or file manager if prompted. |

See [installation and updates](docs/installation.md) for setup, troubleshooting and switching between stable and preview releases.

## Your first recording

1. **Download a model.** Use the setup wizard on Windows or **Instellingen** (Settings) on Android. Whisper Small is a 190 MB download on both platforms. Choose **Engels** for English or **Nederlands** for Dutch.
2. **Record.** Open **Nieuwe opname** (New recording) and select your audio sources. Enable **Audio bewaren** (Keep audio) if you want to listen back or transcribe again. Choose **Opname starten** (Start recording).
3. **Review.** Choose **Stoppen** (Stop), then **Transcript openen** (Open transcript). Check names and numbers, correct the text and find the recording again under **Sessies** (Sessions).

## Features by platform

| Feature | Windows | Android |
| --- | --- | --- |
| Recording sources | Microphone and system audio | Microphone and [permitted app audio](docs/user-guide.md#android-audio) |
| Local speech recognition | Whisper, Parakeet, [Voxtral (preview)](docs/models.md#voxtral-on-windows) | Whisper, Parakeet |
| Live transcripts, timestamps and optional speaker labels | Yes | Yes |
| [Meeting minutes, reports and summaries](docs/user-guide.md#create-a-document) with Word and PDF export | Requires OpenAI | Requires OpenAI |
| [Automatic Teams recording](docs/user-guide.md#automatic-teams-recording) | Desktop app | — |
| Project notes, dictation and Mermaid diagrams | Yes | — |
| Local chat, grammar correction and personal dictionary | Yes | — |
| Project access for AI assistants via MCP | Yes | — |

## What stays on your device?

**Local processing.** Speech recognition and speaker analysis run on your device. Windows also runs chat, search and grammar correction locally. With **Audio bewaren** off, TranscrAI removes temporary audio after it successfully transcribes and saves the session.

**Optional sharing.** Generating a document sends the displayed transcript text to OpenAI when you select **Concept genereren** (Generate draft). On Windows, projects are private by default. An AI assistant connected through the Model Context Protocol (MCP) can forward shared content to its own provider.

Read [privacy and data storage](docs/privacy.md) before recording others or connecting an assistant.

## Documentation

- [User guide](docs/user-guide.md) — recordings, notes, dictation, Teams, chat and document export.
- [Local models](docs/models.md) — download sizes, language options and hardware considerations.
- [Connect an AI assistant](docs/user-guide.md#connect-an-ai-assistant) — share selected projects and set permissions. [MCP reference (Dutch)](docs/mcp.md).
- [Model sources and licenses](src/TranscrAI/Resources/Raw/LocalSpeech-Notices.txt).

## Development

TranscrAI uses .NET 11 MAUI and CommunityToolkit.Mvvm. The Windows note editor uses WebView2. Start with the [build instructions](docs/development.md), including the Git checks and required workloads.

[Testing](docs/testing.md) · [Release process](docs/releases.md) · [Scope and validation (Dutch)](docs/mvp.md) · [Android validation (Dutch)](docs/android-acceptatie.md)
