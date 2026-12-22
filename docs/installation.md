# Install and update TranscrAI

[Downloads](../README.md#download) · [First recording](../README.md#your-first-recording) · [Model sizes](models.md)

Choose a package from the [latest stable release](https://github.com/Nobonex/TranscrAI/releases/latest). The app uses Dutch labels. You can set the speech language to English independently of the interface.

## Windows

On Windows 11 x64, run `TranscrAI-win-Setup.exe` or `TranscrAI-win.msi`. For a portable copy, extract all of `TranscrAI-win-Portable.zip` into one folder and run `TranscrAI.exe` there. Keep the accompanying folders together.

### First launch

The setup wizard works without an account. Choose **Overslaan** to skip it and reopen it later from **Instellingen → Installatiewizard openen**. Upgrading preserves your existing model choices.

1. **Transcriptie** (Transcription). Choose a language and accept the suggested speech model or select one yourself. For fixed-language English, choose Whisper and **Engels**. Parakeet and Voxtral use automatic language detection.
2. **Extra functies** (Optional features). Choose local chat, grammar correction, speaker analysis or automatic Teams recording. Chat and grammar share a model. Teams detection pauses while the wizard is open.
3. **Audiobronnen** (Audio sources). Choose a microphone, system audio or both. **Geluid testen** checks levels for up to ten seconds without creating files. These sources become the defaults for manual recordings. You can change them later.
4. **Installatie** (Installation). Check the total download size. The wizard counts only missing or invalid models and can reuse a verified external GGUF file. Choose **Installeren** to start. Settings take effect after successful installation. Cancelling leaves completed downloads available.

To change models, see [local models](models.md). For audio levels and switching devices, see [recording a conversation](user-guide.md#record-a-conversation).

### Windows updates

Installed copies check GitHub Releases at startup and download updates in the background. Finish any recording and exit the app to let Velopack install the update. If closing the window minimizes it to the system tray, right-click the tray icon and choose **Afsluiten** (Exit).

Check the version or request a check under **Instellingen → App-updates**. If you have version 0.3.0 or earlier, install a current release manually once. Development builds without a Velopack installation skip update checks.

## Android

TranscrAI supports Android 10 and later on ARM64 and x64.

1. Open `TranscrAI-android-arm64-x64.apk` on your device. If Android asks, allow your browser or file manager to **Install unknown apps**. Confirm installation.
2. Open **Sessies → Nieuwe opname** (Sessions → New recording). Choose a model, then tap **Model downloaden**. The button shows the download size. You can also manage models under **Instellingen** (Settings).
3. Choose your language and audio sources. Grant microphone access when prompted. [App audio](user-guide.md#android-audio) requires separate permission.

### Android updates

The app checks at startup and when you return after at least six hours. If a check fails, it retries when you return after at least 15 minutes. It selects the highest eligible version with a complete release APK, skipping Windows-only releases and old test files.

On an unmetered connection, the download starts automatically. On a metered connection, tap **Update downloaden**. Starting a recording interrupts the download. After recording, open the update in **Sessies** or go to **Instellingen → App-updates** and choose **Update installeren**. Grant TranscrAI permission to install apps the first time and confirm in Android. A normal update preserves sessions and models.

### If Android refuses an update

Older updaters may require an exact certificate match. Try opening the signed APK from the official GitHub release directly in Android. Older debug builds use a different signature and may require removal.

> **Before uninstalling**, export important documents and [save any audio you need](user-guide.md#android-audio). Uninstalling deletes local app data.

## Preview releases

**Prereleases ontvangen** (Receive prereleases) is off by default. Enable it under **Instellingen → App-updates** to try [preview builds](https://github.com/Nobonex/TranscrAI/releases). Switching it off can return you to a lower version number:

- **Windows:** TranscrAI immediately checks for a stable release and skips any pending preview installation.
- **Android:** TranscrAI remembers your choice and offers the newest stable Android release. Returning to an older version always requires a manual download.
