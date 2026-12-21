#!/usr/bin/env bash
# Checks the Linux build outputs for the failures that have actually bitten us.
#
# Usage: verify-packages.sh <main-release directory>   (desktopApp/build/compose/binaries/main-release)
set -euo pipefail

root="$(readlink -f "${1:?usage: $0 <main-release directory>}")"
app="$root/app/MusicApp"
failures=0

fail() { echo "FAIL: $*" >&2; failures=$((failures + 1)); }
pass() { echo "ok:   $*"; }
check() { # check <description> <command...>
  local description="$1"; shift
  if "$@" > /dev/null 2>&1; then pass "$description"; else fail "$description"; fi
}

# --- bundled runtime -------------------------------------------------------------------------
# jlink only ships modules it is told about; a missing one fails at runtime, not at build time.
for module in jdk.crypto.ec java.naming java.logging java.net.http java.prefs jdk.dynalink jdk.jfr; do
  check "runtime contains $module" grep -q "MODULES=.*\"[^\"]*\b$module\b" "$app/lib/runtime/release"
done

# --- launcher config (same guards as the Windows job) -----------------------------------------
cfg="$app/lib/app/MusicApp.cfg"
if grep -q 'navigation-compose-jvmstubs' "$cfg"; then fail "launcher config contains the Android/common navigation stub"; else pass "no navigation stub in launcher config"; fi
check "launcher config has the Swing coroutine dispatcher" grep -q 'kotlinx-coroutines-swing' "$cfg"

# --- branding -----------------------------------------------------------------------------------
# jpackage copies nativeDistributions.linux.iconFile here; both menu entries point at this path.
check "app image ships the MusicApp icon" test -s "$app/lib/MusicApp.png"
here="$(cd "$(dirname "$0")" && pwd)"
check "menu entry uses the MusicApp icon" grep -qx 'Icon=/opt/musicapp/lib/MusicApp.png' "$here/musicapp.desktop"

# --- .deb ---------------------------------------------------------------------------------------
shopt -s nullglob
debs=("$root"/deb/*.deb)
[ ${#debs[@]} -eq 1 ] || fail "expected exactly one .deb, found ${#debs[@]}"
if [ ${#debs[@]} -ge 1 ]; then
  deb="${debs[0]}"
  depends="$(dpkg-deb -f "$deb" Depends)"
  echo "$depends" | grep -q 'libvlc5' && pass "deb depends on libvlc5" || fail "deb does not depend on libvlc5"
  echo "$depends" | grep -q 'vlc-plugin-base' && pass "deb depends on vlc-plugin-base" || fail "deb does not depend on vlc-plugin-base"
  # Every t64 name must be paired with its pre-t64 alternative, or Debian 12 / Ubuntu 22.04 can't install it.
  bare_t64="$(echo "$depends" | tr ',' '\n' | sed 's/^ *//' | grep 't64' | grep -v '|' || true)"
  [ -z "$bare_t64" ] && pass "deb has no t64-only dependency" || fail "deb has t64-only dependencies: $bare_t64"
  check "deb ships the launcher" bash -c "dpkg-deb -c '$deb' | grep -q ' ./opt/musicapp/bin/MusicApp\$'"
  check "deb ships the icon" bash -c "dpkg-deb -c '$deb' | grep -q ' ./opt/musicapp/lib/MusicApp.png\$'"
fi

# --- .rpm ---------------------------------------------------------------------------------------
rpms=("$root"/rpm/*.rpm)
[ ${#rpms[@]} -eq 1 ] || fail "expected exactly one .rpm, found ${#rpms[@]}"
if [ ${#rpms[@]} -ge 1 ]; then
  rpmfile="${rpms[0]}"
  requires="$(rpm -qpR "$rpmfile")"
  for capability in 'libX11.so.6()(64bit)' 'libXtst.so.6()(64bit)' 'libfreetype.so.6()(64bit)' 'libGL.so.1()(64bit)'; do
    echo "$requires" | grep -qF "$capability" && pass "rpm requires $capability" || fail "rpm does not require $capability"
  done
  # VLC must stay a weak dependency: on Fedora it is only in RPM Fusion, a hard Requires would block dnf.
  [ "$(rpm -qp --recommends "$rpmfile")" = "vlc" ] && pass "rpm recommends vlc" || fail "rpm does not recommend vlc"
  echo "$requires" | grep -qx 'vlc' && fail "rpm hard-requires vlc" || pass "rpm does not hard-require vlc"
  listing="$(rpm -qpl "$rpmfile")"
  for path in /opt/musicapp/bin/MusicApp /opt/musicapp/lib/MusicApp.png /usr/bin/musicapp /usr/share/applications/musicapp.desktop; do
    echo "$listing" | grep -qx "$path" && pass "rpm ships $path" || fail "rpm does not ship $path"
  done
fi

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed" >&2
  exit 1
fi
echo "all Linux package checks passed"
