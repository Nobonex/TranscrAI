# Testing TranscrAI

Use the [.NET 11 development environment](development.md). Run these file-based checks from the repository root. Choose the group that covers your change. Some integration checks require local models, a built app or an interactive desktop.

## Setup and updates

```powershell
dotnet run --file scripts/test-setup.cs
dotnet run --file scripts/test-model-advice.cs
dotnet run --file scripts/test-windows-updates.cs
dotnet run --file scripts/test-android-updates.cs
dotnet run --file scripts/test-audio-export.cs
```

See [release checks](releases.md#continuous-integration) for Android packaging and signing.

## Notes, dictation and MCP

```powershell
dotnet run --file scripts/test-quick-dictation.cs
dotnet run --file scripts/test-notes.cs
dotnet run --file scripts/test-notebooks.cs
dotnet run --file scripts/test-notebook-mcp.cs
dotnet run --file scripts/test-knowledge.cs
```

For the Dutch semantic search check with a real model, append `-- "<folder-containing-model.onnx-and-tokenizer.json>"` to the last command. See the [MCP reference (Dutch)](mcp.md#werking-en-tests).

After a Windows build, run the editor checks with Chrome or Edge. Set `CHROME_PATH` to select another Chromium browser.

```powershell
npm test --prefix src/NoteEditor
```

## Transcripts, local chat and documents

```powershell
dotnet run --file scripts/test-dictionary.cs
dotnet run --file scripts/test-grammar.cs
dotnet run --file scripts/test-recording-chat.cs
dotnet run --file scripts/test-transcript.cs
dotnet run --file scripts/test-workflows.cs
dotnet run --file scripts/test-document-preview.cs
```

Append `-- "<path-to-model.gguf>"` to the grammar or recording chat command to include a local Qwen model. The chat check uses a fictional conversation.

### Voxtral

Build the Windows app and supply the Voxtral GGUF file and the `dev` directory from [FLEURS nl_nl](https://huggingface.co/datasets/google/fleurs/tree/main/data/nl_nl/audio). The directory must contain `15285589950436800967.wav` and `165998319534607478.wav`.

```powershell
dotnet run --file scripts/test-voxtral.cs -- "<windows-build-folder>" "<voxtral-model.gguf>" "<dev-folder>"
```

The check installs and removes the model in a temporary directory. To compare models, append a `Models` directory containing Parakeet and Whisper large-v3, followed by one or more WAV files of up to 16 seconds each.

## Teams on Windows

Run the first check without Teams. Run the second on an interactive Windows desktop to check button detection.

```powershell
dotnet run --file scripts/test-teams.cs
powershell -NoProfile -STA -File scripts/test-teams-window.ps1
```

With participants' permission, also test a live meeting using headphones. Check both voices, mute behavior, manual stop and rejoining. Review the [recording precautions](user-guide.md#automatic-teams-recording).

## Validation records

For completed checks and remaining live tests, see the Dutch [MVP](mvp.md), [Android](android-acceptatie.md) and [OpenAI integration](openai-integratie.md) records.
