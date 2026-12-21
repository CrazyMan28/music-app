#!/usr/bin/env bash
# Fixes up the Depends: line of every .deb in a directory after jpackage has built it.
#
#  1. jpackage derives Depends from the *build host's* shared-library packages. Built on Ubuntu
#     24.04 that means t64-suffixed names (libasound2t64, libglib2.0-0t64, libpng16-16t64) which
#     Debian 12 and Ubuntu 22.04 do not have, so the package would not install there. Every
#     "<name>t64" becomes the alternative "<name>t64 | <name>".
#  2. Compose does not expose jpackage's --linux-package-deps, so the VLC runtime that playback
#     needs (libVLC and the base plugins that decode AAC/M4A) is added here, and so is libgomp1
#     (GCC's OpenMP runtime), which the built-in on-device AI engine (llama.cpp) links against.
#
# Usage: patch-deb-depends.sh <directory containing .deb files>
set -euo pipefail

dir="${1:?usage: $0 <directory containing .deb files>}"
extra="libvlc5, vlc-plugin-base, libgomp1"

shopt -s nullglob
debs=("$dir"/*.deb)
if [ ${#debs[@]} -eq 0 ]; then
  echo "patch-deb-depends: no .deb files in $dir" >&2
  exit 1
fi

for deb in "${debs[@]}"; do
  work="$(mktemp -d)"
  dpkg-deb -R "$deb" "$work/pkg"
  control="$work/pkg/DEBIAN/control"

  if grep -q '^Depends:.*libvlc5' "$control"; then
    echo "patch-deb-depends: $(basename "$deb") already patched"
    rm -rf "$work"
    continue
  fi

  if grep -q '^Depends:' "$control"; then
    awk -v extra="$extra" '
      /^Depends:/ {
        sub(/^Depends:[ \t]*/, "")
        n = split($0, parts, /,[ \t]*/)
        out = ""
        for (i = 1; i <= n; i++) {
          d = parts[i]
          gsub(/[ \t]+$/, "", d)
          if (d == "") continue
          if (d ~ /t64$/) { alt = d; sub(/t64$/, "", alt); d = d " | " alt }
          out = out (out == "" ? "" : ", ") d
        }
        print "Depends: " out ", " extra
        next
      }
      { print }
    ' "$control" > "$control.new"
  else
    { cat "$control"; echo "Depends: $extra"; } > "$control.new"
  fi
  mv "$control.new" "$control"

  # xz keeps the package installable on older dpkg releases; the Ubuntu 24.04 default is zstd.
  dpkg-deb --root-owner-group -Zxz -b "$work/pkg" "$work/out.deb" > /dev/null
  mv "$work/out.deb" "$deb"
  rm -rf "$work"
  echo "patch-deb-depends: patched $(basename "$deb")"
done
