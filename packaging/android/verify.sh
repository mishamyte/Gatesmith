#!/usr/bin/env bash
# Checks the APKs package.sh made: the app ID, the version name and code the build gives (Directory.Build.props and
# Gatesmith.Android.csproj), and VERSION's, when set; one CPU type each; and a valid signature, by the certificate whose
# SHA-256 digest ANDROID_SIGNER_SHA256 gives, when set (it prints the signer, which names a debug key).
#
# Needs the Android SDK's build-tools (aapt2, apksigner) under ANDROID_HOME (or ANDROID_SDK_ROOT, or where the
# workload puts the SDK on Windows) and Java for apksigner.
#
# Usage: verify.sh [artifacts folder]   (default: artifacts/ in the repository)
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
artifacts=$(cd "${1:-$root/artifacts}" && pwd)
project=$root/src/Gatesmith.Android/Gatesmith.Android.csproj

sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-${LOCALAPPDATA:-}/Android/Sdk}}
tools=$(find "$sdk/build-tools" -mindepth 1 -maxdepth 1 -type d 2>/dev/null | sort -V | tail -1 || true)
[[ -n $tools ]] || { echo "No Android build-tools under $sdk" >&2; exit 1; }
# The tool by its Linux name or its Windows one.
tool() {
    local file
    for file in "$tools/$1" "$tools/$1".exe "$tools/$1".bat; do
        [[ -f $file ]] && { echo "$file"; return; }
    done
    echo "No $1 in $tools" >&2
    exit 1
}
aapt2=$(tool aapt2)
apksigner=$(tool apksigner)

property() { dotnet msbuild "$project" "-getProperty:$1" | tr -d '\r'; }
id=$(property ApplicationId)
name=$(property ApplicationDisplayVersion)
code=$(property ApplicationVersion)
if [[ -n ${VERSION:-} && $name != "$VERSION" ]]; then
    echo "The build is version $name, not $VERSION" >&2
    exit 1
fi
signer=${ANDROID_SIGNER_SHA256:-}
signer=${signer//:/}

for abi in arm64:arm64-v8a arm:armeabi-v7a; do
    apk=$artifacts/gatesmith-android-${abi%%:*}.apk
    badging=$("$aapt2" dump badging "$apk" | tr -d '\r')
    expected="package: name='$id' versionCode='$code' versionName='$name'"
    grep -q "^$expected" <<< "$badging" || { echo "$apk: $(head -1 <<< "$badging"), expected $expected" >&2; exit 1; }
    native=$(grep '^native-code:' <<< "$badging")
    [[ $native == "native-code: '${abi#*:}'" ]] || { echo "$apk: $native, expected ${abi#*:} alone" >&2; exit 1; }
    certificates=$("$apksigner" verify --print-certs "$apk" | tr -d '\r')
    grep -m1 'certificate DN' <<< "$certificates" || { echo "$apk: apksigner names no signer" >&2; exit 1; }
    if [[ -n $signer ]] && ! grep -qi "certificate SHA-256 digest: $signer\$" <<< "$certificates"; then
        echo "$apk: not signed by the release key ($signer): $(grep -m1 'SHA-256' <<< "$certificates")" >&2
        exit 1
    fi
    echo "$apk: $id $name ($code), ${abi#*:}, signed"
done
