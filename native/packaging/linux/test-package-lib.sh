#!/usr/bin/env bash
# Tests package-lib.sh: `bash native/packaging/linux/test-package-lib.sh`.
set -uo pipefail
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../../.." && pwd)
# shellcheck source=package-lib.sh
. "$here/package-lib.sh"
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
fail=0
check() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: expected '$2', got '$3'"; fail=1; fi; }

printf '<Project>\n  <PropertyGroup>\n    <Version>1.2.3</Version>\n  </PropertyGroup>\n</Project>\n' > "$tmp/ok.props"
check "reads the version" "1.2.3" "$(read_version "$tmp/ok.props")"
printf '<Project><Version>1.2</Version></Project>\n' > "$tmp/bad.props"
check "rejects a version that is not MAJOR.MINOR.PATCH" "1" "$(read_version "$tmp/bad.props" >/dev/null 2>&1; echo $?)"
check "the repo's version is readable" "0" "$(read_version "$repo/native/Directory.Build.props" >/dev/null; echo $?)"

printf '<releases><release version="1.2.3" date="x"/></releases>\n' > "$tmp/m.xml"
check "a matching AppStream release passes" "0" "$(check_metainfo_release "$tmp/m.xml" 1.2.3; echo $?)"
check "a missing AppStream release fails" "1" "$(check_metainfo_release "$tmp/m.xml" 1.2.4 2>/dev/null; echo $?)"
check "the repo's metainfo has a release for the repo's version" "0" \
  "$(check_metainfo_release "$repo/native/src/MusicApp.Linux/data/io.github.crazyman28.MusicApp.metainfo.xml" "$(read_version "$repo/native/Directory.Build.props")"; echo $?)"

control=$(deb_control 1.2.3 4567)
check "control names the package like the old one" "Package: musicapp" "$(grep '^Package:' <<<"$control")"
check "control carries the version" "Version: 1.2.3" "$(grep '^Version:' <<<"$control")"
check "control carries the size" "Installed-Size: 4567" "$(grep '^Installed-Size:' <<<"$control")"
check "control needs libadwaita 1.5" "1" "$(grep -c 'libadwaita-1-0 (>= 1.5)' <<<"$control")"
check "control needs GStreamer's AAC/M4A decoder" "1" "$(grep -c 'gstreamer1.0-libav' <<<"$control")"
check "control does not need VLC any more" "0" "$(grep -c vlc <<<"$control")"
check "control needs libgomp for the on-device AI (llama.cpp)" "1" "$(grep '^Depends:' <<<"$control" | grep -c 'libgomp1')"
check "the rpm needs libgomp too" "1" "$(grep -c '^Requires: *libgomp' "$here/musicapp.spec")"
check "control recommends pactl, for pausing when headphones are unplugged" "1" "$(grep '^Recommends:' <<<"$control" | grep -c pulseaudio-utils)"
check "the rpm recommends pactl too" "1" "$(grep -c '^Recommends: *pulseaudio-utils' "$here/musicapp.spec")"
check "control description lines are indented" "0" "$(sed -n '/^Description:/,$p' <<<"$control" | tail -n +2 | grep -vc '^ ')"
if command -v dpkg-deb >/dev/null; then
  mkdir -p "$tmp/pkg/DEBIAN" "$tmp/pkg/opt/x" && echo hi > "$tmp/pkg/opt/x/f"
  deb_control 1.2.3 1 > "$tmp/pkg/DEBIAN/control"
  check "dpkg-deb accepts the control file" "0" "$(dpkg-deb --root-owner-group -b "$tmp/pkg" "$tmp/t.deb" >/dev/null 2>&1; echo $?)"
fi

mkdir -p "$tmp/size" && head -c 5000 /dev/zero > "$tmp/size/a"
check "installed size rounds up to KiB" "5" "$(installed_size_kb "$tmp/size/a")"

