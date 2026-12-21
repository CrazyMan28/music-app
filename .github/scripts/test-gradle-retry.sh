#!/usr/bin/env bash
# Tests gradle-retry.sh with a fake gradlew: `bash .github/scripts/test-gradle-retry.sh`.
set -uo pipefail
here=$(cd "$(dirname "$0")" && pwd)
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT
fail=0
check() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: expected '$2', got '$3'"; fail=1; fi; }

# Fake gradlew: logs its arguments, then plays the next scripted outcome.
cat > "$tmp/gradlew" <<'FAKE'
#!/usr/bin/env bash
echo "$*" >> "$CALLS"
n=$(wc -l < "$CALLS")
outcome=$(sed -n "${n}p" "$OUTCOMES")
case "$outcome" in
  ok) echo "BUILD SUCCESSFUL"; exit 0 ;;
  plugin) echo "org.gradle.api.plugins.UnknownPluginException: Plugin [id: 'org.jetbrains.kotlin.multiplatform'] was not found"; exit 1 ;;
  compile) echo "e: file:///x.kt:1:1 Unresolved reference 'foo'."; exit 1 ;;
esac
FAKE
chmod +x "$tmp/gradlew"
run() { : > "$tmp/calls"; printf '%s\n' "$@" > "$tmp/outcomes"; CALLS="$tmp/calls" OUTCOMES="$tmp/outcomes" GRADLEW="$tmp/gradlew" RETRY_DELAY=0 bash "$here/gradle-retry.sh" :app:assembleDebug >/dev/null 2>&1; echo $?; }

check "a passing build runs once" "0 1" "$(run ok) $(wc -l < "$tmp/calls")"
check "a plugin download failure is retried with refreshed dependencies" "0 2" "$(run plugin ok) $(wc -l < "$tmp/calls")"
check "the retry refreshes dependencies" ":app:assembleDebug --refresh-dependencies" "$(sed -n 2p "$tmp/calls")"
check "a real compile error is not retried" "1 1" "$(run compile ok) $(wc -l < "$tmp/calls")"
check "it gives up after one retry" "1 2" "$(run plugin plugin ok) $(wc -l < "$tmp/calls")"
exit $fail
