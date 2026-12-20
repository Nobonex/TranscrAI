#!/usr/bin/env bash
# Exercise the exact release signer without access to the release keystore.
set +x
set -euo pipefail
umask 077
workdir=$(mktemp -d)
trap 'rm -rf -- "$workdir"' EXIT
export ANDROID_KEY_ALIAS=ci-only
ANDROID_STORE_PASS=$(openssl rand -hex 24)
export ANDROID_STORE_PASS ANDROID_KEY_PASS="$ANDROID_STORE_PASS"
keytool=("$JAVA_HOME/bin/keytool" -genkeypair -storetype JKS -keystore "$workdir/ci.jks"
         -storepass:env ANDROID_STORE_PASS -keypass:env ANDROID_KEY_PASS -validity 2 -dname "CN=TranscrAI CI")
"${keytool[@]}" -alias "$ANDROID_KEY_ALIAS" -keyalg RSA -keysize 3072
"${keytool[@]}" -alias transcrai-hybrid -keyalg EC -groupname secp384r1
"${keytool[@]}" -alias transcrai-pqc -keyalg ML-DSA-65
ANDROID_KEYSTORE_BASE64=$(base64 -w 0 "$workdir/ci.jks")
export ANDROID_KEYSTORE_BASE64
bash scripts/sign-android-release.sh "$@"
