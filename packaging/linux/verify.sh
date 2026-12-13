#!/usr/bin/env bash
# Installs the package package.sh made with the system's package manager (apt for the .deb, dnf for the .rpm), checks
# it and the two tar.gz files, and removes it. Run as root in a clean container of the distribution to check, e.g.:
#
#   docker run --rm -v "$PWD:/src" -w /src debian:12 bash packaging/linux/verify.sh artifacts
#
# Checks: the package's dependencies install; its version is VERSION's, when set (as in Directory.Build.props); the
# menu entry is valid; the CLI runs from /usr/bin, and it and each tar.gz's CLI open a serial port (a pseudo-terminal,
# which proves their serial library loads) and get no reply; the tar.gz files hold what they should; the app opens its
# window on a virtual display, with the window class the menu entry names; removing the package removes its files.
# Set SCREENSHOT to a file to keep a picture of that window.
#
# Usage: verify.sh [artifacts folder]   (default: artifacts/ in the repository)
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
artifacts=$(cd "${1:-$root/artifacts}" && pwd)
id=io.github.mishamyte.gatesmith
ports=libSystem.IO.Ports.Native.so

fail() {
    echo "FAILED: $*" >&2
    exit 1
}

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
if [[ -n ${VERSION:-} ]]; then
    [[ $installed_version == "${VERSION//-/\~}" ]] || fail "the package is version $installed_version, not $VERSION"
    [[ ${help%%$'\n'*} == "gatesmith $VERSION"[+:]* ]] || fail "the CLI says ${help%%$'\n'*}, not $VERSION"
fi

# A port with no reader behind it: the CLI opens it, asks, and gets no reply (exit 1; --no-log writes no traffic log).
silent_read() {
    local cli=$1 output status=0
    socat pty,raw,echo=0,link=/tmp/gatesmith-port pty,raw,echo=0,link=/tmp/gatesmith-other &
    local socat_pid=$!
    for _ in $(seq 50); do [[ -e /tmp/gatesmith-port ]] && break; sleep 0.1; done
    output=$("$cli" read --port /tmp/gatesmith-port --any-port --no-log 2>&1) || status=$?
    kill "$socat_pid"
    wait "$socat_pid" 2>/dev/null || true
    [[ $status == 1 ]] || fail "$cli read on a silent port exited with $status: $output"
    if grep -qi 'DllNotFound\|Unable to load' <<< "$output"; then
        fail "$cli: the serial library did not load: $output"
    fi
}
silent_read gatesmith

# The tar.gz files: their files, and their CLIs, each with the serial library beside it.
unpacked=$(mktemp -d)
listed() {
    tar -tzf "$artifacts/$1" | grep -v '/$' | sort
}
expected_app=$(printf 'gatesmith/%s\n' Gatesmith libHarfBuzzSharp.so libSkiaSharp.so "$ports" cli/gatesmith \
    "cli/$ports" 70-gatesmith.rules LICENSE | sort)
expected_cli=$(printf 'gatesmith-cli/%s\n' gatesmith "$ports" 70-gatesmith.rules LICENSE | sort)
[[ $(listed gatesmith-linux-x64.tar.gz) == "$expected_app" ]] || fail "gatesmith-linux-x64.tar.gz holds" \
    "$(listed gatesmith-linux-x64.tar.gz)"
[[ $(listed gatesmith-cli-linux-x64.tar.gz) == "$expected_cli" ]] || fail "gatesmith-cli-linux-x64.tar.gz holds" \
    "$(listed gatesmith-cli-linux-x64.tar.gz)"
tar -xzf "$artifacts/gatesmith-linux-x64.tar.gz" -C "$unpacked"
tar -xzf "$artifacts/gatesmith-cli-linux-x64.tar.gz" -C "$unpacked"
silent_read "$unpacked/gatesmith/cli/gatesmith"
silent_read "$unpacked/gatesmith-cli/gatesmith"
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
echo "Package checked on $(sed -n 's/^PRETTY_NAME=//p' /etc/os-release | tr -d '"'): install, version, menu entry," \
    "CLIs, serial port, tar.gz files, app window, removal."
