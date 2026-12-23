#!/usr/bin/env bash
# Sign the published APK for both legacy Android and the Android 17 hybrid verifier.
set +x
set -euo pipefail
: "${ANDROID_KEYSTORE_BASE64:?Missing Android release keystore}"
: "${ANDROID_KEY_ALIAS:?Missing original Android signing alias}"
: "${ANDROID_STORE_PASS:?Missing Android store password}"
: "${ANDROID_KEY_PASS:?Missing Android key password}"
: "${RELEASE_VERSION:?Missing expected Android version}"
input=${1:?Expected input APK}
output=${2:?Expected output APK}
build_tools="$ANDROID_HOME/build-tools/37.0.0"
umask 077
workdir=$(mktemp -d)
trap 'rm -rf -- "$workdir"' EXIT

# Fail before using any keys if the APK cannot replace a TranscrAI installation.
"$build_tools/aapt2" dump badging "$input" > "$workdir/manifest.txt"
grep -Fq "package: name='com.nobonex.transcrai' versionCode='1000000' versionName='$RELEASE_VERSION'" "$workdir/manifest.txt" ||
    { echo "Unexpected Android package, versionCode or versionName." >&2; exit 1; }
grep -Fq "uses-permission: name='android.permission.REQUEST_INSTALL_PACKAGES'" "$workdir/manifest.txt" ||
    { echo "Missing Android update permission." >&2; exit 1; }
if grep -Fq 'application-debuggable' "$workdir/manifest.txt"; then
    echo "Refusing to sign a debuggable APK." >&2
    exit 1
fi
"$JAVA_HOME/bin/jar" tf "$input" | tr -d '\r' > "$workdir/entries.txt"
if grep -Eiq '\.(jks|jceks|keystore|pfx|p12|key|pk8|p8|dpapi)(\.|$)|(^|/)(key|keystore|android-signing)\.properties$' "$workdir/entries.txt"; then
    echo "Refusing to sign an APK containing possible private key material." >&2
    exit 1
fi
for abi in arm64-v8a x86_64; do
    for lib in libassembly-store libcoreclr libwhisper libsherpa-onnx-c-api libonnxruntime libtranscribe; do
        grep -Fxq "lib/$abi/$lib.so" "$workdir/entries.txt" ||
            { echo "Missing $lib.so for $abi." >&2; exit 1; }
    done
done

printf '%s' "$ANDROID_KEYSTORE_BASE64" | tr -d '\r\n' | base64 --decode > "$workdir/release.jks"
unset ANDROID_KEYSTORE_BASE64
signer=("$JAVA_HOME/bin/java" --enable-native-access=ALL-UNNAMED -jar "$build_tools/lib/apksigner.jar")
key=(--ks "$workdir/release.jks" --ks-pass env:ANDROID_STORE_PASS --key-pass env:ANDROID_KEY_PASS)

# Both new signers must descend directly from the same original certificate.
for alias in transcrai-hybrid transcrai-pqc; do
    "${signer[@]}" rotate --out "$workdir/$alias.lineage" \
        --old-signer "${key[@]}" --ks-key-alias "$ANDROID_KEY_ALIAS" \
        --new-signer "${key[@]}" --ks-key-alias "$alias"
done

"$build_tools/zipalign" -P 16 -f 4 "$input" "$workdir/aligned.apk"
"${signer[@]}" sign --out "$workdir/signed.apk" --v4-signing-enabled false --hybrid-min-sdk-version 37 \
    "${key[@]}" --ks-key-alias "$ANDROID_KEY_ALIAS" \
    --next-signer "${key[@]}" --ks-key-alias transcrai-hybrid --hybrid-signer-role classical \
        --signer-lineage "$workdir/transcrai-hybrid.lineage" \
    --next-signer "${key[@]}" --ks-key-alias transcrai-pqc --hybrid-signer-role pqc \
        --signer-lineage "$workdir/transcrai-pqc.lineage" \
    --in "$workdir/aligned.apk"

"${signer[@]}" verify --verbose --print-certs --min-sdk-version 29 --max-sdk-version 37 \
    "$workdir/signed.apk" | tee "$workdir/verification.txt"
grep -Fq 'Verified using v3 scheme (APK Signature Scheme v3): true' "$workdir/verification.txt"
grep -Fq 'Verified using v3.2 scheme (APK Signature Scheme v3.2): true' "$workdir/verification.txt"
"$build_tools/zipalign" -c -P 16 4 "$workdir/signed.apk"
mv -- "$workdir/signed.apk" "$output"
