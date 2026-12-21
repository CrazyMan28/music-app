#!/usr/bin/env bash
# Runs ./gradlew "$@"; if it fails because a plugin or dependency couldn't be downloaded, retries
# once with --refresh-dependencies. GitHub runners occasionally fail to reach the plugin portal,
# and Gradle then caches the miss (which setup-gradle restores), so a plain retry fails again.
# Real build failures (compile errors, tests) are never retried.
set -uo pipefail

gradlew=${GRADLEW:-./gradlew}
log=$(mktemp)
trap 'rm -f "$log"' EXIT

"$gradlew" "$@" 2>&1 | tee "$log"
status=${PIPESTATUS[0]}
[ "$status" -eq 0 ] && exit 0

if grep -qE 'UnknownPluginException|Could not resolve|Could not GET|Could not HEAD|Connection reset|Read timed out|Connect timed out' "$log"; then
  echo "::warning::Gradle couldn't download a plugin or dependency; retrying once with --refresh-dependencies"
  sleep "${RETRY_DELAY:-20}"
  "$gradlew" "$@" --refresh-dependencies
  exit $?
fi
exit "$status"
