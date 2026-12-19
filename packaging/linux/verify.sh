#!/usr/bin/env bash
# Installs the package package.sh made with the system's package manager (apt for the .deb, dnf for the .rpm), checks
# it and the two tar.gz files, and removes it. Run as root in a clean container of the distribution to check, e.g.:
#
#   docker run --rm -v "$PWD:/src" -w /src debian:12 bash packaging/linux/verify.sh artifacts
#
# Checks: the package's dependencies install; it and the CLI have VERSION's version (the one the build got from the git
# tags; required when CI is set); the menu entry is valid; the CLI runs from /usr/bin, opens a serial port (a
# pseudo-terminal, which proves its serial library loads) and gets no reply; each tar.gz holds the installed app (or
# CLI), byte for byte and with its modes, with the udev rule and the licence; the app opens its window on a virtual
# display, with the window class the menu entry names; removing the package removes its files. Set SCREENSHOT to a file
# to keep a picture of that window.
#
# Usage: verify.sh [artifacts folder]   (default: artifacts/ in the repository)
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
artifacts=$(cd "${1:-$root/artifacts}" && pwd)
id=io.github.mishamyte.gatesmith

fail() {
    echo "FAILED: $*" >&2
    exit 1
}

[[ -n ${VERSION:-} || -z ${CI:-} ]] || fail 'in CI, set VERSION to the version to check against'

if command -v apt-get >/dev/null; then
    export DEBIAN_FRONTEND=noninteractive
    apt-get update -qq
    apt-get install -y -qq "$artifacts/gatesmith-linux-x64.deb" desktop-file-utils xvfb x11-utils xdotool socat \
        ${SCREENSHOT:+imagemagick} >/dev/null
    installed_version=$(dpkg-query -W -f='${Version}' gatesmith)
    remove() { apt-get remove -y -qq gatesmith >/dev/null; }
else
    dnf install -y -q "$artifacts/gatesmith-linux-x64.rpm" desktop-file-utils xorg-x11-server-Xvfb xprop xdotool socat \
        ${SCREENSHOT:+ImageMagick} >/dev/null
    installed_version=$(rpm -q --qf '%{VERSION}' gatesmith)
    remove() { dnf remove -y -q gatesmith >/dev/null; }
fi

desktop-file-validate "/usr/share/applications/$id.desktop"
test -f "/usr/share/icons/hicolor/scalable/apps/$id.svg" || fail 'no icon'
test -f /usr/lib/udev/rules.d/70-gatesmith.rules || fail 'no udev rule'

help=$(gatesmith --help) || fail 'gatesmith --help'
help=${help%%$'\n'*}
if [[ -n ${VERSION:-} ]]; then
    # package.sh's version for deb and rpm: a pre-release's hyphens become ~.
    [[ $installed_version == "${VERSION//-/\~}" ]] || fail "the package is version $installed_version, not $VERSION"
    [[ $help == "gatesmith $VERSION"[+:]* ]] || fail "the CLI says $help, not $VERSION"
fi

# A port with no reader behind it: the CLI opens it, asks, and gets no reply (exit 1 with NoReply; --no-log writes no
# traffic log). Any other error, such as a port it could not open, fails.
socat pty,raw,echo=0,link=/tmp/gatesmith-port pty,raw,echo=0,link=/tmp/gatesmith-other &
socat_pid=$!
for _ in $(seq 50); do [[ -e /tmp/gatesmith-port ]] && break; sleep 0.1; done
[[ -e /tmp/gatesmith-port ]] || fail 'socat made no pseudo-terminal'
status=0
output=$(gatesmith read --port /tmp/gatesmith-port --any-port --no-log 2>&1) || status=$?
kill "$socat_pid" 2>/dev/null || true
if [[ $status != 1 ]] || ! grep -q '^error (NoReply)' <<< "$output"; then
    fail "gatesmith read on a silent port exited with $status: $output"
fi

# Each tar.gz: the installed files it copies, byte for byte and with their modes, plus the udev rule and the licence.
unpacked=$(mktemp -d)
contents() {
    (cd "$1" && find . -type f -printf '%m ' -exec sha256sum {} \; | LC_ALL=C sort)
}
same() {
    [[ $(sha256sum < "$1") == "$(sha256sum < "$2")" ]]
}
tarball() {
    local file=$1 folder=$unpacked/$2 installed=$3 stray got want
    stray=$(tar -tzf "$artifacts/$file" | grep -v "^$2/" || true)
    [[ -z $stray ]] || fail "$file holds files outside $2/: $stray"
    tar -xzf "$artifacts/$file" -C "$unpacked"
    same "$folder/70-gatesmith.rules" /usr/lib/udev/rules.d/70-gatesmith.rules || fail "$file: another udev rule"
    same "$folder/LICENSE" "$root/LICENSE" || fail "$file: another licence"
    rm "$folder/70-gatesmith.rules" "$folder/LICENSE"
    got=$(contents "$folder")
    want=$(contents "$installed")
    [[ -n $want && $got == "$want" ]] || fail "$file differs from $installed (not indented: only in $file;" \
        "indented: only installed):"$'\n'"$(LC_ALL=C comm -3 <(echo "$got") <(echo "$want"))"
}
tarball gatesmith-linux-x64.tar.gz gatesmith /opt/gatesmith
tarball gatesmith-cli-linux-x64.tar.gz gatesmith-cli /opt/gatesmith/cli
rm -rf "$unpacked"

Xvfb :99 -screen 0 1280x800x24 >/dev/null 2>&1 &
xvfb_pid=$!
export DISPLAY=:99
/opt/gatesmith/Gatesmith >/tmp/gatesmith-app.log 2>&1 &
app_pid=$!
window=
for _ in $(seq 60); do
    window=$(xdotool search --name '^Gatesmith$' 2>/dev/null | head -1 || true)
    [[ -n $window ]] && break
    kill -0 "$app_pid" 2>/dev/null || fail "the app exited: $(cat /tmp/gatesmith-app.log)"
    sleep 0.5
done
[[ -n $window ]] || fail "no window: $(cat /tmp/gatesmith-app.log)"
class=$(sed -n 's/^StartupWMClass=//p' "/usr/share/applications/$id.desktop")
wm_class=$(xprop -id "$window" WM_CLASS)
grep -q "\"$class\"" <<< "$wm_class" || fail "window class $wm_class, not $class"
sleep 3
kill -0 "$app_pid" 2>/dev/null || fail "the app exited: $(cat /tmp/gatesmith-app.log)"
if [[ -n ${SCREENSHOT:-} ]]; then import -window root "$SCREENSHOT"; fi
kill "$app_pid" "$xvfb_pid"

remove
for path in /opt/gatesmith /usr/bin/gatesmith "/usr/share/applications/$id.desktop" \
    /usr/lib/udev/rules.d/70-gatesmith.rules; do
    [[ -e $path || -L $path ]] && fail "removing the package left $path"
done
echo "Package checked on $(sed -n 's/^PRETTY_NAME=//p' /etc/os-release | tr -d '"'): ${help%%:*}; install," \
    "${VERSION:+version, }menu entry, CLI, serial port, tar.gz files, app window, removal."
