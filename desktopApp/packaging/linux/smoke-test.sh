#!/usr/bin/env bash
# Starts the packaged app under a virtual display and waits for it to create its database in the
# XDG data directory. That proves the bundled runtime boots, the Linux paths are used, and the
# bundled SQLite native library loads, without needing a GPU, a real display or VLC.
#
# It also switches on "host sync on this computer" before launch and checks the embedded hub answers
# over TLS: the hub's server stack (Netty, the self-signed ECDSA certificate) must work in the trimmed
# runtime image, which only contains the modules listed in desktopApp/build.gradle.kts.
#
# Usage: smoke-test.sh <app image directory>   (.../main-release/app/MusicApp)
set -euo pipefail

app="$(readlink -f "${1:?usage: $0 <app image directory>}")"
home="$(mktemp -d)"
log="$home/app.log"
pid=""

cleanup() {
  if [ -n "$pid" ]; then kill -TERM -- "-$pid" 2> /dev/null || true; fi
  rm -rf "$home"
}
trap cleanup EXIT

# The JVM takes user.home from the passwd entry, not $HOME, so it has to be set explicitly.
# Append rather than replace: the environment may already use JAVA_TOOL_OPTIONS (e.g. proxy settings).
export JAVA_TOOL_OPTIONS="${JAVA_TOOL_OPTIONS:-} -Duser.home=$home"
unset XDG_DATA_HOME

# java.util.prefs keeps the app's settings here on Linux; this is the switch the Sync screen flips.
prefs="$home/.java/.userPrefs/com/crazyman28/musicapp"
mkdir -p "$prefs"
cat > "$prefs/prefs.xml" << 'XML'
<?xml version="1.0" encoding="UTF-8" standalone="no"?>
<!DOCTYPE map SYSTEM "http://java.sun.com/dtd/preferences.dtd">
<map MAP_XML_VERSION="1.0">
  <entry key="sync_host_enabled" value="true"/>
</map>
XML

setsid xvfb-run -a "$app/bin/MusicApp" > "$log" 2>&1 &
pid=$!

db="$home/.local/share/musicapp/music-app.db"
db_seen=""
for _ in $(seq 1 90); do
  if [ -f "$db" ] && [ -z "$db_seen" ]; then
    db_seen=1
    echo "ok: the app started and created $db"
    ls -ld "$home/.local/share/musicapp" "$home/.local/share/musicapp/secrets" 2> /dev/null || true
  fi
  if [ -n "$db_seen" ]; then
    info="$(curl -sS --insecure -m 3 https://127.0.0.1:8443/v1/info 2> /dev/null || true)"
    if echo "$info" | grep -q '"kind":"pc"'; then
      echo "ok: the embedded sync hub answers over TLS: $info"
      status="$(curl -sS --insecure -m 3 -o /dev/null -w '%{http_code}' https://127.0.0.1:8443/v1/changes 2> /dev/null || true)"
      [ "$status" = "401" ] || { echo "smoke test FAILED: /v1/changes without a token returned $status" >&2; exit 1; }
      echo "ok: the hub's API requires a device token"
      echo "smoke test passed"
      exit 0
    fi
  fi
  if ! kill -0 "$pid" 2> /dev/null; then
    echo "smoke test FAILED: the app exited before it was ready" >&2
    grep -v '^Picked up' "$log" | tail -30 >&2
    exit 1
  fi
  sleep 1
done

if [ -z "$db_seen" ]; then echo "smoke test FAILED: no database after 90 seconds" >&2; else echo "smoke test FAILED: the app created its database but the sync hub never answered on 127.0.0.1:8443" >&2; fi
grep -v '^Picked up' "$log" | tail -30 >&2
exit 1
