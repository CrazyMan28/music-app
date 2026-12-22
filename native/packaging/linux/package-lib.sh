# shellcheck shell=bash
# Helpers for build-packages.sh and smoke-test.sh. Source it; every function prints its result.
# Tested by test-package-lib.sh.

# The app version: <Version> in native/Directory.Build.props (the one version for both PC apps).
read_version() {
  local props="${1:?usage: read_version <Directory.Build.props>}"
  local v
  v="$(sed -n 's:.*<Version>[[:space:]]*\([^<[:space:]]*\)[[:space:]]*</Version>.*:\1:p' "$props" | head -1)"
  if ! [[ "$v" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "read_version: no MAJOR.MINOR.PATCH <Version> in $props (got '$v')" >&2
    return 1
  fi
  echo "$v"
}

# Fails unless the AppStream file has a <release> for this version (keeps About and software centres honest).
check_metainfo_release() {
  local file="${1:?}" version="${2:?}"
  if ! grep -q "<release version=\"$version\"" "$file"; then
    echo "check_metainfo_release: $file has no <release version=\"$version\">; add one" >&2
    return 1
  fi
}

# Debian/Ubuntu dependencies. GTK and libadwaita by package name and minimum version (AdwAboutDialog
# and AdwAlertDialog need libadwaita 1.5); the .NET runtime is bundled, it needs only libc, libstdc++
# and OpenSSL (t64 names on Ubuntu 24.04+, plain names on Debian 12). Audio is GStreamer.
DEB_DEPENDS="libc6, libgcc-s1, libstdc++6, libssl3t64 | libssl3, ca-certificates, libgtk-4-1 (>= 4.12), libadwaita-1-0 (>= 1.5), libgstreamer1.0-0, gstreamer1.0-plugins-base, gstreamer1.0-plugins-good, gstreamer1.0-libav, adwaita-icon-theme, libgomp1"
DEB_RECOMMENDS="gstreamer1.0-pipewire | gstreamer1.0-pulseaudio, xdg-utils, pulseaudio-utils"

# The DEBIAN/control file. Package name "musicapp", like the old app's, so installing upgrades it in place.
deb_control() {
  local version="${1:?}" installed_kb="${2:?}"
  cat <<CONTROL
Package: musicapp
Version: $version
Architecture: amd64
Maintainer: CrazyMan28 <crazyman28@users.noreply.github.com>
Installed-Size: $installed_kb
Depends: $DEB_DEPENDS
Recommends: $DEB_RECOMMENDS
Section: sound
Priority: optional
Homepage: https://github.com/CrazyMan28/music-app
Description: Find, download and play songs
 MusicApp turns a plain-text request into a song in your library: search,
 download the right match and play it with playlists, liked songs, shuffle
 and repeat. Native GTK 4 / libadwaita app with media keys (MPRIS) and
 optional Discord "Listening to".
CONTROL
}

# Installed-Size for dpkg: the payload in KiB, rounded up.
installed_size_kb() {
  local dir="${1:?}"
  du -s --block-size=1024 --apparent-size "$dir" | cut -f1
}

# SQL that seeds a schema-v3 MusicApp database (the exact tables the old app's Room database has)
# with the given songs. Arguments: <schema json> <music dir> then title|artist|videoId|ext triples.
seed_sql() {
  local schema="${1:?}" music_dir="${2:?}"
  shift 2
  python3 - "$schema" "$music_dir" "$@" <<'PY'
import json, sys
schema, music_dir, songs = sys.argv[1], sys.argv[2], sys.argv[3:]
db = json.load(open(schema))["database"]
out = ["PRAGMA user_version = %d;" % db["version"]]
for e in db["entities"]:
    out.append(e["createSql"].replace("${TABLE_NAME}", e["tableName"]) + ";")
    for i in e.get("indices", []):
        out.append(i["createSql"].replace("${TABLE_NAME}", e["tableName"]) + ";")
out += [q + ";" for q in db.get("setupQueries", [])]
q = lambda s: "'" + s.replace("'", "''") + "'"
for n, spec in enumerate(songs, start=1):
    title, artist, vid, ext = spec.split("|")
    uri = "file:" + music_dir.rstrip("/") + "/" + vid + "." + ext
    out.append("INSERT INTO songs (title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat) "
               "VALUES (%s, %s, %s, %s, 30000, %d, NULL, %s);" % (q(title), q(artist), q(vid), q(uri), 1700000000000 + n, q(ext)))
print("\n".join(out))
PY
}

# The first X display number from <start> without a server (lock file or socket), for Xvfb.
free_display() {
  local n="${1:-90}" root="${2:-/tmp}"
  while [ -e "$root/.X${n}-lock" ] || [ -e "$root/.X11-unix/X${n}" ]; do n=$((n + 1)); done
  echo ":$n"
}

# A python3 that can import pyatspi (the system one; a setup-python or /usr/local build usually can't).
atspi_python() {
  local p
  for p in python3 /usr/bin/python3 /usr/bin/python3.13 /usr/bin/python3.12 /usr/bin/python3.11 /usr/bin/python3.10; do
    if command -v "$p" >/dev/null 2>&1 && "$p" -c 'import pyatspi' >/dev/null 2>&1; then
      command -v "$p"
      return 0
    fi
  done
  echo "atspi_python: no python3 with pyatspi (apt-get install python3-pyatspi)" >&2
  return 1
}

# Writes a short 16-bit mono WAV tone (stdlib only), for songs the smoke test can really play.
write_tone() {
  python3 - "${1:?}" "${2:-2}" <<'PY'
import math, struct, sys, wave
path, seconds = sys.argv[1], float(sys.argv[2])
rate = 8000
with wave.open(path, "wb") as w:
    w.setnchannels(1); w.setsampwidth(2); w.setframerate(rate)
    w.writeframes(b"".join(struct.pack("<h", int(3000 * math.sin(2 * math.pi * 440 * i / rate))) for i in range(int(seconds * rate))))
PY
}

# Lines of the app log that report an error (the log's level column is " ERROR ").
log_errors() {
  local file="${1:?}"
  [ -f "$file" ] || return 0
  grep ' ERROR ' "$file" || true
}

# Prints the platforms under runtimes/ other than <rid>, one per line: from a publish folder, or with
# "-" from a file listing on stdin (dpkg-deb -c, tar t). Nothing printed: only <rid>'s natives ship.
other_runtimes() {
  local src=$1 rid=$2
  if [ "$src" = "-" ]; then
    grep -o 'runtimes/[^/]*/' | sed 's|runtimes/||; s|/$||' | sort -u | grep -vx "$rid" || true
  elif [ -d "$src/runtimes" ]; then
    find "$src/runtimes" -mindepth 1 -maxdepth 1 -type d -printf '%f\n' | sort | grep -vx "$rid" || true
  fi
}

# Makes <dir> ready for the packages: creates it, removes this script's own earlier packages, and refuses
# (exit 1) a folder holding anything else, so nothing unrelated gets mixed into or shipped with a release.
prepare_output_dir() {
  local dir=$1 f others=()
  mkdir -p "$dir" || return 1
  for f in "$dir"/* "$dir"/.[!.]*; do
    [ -e "$f" ] || continue
    case "${f##*/}" in
      musicapp_*_amd64.deb | musicapp-*-1.x86_64.rpm | MusicApp-*-linux-x64.tar.gz) ;;
      *) others+=("${f##*/}") ;;
    esac
  done
  if [ ${#others[@]} -gt 0 ]; then
    echo "build-packages: $dir holds other files (${others[*]}); use an empty folder" >&2
    return 1
  fi
  rm -f "$dir"/musicapp_*_amd64.deb "$dir"/musicapp-*-1.x86_64.rpm "$dir"/MusicApp-*-linux-x64.tar.gz
}
