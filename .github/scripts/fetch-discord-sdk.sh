#!/usr/bin/env bash
# Puts Discord's Social SDK for Android in reach of the build when this repository has access to it.
# The SDK can't be committed to this public repository, so it lives in a private one (see
# docs/discord-setup.md). Without the token the build simply has no Discord on Android.
#
# Needs DISCORD_SDK_TOKEN (a fine-grained token with read access to that repository) and optionally
# DISCORD_SDK_REPO (owner/name). Writes DISCORD_SOCIAL_SDK_AAR to $GITHUB_ENV when it finds the SDK.
set -euo pipefail

# Reads paths on stdin and prints the Discord Android .aar to build with: Discord's SDK zip ships
# debug and release builds, each with and without the Krisp noise filter. Prefer the plain release
# one (the Krisp build is larger and its Prefab package has another name).
pick_aar() {
  grep -iE '(discord.*partner.*sdk|discord_partner_sdk)[^/]*\.aar$' |
    awk '{ score = 0; if ($0 ~ /release/) score += 2; if (tolower($0) !~ /krisp/) score += 1; print score "\t" $0 }' |
    sort -t "$(printf '\t')" -k1,1nr -s | head -1 | cut -f2- || true
}

# Sourced by test-fetch-discord-sdk.sh for its helper functions only.
if [ -n "${FETCH_DISCORD_SDK_LIB_ONLY:-}" ]; then
  return 0
fi

if [ -z "${DISCORD_SDK_TOKEN:-}" ]; then
  echo "No DISCORD_SDK_TOKEN secret: building without Discord's Android SDK."
  exit 0
fi
repo=${DISCORD_SDK_REPO:-CrazyMan28/discord-social-sdk}
dir=$RUNNER_TEMP/discord-social-sdk
rm -rf "$dir"
git -c "http.extraheader=Authorization: Basic $(printf 'x-access-token:%s' "$DISCORD_SDK_TOKEN" | base64 -w0)" \
  clone --depth 1 "https://github.com/$repo.git" "$dir"

find_aar() { find "$1" -iname '*.aar' 2>/dev/null | pick_aar; }

# 1. The .aar committed to the repository (it is well under GitHub's 100 MB file limit).
aar=$(find_aar "$dir")

# 2. Otherwise a zip in the repository, or the .aar / Discord's full SDK zip (752 MB, too big to
#    commit) attached to the repository's latest release.
if [ -z "$aar" ]; then
  zip=$(find "$dir" -name '*.zip' | head -1)
  if [ -z "$zip" ]; then
    api="https://api.github.com/repos/$repo/releases/latest"
    asset=$(curl -fsSL -H "Authorization: Bearer $DISCORD_SDK_TOKEN" -H "Accept: application/vnd.github+json" "$api" |
      python3 -c 'import json,sys; a=[x for x in json.load(sys.stdin).get("assets",[]) if x["name"].endswith((".aar",".zip"))]; print(a[0]["url"], a[0]["name"]) if a else None' || true)
    if [ -n "$asset" ]; then
      url=${asset%% *}; name=${asset#* }
      echo "Downloading $name from the latest release of $repo"
      curl -fsSL -H "Authorization: Bearer $DISCORD_SDK_TOKEN" -H "Accept: application/octet-stream" -o "$dir/$name" "$url"
      case "$name" in *.aar) aar="$dir/$name" ;; *.zip) zip="$dir/$name" ;; esac
    fi
  fi
  if [ -z "$aar" ] && [ -n "$zip" ]; then
    # Only the Android .aar is needed; don't unpack the other platforms.
    inner=$(unzip -Z1 "$zip" | pick_aar)
    if [ -n "$inner" ]; then
      unzip -q -o "$zip" "$inner" -d "$dir/unzipped"
      aar=$(find_aar "$dir/unzipped")
    fi
  fi
fi
if [ -z "$aar" ]; then
  echo "::error::Found no Discord Android SDK (.aar) in $repo: commit discord_partner_sdk.aar, or attach it or the SDK zip to a release"
  exit 1
fi
echo "Using Discord's Android SDK from $repo: ${aar#"$dir"/}"
# What the native build will find (the Prefab package name and ABIs) - handy when CMake can't.
unzip -Z1 "$aar" | grep -E '^prefab/' | grep -vE '/$' | head -40 || true
echo "DISCORD_SOCIAL_SDK_AAR=$aar" >> "$GITHUB_ENV"
