# Release process

For installing updates or changing release channels, see [installation and updates](installation.md).

## Continuous integration

Pull requests targeting `main` run [Build TranscrAI](../.github/workflows/build.yml). It builds Windows and creates a single Android release APK for ARM64 and x64. The [Android workflow](../.github/workflows/android.yml) also runs on work branches for changes to the Android platform code, selected Android scripts or release workflows.

These checks exercise the updater, inspect the package and test signing with temporary keys. The resulting test APK is not distributed. Pushing or merging to `main` alone does not publish a release.

## Publish a release

1. Choose a commit on `main`. Push a new version tag for that commit, for example `v1.2.3` for stable or `v1.2.3-rc.1` for a release candidate. The `v` prefix is optional.
2. The [release workflow](../.github/workflows/release.yml) validates the version and ancestry. It publishes the [GitHub release](https://github.com/Nobonex/TranscrAI/releases) once both Windows packages and the signed Android APK are ready. Versions with a prerelease suffix are marked **Pre-release**.
3. Check the final workflow result. After publication, the workflow verifies the channel and checks the uploaded APK name, state, size and SHA-256 against the local artifact.

Keep `releases.win.json` and the matching `*-full.nupkg` alongside the Windows installers and portable ZIP in the same release. The Android updater expects `TranscrAI-android-arm64-x64.apk`.

## Windows packaging

First [publish the self-contained Windows folder](development.md#publish-for-windows). Velopack's packaging CLI also requires the .NET 10 x64 runtime in the same .NET installation. To create local installers with an example version:

```powershell
dotnet tool restore
dotnet vpk pack --packId TranscrAI --packTitle TranscrAI --packAuthors Nobonex --packVersion 0.1.0 --packDir src/TranscrAI/bin/Release/net11.0-windows10.0.22621.0/win-x64/publish --mainExe TranscrAI.exe --runtime win-x64 --msi --outputDir Releases
```

## Build a signed APK without publishing

In GitHub, choose **Actions → Release TranscrAI → Run workflow**, select `main` and enter a unique version number. Download `release-android` from the successful run. This creates no tag or GitHub release, so existing installations will not discover the APK. The workflow stops if required keys are missing or signing fails.

## Android signing

Use the same three keys for stable and preview releases. Building uses JDK 21. Signing uses JDK 25. Android 10–16 check the original release key's v3 signature. Android 17 and later check ECDSA and ML-DSA-65 signatures under [APK Signature Scheme v3.2](https://source.android.com/docs/security/features/apksigning/v3-2) for APKs distributed via GitHub Releases.

### One-time setup

Use PowerShell in a secure directory outside the repository and `keytool` from JDK 25. **If a release key already exists, back up the keystore and skip step 1.** Use the actual keystore path and original alias in place of the examples.

1. For a **new app only**, create the original RSA key:

   ```powershell
   keytool -genkeypair -keystore transcrai-release.jks -storetype JKS -alias transcrai -keyalg RSA -keysize 3072 -validity 10000
   ```

2. Add the two new keys to the same keystore. Use the original private key password for both. Keep a secure backup of the updated keystore and passwords.

   ```powershell
   keytool -genkeypair -keystore transcrai-release.jks -alias transcrai-hybrid -keyalg EC -groupname secp384r1 -validity 10000
   keytool -genkeypair -keystore transcrai-release.jks -alias transcrai-pqc -keyalg ML-DSA-65 -validity 10000
   ```

3. Store the **entire updated keystore** in GitHub Actions secrets. Base64 provides no encryption. Keep the encoded value out of Git, logs and chat. Confirm the target repository before piping the value directly to the GitHub CLI:

   ```powershell
   $file = (Resolve-Path .\transcrai-release.jks).Path
   [Convert]::ToBase64String([IO.File]::ReadAllBytes($file)) | gh secret set ANDROID_KEYSTORE_BASE64 --repo Nobonex/TranscrAI
   ```

4. Under **Settings → Secrets and variables → Actions**, verify `ANDROID_KEY_ALIAS` (original alias, e.g. `transcrai`), `ANDROID_STORE_PASS` (keystore password) and `ANDROID_KEY_PASS` (private key password). The workflow uses the fixed aliases from step 2 for the hybrid signatures.

### Existing installations and channel changes

The original key signs the proof of rotation for each new key. This allows Android 17 to update an existing installation in place. If an older updater requires an exact certificate match, open the first hybrid APK directly from the official GitHub release and confirm in Android. Publish a hybrid stable APK before users switch back from a hybrid preview.

The tag determines the displayed version and update order (SemVer). Compatible Android releases keep `versionCode` at `1000000` so Android can switch channels in either direction. Ensure stable releases can still read sessions and settings written by preview builds.

Before handing an APK to Android, TranscrAI checks the release asset's SHA-256, package name, version name, version code and signing certificate. Previously downloaded files are checked again. See [updater tests](testing.md#setup-and-updates).