if command -v sqlite3 >/dev/null; then
  seed_sql "$repo/shared/schemas/com.crazyman28.musicapp.data.db.AppDatabase/3.json" /m "Song O'Neil|Art|v1|wav" "Two|B|v2|opus" | sqlite3 "$tmp/db"
  check "seeded songs" "2" "$(sqlite3 "$tmp/db" 'select count(*) from songs')"
  check "quotes in titles survive" "Song O'Neil" "$(sqlite3 "$tmp/db" 'select title from songs where id=1')"
  check "localUri is the old app's file: URI" "file:/m/v2.opus" "$(sqlite3 "$tmp/db" 'select localUri from songs where id=2')"
  check "schema version 3" "3" "$(sqlite3 "$tmp/db" 'pragma user_version')"
  check "Room identity hash is the v3 one" "14d475210d0dd93460ba920c51391b58" "$(sqlite3 "$tmp/db" 'select identity_hash from room_master_table')"
  check "every v3 table exists" "11" "$(sqlite3 "$tmp/db" "select count(*) from sqlite_master where type='table' and name not like 'sqlite_%'")"
fi

mkdir -p "$tmp/.X11-unix" && touch "$tmp/.X90-lock" "$tmp/.X11-unix/X91"
check "free display skips locked and socketed displays" ":92" "$(free_display 90 "$tmp")"
check "a display with no server is free" ":95" "$(free_display 95 "$tmp")"

write_tone "$tmp/t.wav" 0.5
check "tone is a RIFF/WAVE file" "RIFF" "$(head -c 4 "$tmp/t.wav")"
check "tone has the asked length" "8044" "$(stat -c %s "$tmp/t.wav")"

printf '2026-01-01 10:00:00.000 INFO fine\n2026-01-01 10:00:01.000 ERROR Unhandled exception\n2026-01-01 10:00:02.000 WARN meh\n' > "$tmp/app.log"
check "log errors finds ERROR lines only" "1" "$(log_errors "$tmp/app.log" | wc -l)"
check "a missing log has no errors" "" "$(log_errors "$tmp/none.log")"
# Native runtimes: only the package's own platform ships.
mkdir -p "$tmp/pub/runtimes/linux-x64/native/avx2" && touch "$tmp/pub/runtimes/linux-x64/native/avx2/libllama.so"
check "only linux-x64 runtimes pass" "0" "$(other_runtimes "$tmp/pub" linux-x64 | wc -l)"
mkdir -p "$tmp/pub/runtimes/osx-arm64/native" "$tmp/pub/runtimes/linux-musl-x64/native"
check "other platforms' runtimes are listed" "linux-musl-x64 osx-arm64" "$(other_runtimes "$tmp/pub" linux-x64 | sort | xargs)"
check "a .deb listing is checked the same way" "win-x64" \
  "$(printf './opt/musicapp/runtimes/linux-x64/native/libllama.so\n./opt/musicapp/runtimes/win-x64/native/llama.dll\n' | other_runtimes - linux-x64)"

# Output folder: refuses a folder with other files, replaces only its own old packages.
mkdir -p "$tmp/out1" && touch "$tmp/out1/musicapp_0.1.0_amd64.deb" "$tmp/out1/musicapp-0.1.0-1.x86_64.rpm" "$tmp/out1/MusicApp-0.1.0-linux-x64.tar.gz"
check "an output folder with only old packages is accepted" "0" "$(prepare_output_dir "$tmp/out1" 2>/dev/null; echo $?)"
check "and the old packages are removed" "0" "$(find "$tmp/out1" -mindepth 1 -maxdepth 1 | wc -l)"
mkdir -p "$tmp/out2/g" && touch "$tmp/out2/g.nupkg"
check "an output folder with other files is refused" "1" "$(prepare_output_dir "$tmp/out2" 2>/dev/null; echo $?)"
check "and they are left alone" "2" "$(find "$tmp/out2" -mindepth 1 -maxdepth 1 | wc -l)"
check "a new output folder is created" "0" "$(prepare_output_dir "$tmp/out3/sub" 2>/dev/null; echo $?; )"
exit $fail
