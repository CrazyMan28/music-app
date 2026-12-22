#!/usr/bin/env bash
# Renders the Linux app icon at every hicolor size from the one app icon the old PC app used
# (desktopApp/packaging/icons/MusicApp.png, 512 px, itself made from musicapp-logo-source.png).
# The PNGs are committed; rerun this after changing the source.
#
# Usage: bash native/packaging/linux/generate-icons.sh      Needs: ImageMagick (convert).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
source_png="$repo/desktopApp/packaging/icons/MusicApp.png"
out="$repo/native/src/MusicApp.Linux/data/icons/hicolor"
app_id="io.github.crazyman28.MusicApp"

for size in 16 24 32 48 64 128 256 512; do
  mkdir -p "$out/${size}x${size}/apps"
  convert "$source_png" -filter Lanczos -resize "${size}x${size}" -strip \
    "PNG32:$out/${size}x${size}/apps/$app_id.png"
done
echo "generate-icons: wrote $(find "$out" -name '*.png' | wc -l) icons under $out"
