#!/usr/bin/env bash
# Builds the Linux downloads of the native app:
#   musicapp_<ver>_amd64.deb         Debian / Ubuntu (needs libadwaita >= 1.5: Ubuntu 24.04+, Debian 13+)
#   musicapp-<ver>-1.x86_64.rpm      Fedora / RHEL-likes
#   MusicApp-<ver>-linux-x64.tar.gz  portable: unpack anywhere and run MusicApp/musicapp
# All three hold the same self-contained Release build (no .NET install needed). The packages are
# named "musicapp" like the old app's, so they upgrade it in place; ~/.local/share/musicapp is untouched.
#
# Usage: build-packages.sh [output dir]      (default: native/artifacts/linux; must hold nothing but earlier packages)
# Needs: .NET 10 SDK, dpkg-deb, rpmbuild (Ubuntu: apt-get install rpm), python3.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
native="$(cd "$here/../.." && pwd)"
# shellcheck source=package-lib.sh
. "$here/package-lib.sh"
# The folder must be empty apart from earlier packages of this script, which are replaced.
prepare_output_dir "${1:-$native/artifacts/linux}" || exit 1
out="$(cd "${1:-$native/artifacts/linux}" && pwd)"

version="$(read_version "$native/Directory.Build.props")"
app_data="$native/src/MusicApp.Linux/data"
check_metainfo_release "$app_data/io.github.crazyman28.MusicApp.metainfo.xml" "$version"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
echo "build-packages: MusicApp $version"

# 1. Self-contained Release build.
dotnet publish "$native/src/MusicApp.Linux/MusicApp.Linux.csproj" -c Release -r linux-x64 --self-contained \
  -p:DebugType=none -p:DebugSymbols=false -o "$work/publish" --nologo -v quiet
test -x "$work/publish/musicapp" || { echo "build-packages: publish produced no musicapp executable" >&2; exit 1; }
# Only linux-x64's native libraries (llama.cpp ships seven platforms' worth otherwise).
extra="$(other_runtimes "$work/publish" linux-x64)"
[ -z "$extra" ] || { echo "build-packages: the publish holds other platforms' runtimes: ${extra//$'\n'/ }" >&2; exit 1; }

# 2. The installed layout: the app in /opt/musicapp, a launcher in /usr/bin, menu entry, icons, AppStream.
root="$work/root"
mkdir -p "$root/opt/musicapp" "$root/usr/bin" "$root/usr/share"
cp -a "$work/publish/." "$root/opt/musicapp/"
ln -s /opt/musicapp/musicapp "$root/usr/bin/musicapp"
cp -a "$work/publish/share/applications" "$work/publish/share/metainfo" "$work/publish/share/icons" "$root/usr/share/"
find "$root" -type d -exec chmod 0755 {} +
find "$root/opt/musicapp" -type f -exec chmod 0644 {} +
chmod 0755 "$root/opt/musicapp/musicapp" "$root/opt/musicapp/createdump" 2>/dev/null || chmod 0755 "$root/opt/musicapp/musicapp"
find "$root/opt/musicapp" -name '*.so' -exec chmod 0755 {} +

# 3. .deb
deb_root="$work/deb"
cp -a "$root" "$deb_root"
mkdir -p "$deb_root/DEBIAN"
deb_control "$version" "$(installed_size_kb "$root")" > "$deb_root/DEBIAN/control"
install -m 0755 "$here/postinst" "$deb_root/DEBIAN/postinst"
deb="$out/musicapp_${version}_amd64.deb"
# xz keeps the package installable on older dpkg releases (Ubuntu 24.04's default is zstd).
dpkg-deb --root-owner-group -Zxz -b "$deb_root" "$deb" >/dev/null
extra="$(dpkg-deb -c "$deb" | other_runtimes - linux-x64)"
[ -z "$extra" ] || { echo "build-packages: the .deb holds other platforms' runtimes: ${extra//$'\n'/ }" >&2; exit 1; }

# 4. .rpm
top="$work/rpmbuild"
mkdir -p "$top"/{BUILD,RPMS,SOURCES,SPECS,SRPMS,BUILDROOT}
rpmbuild -bb "$here/musicapp.spec" --target x86_64 \
  --define "_topdir $top" \
  --define "app_version $version" \
  --define "staged_root $root" \
  > "$work/rpmbuild.log" 2>&1 || { cat "$work/rpmbuild.log" >&2; exit 1; }
cp "$top"/RPMS/*/musicapp-"$version"-1*.x86_64.rpm "$out/musicapp-${version}-1.x86_64.rpm"

# 5. Portable .tar.gz: MusicApp/musicapp plus share/ (icons are found next to the app).
mkdir -p "$work/portable"
cp -a "$work/publish" "$work/portable/MusicApp"
tar -C "$work/portable" -czf "$out/MusicApp-${version}-linux-x64.tar.gz" MusicApp

echo "build-packages: done"
( cd "$out" && ls -l "musicapp_${version}_amd64.deb" "musicapp-${version}-1.x86_64.rpm" "MusicApp-${version}-linux-x64.tar.gz" && \
  sha256sum "musicapp_${version}_amd64.deb" "musicapp-${version}-1.x86_64.rpm" "MusicApp-${version}-linux-x64.tar.gz" )
