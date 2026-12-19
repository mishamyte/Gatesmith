#!/usr/bin/env bash
# Builds the Linux x64 release files: gatesmith-linux-x64.deb, gatesmith-linux-x64.rpm, gatesmith-linux-x64.tar.gz
# (the app and the CLI, to run without installing) and gatesmith-cli-linux-x64.tar.gz (the CLI alone).
#
# Publishes the app and the CLI as native code, which needs clang and zlib1g-dev besides the .NET SDK; the packages
# need dpkg-deb, rpmbuild (the rpm package) and objdump (binutils). Installed, the app is /opt/gatesmith/Gatesmith,
# the CLI /opt/gatesmith/cli/gatesmith (/usr/bin/gatesmith points to it), with a menu entry, an icon and the udev rule
# that gives the user the converter's port. Each binary has the serial port library (libSystem.IO.Ports.Native.so,
# which has no static form to compile in) beside it. Debug symbols and documentation files stay out.
#
# Usage: package.sh [output folder]   (default: artifacts/ in the repository)
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
here=$root/packaging/linux
out=${1:-$root/artifacts}
mkdir -p "$out"
out=$(cd "$out" && pwd)
id=io.github.mishamyte.gatesmith
summary='Configurator for Iron Logic access-control readers'
description='Reads, changes and backs up the settings and filters of Matrix-II, CP-Z-2 and related readers through a
Z-397 USB converter, keeps a history of every session and installs firmware. With the gatesmith command-line tool.'

