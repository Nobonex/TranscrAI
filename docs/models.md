# Local models

[Setup](installation.md) · [User guide](user-guide.md) · [Model sources and licenses](../src/TranscrAI/Resources/Raw/LocalSpeech-Notices.txt)

For a first recording in English or Dutch, try **Whisper Small**. Set **Engels** (English) or **Nederlands** (Dutch) if you know the language. This can improve recognition of short phrases. For automatic detection on either platform, choose **Parakeet**.

Download each model once. After that, transcription runs offline without an account. The sizes below are approximate download sizes. A model can require more memory while running.

## Speech recognition

| Model | Download | Windows | Android |
| --- | ---: | --- | --- |
| Whisper Tiny | 32 MB | Yes | — |
| Whisper Base | 60 MB | Yes | — |
| Whisper Small | 190 MB | Yes | Yes |
| Whisper Medium | 539 MB | Yes | — |
| Whisper large-v3 Turbo | 574 MB | Yes | — |
| Whisper large-v3 | 1.08 GB | Yes | Yes |
| NVIDIA Parakeet TDT 0.6B v3 | 671 MB | Yes | Yes |
| Mistral Voxtral Mini 4B Realtime | 2.83 GB | [Preview](#voxtral-on-windows) | — |

- **Windows:** Open **Modellen** (Models) to see your processor, installed memory and graphics cards. Recommendations use your language preference, RAM and logical processor count. **Advies toepassen** selects the suggested models. Start downloads separately.
- **Android:** Open **Instellingen** (Settings) or choose a model under **Nieuwe opname** (New recording).

Whisper also supports automatic language detection per fragment on Windows. Parakeet and Voxtral always use automatic detection. You can use the same model and language combinations when [transcribing saved audio again](user-guide.md#review-a-transcript).

### Voxtral on Windows

Voxtral first appears in [v1.1.0-rc.1](https://github.com/Nobonex/TranscrAI/releases/tag/v1.1.0-rc.1). On Windows 11 x64, a local helper process uses Vulkan when available and falls back to the CPU. Live text may lag on the CPU. Recording two sources uses more video memory than recording one.

Each audio track has its own context during recording, dictation and re-transcription. Speech detection supplies timestamps. After about two minutes of processed speech including pause margins, the next passage starts a fresh context. Short switches between English and Dutch can be difficult to detect. Enable **Audio bewaren** before recording to try another model later.

For the runtime layout and integration test, see [development](development.md#build-for-windows) and [testing](testing.md#voxtral).

## Speech detection and speaker labels

The bundled Silero speech detector skips silence and keeps short hesitations in the same passage. Continuous speech is processed in chunks of up to 16 seconds, so live text can appear with a delay. Stopping processes the remaining audio. Timestamps refer to the original recording.

For Dutch recordings, Whisper retries fragments containing many common English function words. Individual English terms can remain. Search the transcript for **controleer taal** to review flagged passages.

For local speaker analysis, open **Modellen → Sprekers onderscheiden na afloop** on Windows or **Nieuwe opname** on Android. Choose **Downloaden en inschakelen** (Download and enable, about 33 MB). This also works when transcribing saved audio again.

Speaker numbers are estimates for each audio source. They can change after a pause and between five-minute blocks. The app stores no voice profiles. See [reviewing overlapping speech](user-guide.md#review-a-transcript) for how to check suggestions.

## Chat, grammar and search on Windows

Chat and grammar correction share one Qwen 3.5 model. Choose it under **Modellen** or in chat. Smaller models require less memory and may make more mistakes.

| Qwen 3.5 | 0.8B | 2B | 4B | 9B |
| --- | ---: | ---: | ---: | ---: |
| Download | 580 MB | 1.4 GB | 3 GB | 6.17 GB |

Use **Bestand kiezen** (Choose file) to supply the equivalent bartowski GGUF conversion: `Qwen_Qwen3.5-<size>-Q4_K_M.gguf`. TranscrAI verifies the file before use. Keep it in the selected location.

For semantic search, open **Koppelingen → MCP → Lokale kennisbank** and download **Multilingual E5 Base** (1.13 GB). It finds related passages even when the words differ. Global chat combines these results with its usual source selection. MCP clients can search without installing Qwen. Check [which sources the index contains](privacy.md#local-search-and-mcp) before enabling it.

## Remove a model

Under **Modellen** on Windows or **Instellingen** on Android, find **Geïnstalleerde modellen**, select **Verwijderen** (Remove) and confirm. The two speaker models are removed together. **Loskoppelen** (Disconnect) leaves a manually selected GGUF file on your PC.

Removing models preserves recordings, transcripts, speaker labels and notes. If you remove the active speech model, choose or download another before recording. You can remove the E5 model and its index together without changing source documents or project permissions.
