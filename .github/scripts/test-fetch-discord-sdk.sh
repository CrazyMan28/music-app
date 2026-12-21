#!/usr/bin/env bash
# Tests pick_aar from fetch-discord-sdk.sh: run with `bash .github/scripts/test-fetch-discord-sdk.sh`.
set -euo pipefail
FETCH_DISCORD_SDK_LIB_ONLY=1 source "$(dirname "$0")/fetch-discord-sdk.sh"

fail=0
check() { # name expected actual
  if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: expected '$2', got '$3'"; fail=1; fi
}

# Discord's SDK zip ships four Android builds; we want the plain release one (no Krisp noise filter).
zip_listing='discord_social_sdk/lib/debug/discord_partner_sdk_krisp.aar
discord_social_sdk/lib/debug/discord_partner_sdk.aar
discord_social_sdk/lib/release/discord_partner_sdk_krisp.aar
discord_social_sdk/lib/release/discord_partner_sdk.aar
discord_social_sdk/include/discordpp.h'
check "plain release build wins" "discord_social_sdk/lib/release/discord_partner_sdk.aar" "$(printf '%s\n' "$zip_listing" | pick_aar)"

check "falls back to the release Krisp build" "lib/release/discord_partner_sdk_krisp.aar" \
  "$(printf 'lib/debug/discord_partner_sdk_krisp.aar\nlib/release/discord_partner_sdk_krisp.aar\n' | pick_aar)"
check "a single aar is used as is" "x/discord_partner_sdk.aar" "$(printf 'x/discord_partner_sdk.aar\n' | pick_aar)"
check "nothing to pick" "" "$(printf 'readme.md\n' | pick_aar)"
exit $fail
