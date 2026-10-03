#!/usr/bin/env bash
# Builds the MusicApp RPM from the jpackage app image using musicapp.spec.
# Works on any host that has rpmbuild (on Ubuntu: apt-get install rpm); it does not need Fedora.
#
# Usage: build-rpm.sh <app image directory> <version> <output directory>
set -euo pipefail

app_image="$(readlink -f "${1:?usage: $0 <app image dir> <version> <output dir>}")"
version="${2:?missing version}"
out_dir="${3:?missing output dir}"
here="$(cd "$(dirname "$0")" && pwd)"

if [ ! -x "$app_image/bin/MusicApp" ]; then
  echo "build-rpm: $app_image does not look like the MusicApp app image (no bin/MusicApp)" >&2
  exit 1
fi

case "$(uname -m)" in
  x86_64)        target=x86_64 ;;
  aarch64|arm64) target=aarch64 ;;
  *) echo "build-rpm: unsupported architecture $(uname -m)" >&2; exit 1 ;;
esac

top="$(mktemp -d)"
trap 'rm -rf "$top"' EXIT
mkdir -p "$top"/{BUILD,RPMS,SOURCES,SPECS,SRPMS,BUILDROOT} "$out_dir"

rpmbuild -bb "$here/musicapp.spec" \
  --target "$target" \
  --define "_topdir $top" \
  --define "app_version $version" \
  --define "app_image $app_image" \
  --define "desktop_file $here/musicapp.desktop" \
  > "$top/rpmbuild.log" 2>&1 || { cat "$top/rpmbuild.log" >&2; exit 1; }

cp "$top"/RPMS/*/*.rpm "$out_dir"/
ls -1 "$out_dir"/*.rpm
