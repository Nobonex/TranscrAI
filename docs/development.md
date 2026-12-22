# Build TranscrAI from source

For ready-to-use packages, see [installation](installation.md). For development, run the following PowerShell commands from the repository root on Windows 11.

## Prerequisites

- .NET 11 SDK compatible with [global.json](../global.json).
- Node.js 22 or later with npm.
- The `maui-windows` workload. For the full solution, also install `maui-android`, Android SDK 37 and JDK 21.

For a project-local SDK in `.dotnet`, replace `dotnet` with `.\.dotnet\dotnet.exe` throughout, including workload installation. This keeps the SDK and workloads together.

### Git checks

After cloning or creating a worktree, install the locked dependencies and enable the Husky hook:

```powershell
npm ci
```

Run `npm run lint:secrets` to check staged changes manually. The pre-commit hook uses Secretlint to check staged text for API keys, tokens, private keys and local Windows paths. It also rejects staged files covered by Git ignore rules, such as `.env` and release keys.

The hook recognizes renamed JKS and JCEKS keystores by their headers or Base64 content. It does not scan earlier commits or provide general binary scanning.

## Build for Windows

```powershell
dotnet workload install maui-windows
dotnet build src/TranscrAI/TranscrAI.csproj -p:TargetFrameworks=net11.0-windows10.0.22621.0
```

The build installs the locked packages in `src/NoteEditor` and bundles the editor, fonts, Mermaid and licenses in `NoteEditor` beside the app. At runtime the editor uses the Microsoft Edge WebView2 Runtime on Windows 11 and works offline.

The build also downloads the transcribe.cpp 0.6.0 CPU/Vulkan runtime, verifies its SHA-256 and extracts it with `tar`. Keep the `Voxtral` folder beside `TranscrAI.exe`. The app downloads the Q4_K_M model separately.

### Visual Studio with a local SDK

Close the solution and launch it from the repository root:

```powershell
.\Open-TranscrAI.ps1
```

Visual Studio can find the local SDK through `global.json` but still look for workloads in the system installation. This can leave `MauiVersion` empty and cause NuGet error `NU1015` for `Microsoft.Maui.Controls`. The launcher points only the new Visual Studio process at the project-local installation. Both workloads are required for the full solution.

## Publish for Windows

Create a self-contained Windows x64 folder with the required runtimes:

```powershell
dotnet publish src/TranscrAI/TranscrAI.csproj -f net11.0-windows10.0.22621.0 -p:TargetFrameworks=net11.0-windows10.0.22621.0 -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true
```

Run `TranscrAI.exe` from `src/TranscrAI/bin/Release/net11.0-windows10.0.22621.0/win-x64/publish`. To create installers from this folder, see [Windows packaging](releases.md#windows-packaging).

## Build for Android

Install the Android prerequisites listed above, then build for an ARM64 device:

```powershell
dotnet workload install maui-android
dotnet build src/TranscrAI/TranscrAI.csproj -f net11.0-android -p:RuntimeIdentifier=android-arm64
```

For an x64 emulator, use `-p:RuntimeIdentifier=android-x64`. If discovery fails, pass `-p:AndroidSdkDirectory="…"` and `-p:JavaSdkDirectory="…"` with the corresponding paths.

The development APK is `src/TranscrAI/bin/Debug/net11.0-android/<runtime>/com.nobonex.transcrai-Signed.apk`. For ARM64, install it on a test device with:

```powershell
adb install -r src/TranscrAI/bin/Debug/net11.0-android/android-arm64/com.nobonex.transcrai-Signed.apk
```

To package both architectures in one locally signed test APK, omit `RuntimeIdentifier`:

```powershell
dotnet build src/TranscrAI/TranscrAI.csproj -f net11.0-android -c Release -p:AndroidPackageFormats=apk
```

Find the APK under `src/TranscrAI/bin/Release/net11.0-android/`. Use a test device or emulator: a local signature can prevent an [in-place update](installation.md#if-android-refuses-an-update) from an official release.

## Further reading

- [Testing](testing.md) and [release process](releases.md)
- [Windows design (FigCraft)](../design/transcrai-leesblad.figcraft) and [Android design (Dutch)](../design/ANDROID.md)
- [User flows (Dutch)](gebruikersflow.md), [MVP scope and validation (Dutch)](mvp.md) and [Android validation (Dutch)](android-acceptatie.md)
