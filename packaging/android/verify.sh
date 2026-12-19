#!/usr/bin/env bash
# Checks the APKs package.sh made: the app ID, the version name and code the build gives (MinVer's version, from the git
# tags, and Gatesmith.Android.csproj's AndroidVersion), and VERSION's (required when CI is set); one CPU type each; and
# a valid signature, by the certificate whose SHA-256 digest ANDROID_SIGNER_SHA256 gives, when set (required with
# ANDROID_KEYSTORE). It prints each APK's signer, so a debug key shows as one.
#
# Needs the Android SDK's build-tools (aapt2, apksigner) under ANDROID_HOME (or ANDROID_SDK_ROOT, or where the
# workload puts the SDK on Windows) and Java for apksigner.
#
# Usage: verify.sh [artifacts folder]   (default: artifacts/ in the repository)
set -euo pipefail

fail() {
    echo "$*" >&2
    exit 1
}
[[ -n ${VERSION:-} || -z ${CI:-} ]] || fail 'In CI, set VERSION to the version to check against.'
signer=${ANDROID_SIGNER_SHA256:-}
signer=${signer//:/}
[[ -n $signer || -z ${ANDROID_KEYSTORE:-} ]] ||
    fail "ANDROID_KEYSTORE is set: set ANDROID_SIGNER_SHA256 to its certificate's SHA-256 digest too."
[[ -z $signer || $signer =~ ^[0-9A-Fa-f]{64}$ ]] || fail "ANDROID_SIGNER_SHA256 is not a SHA-256 digest: $signer"

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
artifacts=$(cd "${1:-$root/artifacts}" && pwd)
project=$root/src/Gatesmith.Android/Gatesmith.Android.csproj

sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-${LOCALAPPDATA:-}/Android/Sdk}}
tools=$(find "$sdk/build-tools" -mindepth 1 -maxdepth 1 -type d 2>/dev/null | sort -V | tail -1 || true)
[[ -n $tools ]] || fail "No Android build-tools under $sdk"
# The tool by its Linux name or its Windows one.
tool() {
    local file
    for file in "$tools/$1" "$tools/$1".exe "$tools/$1".bat; do
        [[ -f $file ]] && { echo "$file"; return; }
    done
    fail "No $1 in $tools"
}
aapt2=$(tool aapt2)
apksigner=$(tool apksigner)

# After AndroidVersion, which runs MinVer and sets the version name and code from its version.
property() { dotnet msbuild "$project" -restore -t:AndroidVersion "-getProperty:$1" | tr -d '\r'; }
id=$(property ApplicationId)
name=$(property ApplicationDisplayVersion)
code=$(property ApplicationVersion)
[[ -z ${VERSION:-} || $name == "$VERSION" ]] || fail "The build is version $name, not $VERSION"

for abi in arm64:arm64-v8a arm:armeabi-v7a; do
    apk=$artifacts/gatesmith-android-${abi%%:*}.apk
    badging=$("$aapt2" dump badging "$apk" | tr -d '\r')
    expected="package: name='$id' versionCode='$code' versionName='$name'"
    grep -q "^$expected" <<< "$badging" || fail "$apk: $(head -1 <<< "$badging"), expected $expected"
    native=$(grep '^native-code:' <<< "$badging")
    [[ $native == "native-code: '${abi#*:}'" ]] || fail "$apk: $native, expected ${abi#*:} alone"
    certificates=$("$apksigner" verify --print-certs "$apk" | tr -d '\r')
    grep -m1 'certificate DN' <<< "$certificates" || fail "$apk: apksigner names no signer"
    if [[ -n $signer ]] && ! grep -qi "certificate SHA-256 digest: $signer\$" <<< "$certificates"; then
        fail "$apk: not signed by the release key ($signer): $(grep -m1 'SHA-256' <<< "$certificates")"
    fi
    echo "$apk: $id $name ($code), ${abi#*:}, signed"
done
