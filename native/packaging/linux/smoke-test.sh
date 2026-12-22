#!/usr/bin/env bash
# Smoke test of the installed (or unpacked) Linux app, the way a user meets it after an upgrade:
# a data folder that already holds the old app's schema-v3 library with 2 songs, opened by the
# new app under a virtual display. Checks, through the accessibility tree, that the Library lists
# both songs, that one plays (MPRIS reports it), and that Settings has the Discord switch; then that
# the app is still running and logged no errors. Screenshots land in $SMOKE_OUT.
#
# Usage: smoke-test.sh [path to musicapp]        (default: /usr/bin/musicapp)
# Needs: Xvfb, dbus-daemon (dbus-run-session), at-spi2-core, python3-pyatspi, sqlite3, xdotool,
#        imagemagick (screenshots), libglib2.0-bin (gdbus), GStreamer base plugins.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
# shellcheck source=package-lib.sh
. "$here/package-lib.sh"

app="$(readlink -f "${1:-/usr/bin/musicapp}")"
[ -x "$app" ] || { echo "smoke: $app is not an executable" >&2; exit 1; }
out="$(mkdir -p "${SMOKE_OUT:-$PWD/smoke-artifacts}" && cd "${SMOKE_OUT:-$PWD/smoke-artifacts}" && pwd)"
py="$(atspi_python)"

work="$(mktemp -d)"
data="$work/data"
mkdir -p "$data/music"
songs=("Smoke Song One" "Smoke Song Two")
write_tone "$data/music/smoke1.wav" 30
write_tone "$data/music/smoke2.wav" 30
seed_sql "$repo/shared/schemas/com.crazyman28.musicapp.data.db.AppDatabase/3.json" "$data/music" \
  "${songs[0]}|Smoke Artist|smoke1|wav" "${songs[1]}|Smoke Artist|smoke2|wav" | sqlite3 "$data/music-app.db"
echo "smoke: seeded $(sqlite3 "$data/music-app.db" 'select count(*) from songs') songs into $data/music-app.db"

display="$(free_display 90)"
Xvfb "$display" -screen 0 1280x800x24 -nolisten tcp >"$work/xvfb.log" 2>&1 &
xvfb_pid=$!
# shellcheck disable=SC2317,SC2329  # called by the EXIT trap
cleanup() {
  kill "$xvfb_pid" 2>/dev/null || true
  cp "$data/logs/musicapp.log" "$out/musicapp.log" 2>/dev/null || true
  rm -rf "$work"
}
trap cleanup EXIT
for _ in $(seq 50); do [ -e "/tmp/.X11-unix/X${display#:}" ] && break; sleep 0.1; done

# One private session bus for the app, MPRIS and the accessibility bus (auto-started by at-spi2-core).
export DISPLAY="$display" MUSICAPP_DATA_DIR="$data" MUSICAPP_AUDIO_SINK="fakesink sync=true"
export NO_AT_BRIDGE=0 GTK_A11Y=atspi GDK_BACKEND=x11 XDG_RUNTIME_DIR="$work/run"
mkdir -p "$XDG_RUNTIME_DIR" && chmod 0700 "$XDG_RUNTIME_DIR"
status=0
# shellcheck disable=SC2016  # the inner script gets its values as $0..$5
dbus-run-session -- bash -c '
  set -u
  "$0" >"$1/app-stdout.log" 2>&1 &
  app_pid=$!
  "$2" "$3/smoke_check.py" --pid "$app_pid" --songs "$4" "$5" --shots "$1"
  rc=$?
  if ! kill -0 "$app_pid" 2>/dev/null; then echo "smoke: FAIL the app is no longer running"; rc=1; fi
  kill "$app_pid" 2>/dev/null; wait "$app_pid" 2>/dev/null
  exit $rc
' "$app" "$out" "$py" "$here" "${songs[0]}" "${songs[1]}" || status=$?

errors="$(log_errors "$data/logs/musicapp.log")"
if [ -n "$errors" ]; then
  echo "smoke: FAIL the app logged errors:"
  echo "$errors"
  status=1
fi
if [ "$(sqlite3 "$data/music-app.db" 'select count(*) from songs')" != "2" ]; then
  echo "smoke: FAIL the library no longer has its 2 songs"
  status=1
fi
[ "$status" -eq 0 ] && echo "smoke: PASS (screenshots and log in $out)" || echo "smoke: FAILED (see $out)"
exit "$status"