# MinVer's version, from the git tags (Directory.Build.props), which it sets as the build runs.
version=$(dotnet msbuild "$root/src/Gatesmith.Cli/Gatesmith.Cli.csproj" -restore -t:MinVer -getProperty:Version)
# deb and rpm sort 1.0.0~beta.1 before 1.0.0; a hyphen means something else to both (and rpm refuses one).
pkgversion=${version//-/\~}

stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

dotnet publish "$root/src/Gatesmith.Desktop" -c Release -r linux-x64 -o "$stage/desktop"
dotnet publish "$root/src/Gatesmith.Cli" -c Release -r linux-x64 -o "$stage/cli"

# The files a publish ships, by name. Anything else new (a native library, a data file) stops the build, to be added
# here once it is known to belong.
shipped() {
    local folder=$1 found expected
    shift
    found=$(cd "$folder" && find . -type f ! -name '*.dbg' ! -name '*.pdb' ! -name '*.xml' | sed 's|^\./||' | sort)
    expected=$(printf '%s\n' "$@" | sort)
    if [[ $found != "$expected" ]]; then
        echo "Publish of $folder changed. Found: ${found//$'\n'/ }. Expected: $*." >&2
        exit 1
    fi
}
ports=libSystem.IO.Ports.Native.so
shipped "$stage/desktop" Gatesmith libHarfBuzzSharp.so libSkiaSharp.so $ports
shipped "$stage/cli" gatesmith $ports

# The installed tree, shared by both packages.
tree=$stage/tree
app=$tree/opt/gatesmith
install -d "$app/cli" "$tree/usr/bin"
install -m 755 "$stage/desktop/Gatesmith" "$app/"
install -m 644 "$stage/desktop/libHarfBuzzSharp.so" "$stage/desktop/libSkiaSharp.so" "$stage/desktop/$ports" "$app/"
install -m 755 "$stage/cli/gatesmith" "$app/cli/"
install -m 644 "$stage/cli/$ports" "$app/cli/"
ln -s ../../opt/gatesmith/cli/gatesmith "$tree/usr/bin/gatesmith"
install -D -m 644 "$here/$id.desktop" "$tree/usr/share/applications/$id.desktop"
install -D -m 644 "$root/assets/logo.svg" "$tree/usr/share/icons/hicolor/scalable/apps/$id.svg"
install -D -m 644 "$here/70-gatesmith.rules" "$tree/usr/lib/udev/rules.d/70-gatesmith.rules"

# The app and the CLI, to run where unpacked; the CLI alone. Both carry the udev rule, which the port needs.
portable=$stage/portable/gatesmith
cli_only=$stage/portable/gatesmith-cli
mkdir "$stage/portable"
cp -a "$app" "$portable"
cp -a "$app/cli" "$cli_only"
for folder in "$portable" "$cli_only"; do
    install -m 644 "$here/70-gatesmith.rules" "$root/LICENSE" "$folder/"
done
tar -C "$stage/portable" --owner=0 --group=0 -czf "$out/gatesmith-linux-x64.tar.gz" gatesmith
tar -C "$stage/portable" --owner=0 --group=0 -czf "$out/gatesmith-cli-linux-x64.tar.gz" gatesmith-cli

# Reloads the udev rules after an install or a removal, and applies them to a converter already plugged in.
reload_rules='if command -v udevadm >/dev/null 2>&1; then
    udevadm control --reload-rules || true
    udevadm trigger --subsystem-match=usb --attr-match=idVendor=0403 || true
    udevadm trigger --subsystem-match=tty || true
fi'

# The newest glibc symbol the binaries use: the oldest glibc they run on.
glibc=$(objdump -T "$app/Gatesmith" "$app"/*.so "$app/cli/gatesmith" "$app/cli/$ports" | grep -o 'GLIBC_[0-9.]*' |
    cut -d_ -f2 | sort -V | tail -1)

deb=$stage/deb
cp -a "$tree" "$deb"
install -D -m 644 "$root/LICENSE" "$deb/usr/share/doc/gatesmith/copyright"
size=$(du -sk "$deb" | cut -f1)
# A deb description's lines after the first start with a space. Outside the heredoc: bash 5.1 keeps $'\n' in one.
deb_description=${description//$'\n'/$'\n' }
install -d "$deb/DEBIAN"
cat > "$deb/DEBIAN/control" <<EOF
Package: gatesmith
Version: $pkgversion
Architecture: amd64
Maintainer: Gatesmith contributors <gatesmith@users.noreply.github.com>
Installed-Size: $size
Section: utils
Priority: optional
Homepage: https://github.com/mishamyte/Gatesmith
Depends: libc6 (>= $glibc), libgcc-s1, libstdc++6, libicu78 | libicu77 | libicu76 | libicu74 | libicu72 | libicu70,
 libfontconfig1, libx11-6, libice6, libsm6, libxext6, libxrandr2, libxi6, libxcursor1
Description: $summary
 $deb_description
EOF
for script in postinst postrm; do
    printf '#!/bin/sh\nset -e\n%s\n' "$reload_rules" > "$deb/DEBIAN/$script"
    chmod 755 "$deb/DEBIAN/$script"
done
dpkg-deb --build --root-owner-group "$deb" "$out/gatesmith-linux-x64.deb"
dpkg-deb --info "$out/gatesmith-linux-x64.deb"

rpm=$stage/rpm
mkdir -p "$rpm/SPECS"
install -D -m 644 "$root/LICENSE" "$tree/usr/share/licenses/gatesmith/LICENSE"
# rpmbuild finds the libraries the binaries link to; the ones Avalonia and .NET load while running are named here.
cat > "$rpm/SPECS/gatesmith.spec" <<EOF
%global __os_install_post %{nil}
%global debug_package %{nil}
%global _build_id_links none
Name: gatesmith
Version: $pkgversion
Release: 1
Summary: $summary
License: GPL-3.0-or-later
URL: https://github.com/mishamyte/Gatesmith
BuildArch: x86_64
AutoProv: no
Requires: libicu, fontconfig, libX11, libICE, libSM, libXext, libXrandr, libXi, libXcursor

%description
$description

%install
mkdir -p "%{buildroot}"
cp -a "$tree/." "%{buildroot}/"

%post
$reload_rules

%postun
$reload_rules

%files
/opt/gatesmith
/usr/bin/gatesmith
/usr/share/applications/$id.desktop
/usr/share/icons/hicolor/scalable/apps/$id.svg
/usr/lib/udev/rules.d/70-gatesmith.rules
%dir /usr/share/licenses/gatesmith
%license /usr/share/licenses/gatesmith/LICENSE
EOF
rpmbuild -bb --quiet --define "_topdir $rpm" "$rpm/SPECS/gatesmith.spec"
cp "$rpm"/RPMS/x86_64/gatesmith-*.rpm "$out/gatesmith-linux-x64.rpm"
rpm -qip "$out/gatesmith-linux-x64.rpm"

ls -l "$out"/gatesmith-*linux-x64*
