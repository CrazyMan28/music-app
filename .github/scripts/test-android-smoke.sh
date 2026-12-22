#!/usr/bin/env bash
# Tests android-smoke.sh's helpers against a fake adb: `bash .github/scripts/test-android-smoke.sh`.
set -euo pipefail
SMOKE_LIB_ONLY=1 source "$(dirname "$0")/android-smoke.sh"

SCREEN=""; TAPS=""
adb() { # fake: `shell cat` prints $SCREEN, `shell input tap x y` is recorded
  case "$*" in
    "shell cat /sdcard/ui.xml") printf '%s' "$SCREEN" ;;
    "shell input tap "*) local a="$*"; TAPS="$TAPS|${a#shell input tap }"; SCREEN="$AFTER_TAP" ;;
  esac
}
sleep() { :; }

fail=0
check() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: expected '$2', got '$3'"; fail=1; fi; }

launcher_anr='<node text="Pixel Launcher isn'"'"'t responding" bounds="[70,1060][1010,1140]"><node text="Close app" bounds="[70,1180][1010,1290]"><node text="Wait" bounds="[70,1300][1010,1420]">'
app='<node text="Settings" bounds="[860,2200][1000,2320]">'

SCREEN="$launcher_anr$app"; AFTER_TAP="$app"; TAPS=""
dismiss_system_dialogs
check "a stalled system app's dialog is closed (Wait lets it stall again)" "|540 1235" "$TAPS"

SCREEN="$app"; AFTER_TAP="$app"; TAPS=""
dismiss_system_dialogs
check "nothing to dismiss: no taps" "" "$TAPS"

SCREEN='<node text="MusicApp isn'"'"'t responding" bounds="[0,0][10,10]"><node text="Wait" bounds="[0,20][10,30]">'; TAPS=""
dismiss_system_dialogs
check "MusicApp's own ANR is never hidden" "" "$TAPS"

SCREEN="$launcher_anr$app"; AFTER_TAP="$app"; TAPS=""
tap_text "Settings" >/dev/null
check "tap_text clears a system dialog first" "|540 1235|930 2260" "$TAPS"

# A label that only shows up a moment later (the dialog came back, the screen was redrawing) is looked for again.
SCREEN='<node text="Library" bounds="[0,0][10,10]">'; AFTER_TAP="$app"; TAPS=""
sleep() { SCREEN="$app"; }
tap_text "Settings" >/dev/null
check "tap_text looks again until the label shows" "|930 2260" "$TAPS"
sleep() { :; }
SCREEN='<node text="Library" bounds="[0,0][10,10]">'; TAPS=""
check "tap_text gives up when the label never shows" "1" "$(tap_text "Settings" >/dev/null; echo $?)"
# scroll_to must not stop while the target is still hidden under the bottom tab bar.
SWIPES=0
adb() {
  case "$*" in
    "shell cat /sdcard/ui.xml") printf '%s' "$SCREEN" ;;
    "shell wm size") echo "Physical size: 1080x2400" ;;
    "shell input swipe "*) SWIPES=$((SWIPES + 1)); SCREEN="$AFTER_SWIPE" ;;
  esac
}
SCREEN='<node text="Share what I'"'"'m listening to on Discord" bounds="[220,2180][900,2240]"><node text="Settings" bounds="[860,2200][1000,2320]">'
AFTER_SWIPE='<node text="Share what I'"'"'m listening to on Discord" bounds="[220,1180][900,1240]">'
scroll_to "Share what I" >/dev/null
check "scroll_to keeps scrolling while the target is behind the tab bar" "1" "$SWIPES"

SWIPES=0; SCREEN="$AFTER_SWIPE"
scroll_to "Share what I" >/dev/null
check "scroll_to stops at once when the target is well on screen" "0" "$SWIPES"
exit $fail
