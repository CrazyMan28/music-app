#!/usr/bin/env bash
# Puts Discord's Social SDK for Android in reach of the build when this repository has access to it.
# The SDK can't be committed to this public repository, so it lives in a private one (see
# docs/discord-setup.md). Without the token the build simply has no Discord on Android.
#
# Needs DISCORD_SDK_TOKEN (a fine-grained token with read access to that repository) and optionally
# DISCORD_SDK_REPO (owner/name). Writes DISCORD_SOCIAL_SDK_AAR to $GITHUB_ENV when it finds the SDK.
set -euo pipefail

if [ -z "${DISCORD_SDK_TOKEN:-}" ]; then
  echo "No DISCORD_SDK_TOKEN secret: building without Discord's Android SDK."
  exit 0
fi
repo=${DISCORD_SDK_REPO:-CrazyMan28/discord-social-sdk}
dir=$RUNNER_TEMP/discord-social-sdk
rm -rf "$dir"
git -c "http.extraheader=Authorization: Basic $(printf 'x-access-token:%s' "$DISCORD_SDK_TOKEN" | base64 -w0)" \
  clone --depth 1 "https://github.com/$repo.git" "$dir"

# Either the .aar itself or Discord's download zip with it inside.
aar=$(find "$dir" -name 'discord_partner_sdk.aar' | head -1)
if [ -z "$aar" ]; then
  zip=$(find "$dir" -name '*.zip' | head -1)
  if [ -n "$zip" ]; then
    unzip -q -o "$zip" -d "$dir/unzipped"
    aar=$(find "$dir/unzipped" -name 'discord_partner_sdk.aar' | head -1)
  fi
fi
if [ -z "$aar" ]; then
  echo "::error::$repo has no discord_partner_sdk.aar (or a zip containing it)"
  exit 1
fi
echo "Using Discord's Android SDK from $repo"
echo "DISCORD_SOCIAL_SDK_AAR=$aar" >> "$GITHUB_ENV"
