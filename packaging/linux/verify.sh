#!/usr/bin/env bash
# Installs the package package.sh made with the system's package manager (apt for the .deb, dnf for the .rpm), checks
# it, and removes it. Run as root in a clean container of the distribution to check, for example:
#
#   docker run --rm -v "$PWD:/src" -w /src debian:12 bash packaging/linux/verify.sh artifacts
#
# Checks: the package's dependencies install; the menu entry is valid; the CLI runs from /usr/bin and opens a serial
# port (a pseudo-terminal, which proves its serial library loads) and gets no reply; the app opens its window on a
# virtual display, with the window class the menu entry names; removing the package removes its files. Set SCREENSHOT
# to a file to keep a picture of that window.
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

if command -v apt-get >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -qq
  apt-get install -y -qq "$artifacts/gatesmith-linux-x64.deb" desktop-file-utils xvfb x11-utils xdotool socat \
    ${SCREENSHOT:+imagemagick} >/dev/null
  remove() { apt-get remove -y -qq gatesmith >/dev/null; }
else
  dnf install -y -q "$artifacts/gatesmith-linux-x64.rpm" desktop-file-utils xorg-x11-server-Xvfb xprop xdotool socat \
    ${SCREENSHOT:+ImageMagick} >/dev/null
  remove() { dnf remove -y -q gatesmith >/dev/null; }
fi

desktop-file-validate "/usr/share/applications/$id.desktop"
test -f "/usr/share/icons/hicolor/scalable/apps/$id.svg" || fail 'no icon'
test -f /usr/lib/udev/rules.d/70-gatesmith.rules || fail 'no udev rule'

gatesmith --help >/dev/null || fail 'gatesmith --help'
# A port with no reader behind it: the CLI opens it, asks, and gets no reply (exit 1, nothing written).
socat pty,raw,echo=0,link=/tmp/gatesmith-port pty,raw,echo=0,link=/tmp/gatesmith-other &
socat_pid=$!
for _ in $(seq 50); do [[ -e /tmp/gatesmith-port ]] && break; sleep 0.1; done
set +e
read_output=$(gatesmith read --port /tmp/gatesmith-port --any-port --no-log 2>&1)
read_exit=$?
set -e
kill "$socat_pid"
[[ $read_exit == 1 ]] || fail "gatesmith read on a silent port exited with $read_exit: $read_output"
grep -qi 'DllNotFound\|Unable to load' <<< "$read_output" && fail "the serial library did not load: $read_output"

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
echo "Package checked on $(sed -n 's/^PRETTY_NAME=//p' /etc/os-release | tr -d '"'): install, menu entry, CLI," \
  "serial port, app window, removal."
