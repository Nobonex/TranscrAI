#!/usr/bin/env bash
# Sign the published APK for both legacy Android and the Android 17 hybrid verifier.
set -euo pipefail
: "${ANDROID_KEYSTORE_BASE64:?Missing Android release keystore}"
: "${ANDROID_KEY_ALIAS:?Missing original Android signing alias}"
: "${ANDROID_STORE_PASS:?Missing Android store password}"
: "${ANDROID_KEY_PASS:?Missing Android key password}"
input=${1:?Expected input APK}
output=${2:?Expected output APK}
build_tools="$ANDROID_HOME/build-tools/37.0.0"
workdir=$(mktemp -d)
trap 'rm -rf -- "$workdir"' EXIT
printf '%s' "$ANDROID_KEYSTORE_BASE64" | base64 --decode > "$workdir/release.jks"
unset ANDROID_KEYSTORE_BASE64
signer=("$JAVA_HOME/bin/java" -jar "$build_tools/lib/apksigner.jar")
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
mv -- "$workdir/signed.apk" "$output"
