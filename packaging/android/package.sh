#!/usr/bin/env bash
# Builds the Android release files: gatesmith-android-arm64.apk (most phones) and gatesmith-android-arm.apk (32-bit
# phones), each half the size of one APK for both.
#
# Needs the .NET SDK with the android workload and JDK 21 (see CLAUDE.md, Android). Signs with the release key when
# ANDROID_KEYSTORE names a keystore file (with ANDROID_KEY_ALIAS and ANDROID_KEYSTORE_PASSWORD, the password of both
# the keystore and the key); otherwise with this machine's debug key, which says so: an APK signed with one key does
# not install over one signed with another, so a debug-signed APK is for trying out only.
#
# Usage: package.sh [output folder]   (default: artifacts/ in the repository)
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
out=${1:-$root/artifacts}
mkdir -p "$out"
out=$(cd "$out" && pwd)

signing=()
if [[ -n ${ANDROID_KEYSTORE:-} ]]; then
    : "${ANDROID_KEY_ALIAS:?ANDROID_KEY_ALIAS must name the key in $ANDROID_KEYSTORE}"
    : "${ANDROID_KEYSTORE_PASSWORD:?ANDROID_KEYSTORE_PASSWORD must be set}"
    # verify.sh checks the APKs against it: asked here, before the build, not after.
    : "${ANDROID_SIGNER_SHA256:?ANDROID_SIGNER_SHA256 must give the SHA-256 digest of the key certificate}"
    signing=(-p:AndroidKeyStore=true "-p:AndroidSigningKeyStore=$ANDROID_KEYSTORE"
        "-p:AndroidSigningKeyAlias=$ANDROID_KEY_ALIAS" -p:AndroidSigningKeyPass=env:ANDROID_KEYSTORE_PASSWORD
        -p:AndroidSigningStorePass=env:ANDROID_KEYSTORE_PASSWORD)
elif [[ -n ${ANDROID_KEY_ALIAS:-}${ANDROID_KEYSTORE_PASSWORD:-} ]]; then
    echo 'ANDROID_KEY_ALIAS or ANDROID_KEYSTORE_PASSWORD is set but ANDROID_KEYSTORE is not.' >&2
    exit 1
else
    echo 'warning: ANDROID_KEYSTORE is not set, so the APKs are signed with the debug key.' >&2
fi

stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
for rid in android-arm64 android-arm; do
    dotnet publish "$root/src/Gatesmith.Android" -c Release -r "$rid" ${signing[@]+"${signing[@]}"} -o "$stage/$rid"
    apks=("$stage/$rid"/*-Signed.apk)
    [[ ${#apks[@]} == 1 && -f ${apks[0]} ]] || { echo "Expected one signed APK for $rid: ${apks[*]}" >&2; exit 1; }
    cp "${apks[0]}" "$out/gatesmith-$rid.apk"
done
ls -l "$out"/gatesmith-android-*.apk
