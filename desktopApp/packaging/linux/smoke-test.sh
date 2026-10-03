#!/usr/bin/env bash
# Starts the packaged app under a virtual display and waits for it to create its database in the
# XDG data directory. That proves the bundled runtime boots, the Linux paths are used, and the
# bundled SQLite native library loads, without needing a GPU, a real display or VLC.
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

setsid xvfb-run -a "$app/bin/MusicApp" > "$log" 2>&1 &
pid=$!

db="$home/.local/share/musicapp/music-app.db"
for _ in $(seq 1 60); do
  if [ -f "$db" ]; then
    echo "smoke test passed: app started and created $db"
    ls -ld "$home/.local/share/musicapp" "$home/.local/share/musicapp/secrets" 2> /dev/null || true
    exit 0
  fi
  if ! kill -0 "$pid" 2> /dev/null; then
    echo "smoke test FAILED: the app exited before creating its database" >&2
    grep -v '^Picked up' "$log" | tail -30 >&2
    exit 1
  fi
  sleep 1
done

echo "smoke test FAILED: no database after 60 seconds" >&2
grep -v '^Picked up' "$log" | tail -30 >&2
exit 1
