#!/usr/bin/env bash
# Runs the debug APK on the CI emulator: launches it in light and in dark mode, opens Settings,
# switches "Share what I'm listening to on Discord" on in a build without Discord's SDK, and fails
# if the app crashes anywhere. Screenshots go to $OUT for the PR.
set -euo pipefail

APK=${1:-app/build/outputs/apk/debug/app-debug.apk}
PKG=com.crazyman28.musicapp.debug
OUT=${OUT:-android-smoke}
mkdir -p "$OUT"

dump() { adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1 || true; adb shell cat /sdcard/ui.xml 2>/dev/null || true; }

# Center of the first node whose text starts with $1, or nothing.
# Never fails: under `set -e -o pipefail` a missing match must yield "" so callers can report it.
center_of() {
  { dump | tr '>' '\n' | grep "text=\"$1" | head -n1 | sed -E 's/.*bounds="\[([0-9]+),([0-9]+)\]\[([0-9]+),([0-9]+)\]".*/\1 \2 \3 \4/' |
    awk '{ printf "%d %d", ($1 + $3) / 2, ($2 + $4) / 2 }'; } 2>/dev/null || true
}

# The CI emulator's own apps (Pixel Launcher, System UI) sometimes stall and Android covers the
# screen with "<app> isn't responding". Wait it out; MusicApp's own ANR is never dismissed here,
# alive() and the logcat check report that.
dismiss_system_dialogs() {
  local screen xy
  for _ in $(seq 1 10); do
    screen=$(dump)
    printf '%s' "$screen" | grep -q "isn't responding" || return 0
    printf '%s' "$screen" | grep -q "MusicApp isn't responding" && return 0
    # Close the stalled system app (Pixel Launcher, System UI): with "Wait" it often stalls again at once.
    # Android restarts it; MusicApp stays in front.
    xy=$(center_of "Close app")
    [ -n "$xy" ] || xy=$(center_of "Wait")
    [ -n "$xy" ] || return 0
    echo "Dismissing a system dialog: $(printf '%s' "$screen" | grep -o "[^\"]*isn't responding" | head -n1)"
    # shellcheck disable=SC2086
    adb shell input tap $xy
    sleep 3
  done
}

# Taps the first label starting with $1. The emulator's own apps can stall and cover the screen at any
# moment, so look again for up to ~30 s, clearing such dialogs, before giving up.
tap_text() {
  local xy
  for _ in $(seq 1 10); do
    dismiss_system_dialogs
    xy=$(center_of "$1")
    if [ -n "$xy" ]; then
      # shellcheck disable=SC2086
      adb shell input tap $xy
      sleep 2
      return 0
    fi
    sleep 3
  done
  echo "Could not find \"$1\" on screen"
  return 1
}

# Scrolls down until text containing "$1" is on screen (anywhere in a label, not only its start).
on_screen() { dump | grep -q "text=\"[^\"]*$1"; }

# True when a label containing "$1" is centred in the top three quarters of the screen, i.e. not
# hidden under the bottom tab bar where a tap would hit the bar instead.
well_on_screen() {
  local height y
  height=$(adb shell wm size | grep -oE '[0-9]+x[0-9]+' | tail -n1 | cut -dx -f2)
  y=$({ dump | tr '>' '\n' | grep "text=\"[^\"]*$1" | head -n1 |
    sed -E 's/.*bounds="\[[0-9]+,([0-9]+)\]\[[0-9]+,([0-9]+)\]".*/\1 \2/' | awk '{ printf "%d", ($1 + $2) / 2 }'; } 2>/dev/null || true)
  [ -n "$y" ] && [ -n "$height" ] && [ "$y" -lt $((height * 3 / 4)) ]
}

scroll_to() {
  for _ in $(seq 1 15); do
    dismiss_system_dialogs
    well_on_screen "$1" && return 0
    adb shell input swipe 500 1500 500 600 300
    sleep 1
  done
  echo "Never scrolled to \"$1\""
  return 1
}

alive() {
  if [ -z "$(adb shell pidof "$PKG" | tr -d '\r')" ]; then
    echo "::error::MusicApp is not running after: $1"
    adb logcat -d | tail -300
    exit 1
  fi
}

# test-android-smoke.sh sources this file for the helpers above only.
if [ -n "${SMOKE_LIB_ONLY:-}" ]; then return 0; fi

adb install -r -g "$APK"
adb logcat -c

for mode in light dark; do
  if [ "$mode" = dark ]; then adb shell cmd uimode night yes; else adb shell cmd uimode night no; fi
  adb shell am force-stop "$PKG"
  adb shell am start -W -n "$PKG/com.crazyman28.musicapp.MainActivity"
  sleep 10
  alive "launch in $mode mode"
  adb exec-out screencap -p > "$OUT/android-library-$mode.png"

  tap_text "Settings"
  alive "opening Settings in $mode mode"
  # The row under the switch explains there's no SDK; scroll until it is on screen too.
  scroll_to "include Discord"
  adb exec-out screencap -p > "$OUT/android-settings-$mode.png"
done

# No SDK in this build: the section must say so, and switching sharing on must change nothing else.
on_screen "include Discord" || { echo "::error::Settings doesn't explain that this build has no Discord SDK"; exit 1; }
scroll_to "Share what I"
tap_text "Share what I"
sleep 3
alive "switching Discord sharing on without the SDK"
adb exec-out screencap -p > "$OUT/android-discord-without-sdk.png"

# Only MusicApp's own crashes count: the emulator's system apps crash now and then on their own.
if adb logcat -d | grep -A2 "FATAL EXCEPTION" | grep -q "Process: $PKG" || adb logcat -d | grep -q "ANR in $PKG"; then
  adb logcat -d | grep -A30 "FATAL EXCEPTION" | tail -60
  echo "::error::MusicApp crashed or froze during the smoke test"
  exit 1
fi
echo "Android smoke test passed"
