#!/usr/bin/env bash
# Runs the installed relay for real and checks it end to end with curl and openssl, tools that are
# independent of the code under test: the TLS certificate is accepted by OpenSSL and pins to the
# fingerprint the relay reports, `pair` works from a second process while `serve` runs, a pairing
# code works exactly once, and a paired device can use the API.
#
# Usage: smoke.sh <install dir>   (relay/build/install/musicapp-relay)
set -euo pipefail

install_dir="$(readlink -f "${1:?usage: $0 <install dir>}")"
relay="$install_dir/bin/musicapp-relay"
[ -x "$relay" ] || { echo "smoke: $relay is not executable" >&2; exit 1; }

data="$(mktemp -d)"
log="$data/serve.log"
pid=""
cleanup() {
  if [ -n "$pid" ]; then
    kill "$pid" 2> /dev/null || true
    wait "$pid" 2> /dev/null || true
  fi
  rm -rf "$data"
}
trap cleanup EXIT

fail() {
  echo "smoke FAILED: $*" >&2
  if [ -f "$log" ]; then grep -v '^Picked up' "$log" | tail -20 >&2; fi
  exit 1
}

# A free port: ask the kernel, then release it for the relay to take.
port="$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')"
base="https://127.0.0.1:$port"

"$relay" serve --data-dir "$data" --port "$port" --bind 127.0.0.1 --name "Smoke relay" --public-address "127.0.0.1:$port" > "$log" 2>&1 &
pid=$!

for _ in $(seq 1 60); do
  curl -sS --insecure -m 2 "$base/v1/info" > /dev/null 2>&1 && break
  kill -0 "$pid" 2> /dev/null || fail "the relay exited during start up"
  sleep 0.5
done

info="$(curl -sS --insecure -m 10 "$base/v1/info")" || fail "no answer from /v1/info"
echo "$info" | grep -q '"kind":"relay"' || fail "unexpected /v1/info: $info"
echo "$info" | grep -q '"protocol":1' || fail "unexpected protocol in /v1/info: $info"
echo "ok: /v1/info answers over TLS"

# The pin the app will check must be the SHA-256 of the certificate OpenSSL sees.
openssl_pin="$(echo | openssl s_client -connect "127.0.0.1:$port" 2> /dev/null | openssl x509 -outform DER | openssl dgst -sha256 -binary | openssl base64 -A | tr '+/' '-_' | tr -d '=')"
reported_pin="$(grep -o 'identity: *[A-Za-z0-9_-]*' "$log" | awk '{print $2}')"
[ -n "$openssl_pin" ] && [ "$openssl_pin" = "$reported_pin" ] || fail "certificate pin mismatch: openssl=$openssl_pin relay=$reported_pin"
echo "ok: the certificate OpenSSL sees matches the pin the relay reports"

# Plaintext must not be served at all.
if curl -sS -m 3 "http://127.0.0.1:$port/v1/info" > /dev/null 2>&1; then fail "the relay answered plain HTTP"; fi
echo "ok: no plaintext listener"

# Nothing but /v1/info and /v1/pair without a token.
status="$(curl -sS --insecure -m 10 -o /dev/null -w '%{http_code}' "$base/v1/changes")"
[ "$status" = "401" ] || fail "/v1/changes without a token returned $status"
echo "ok: the API requires a device token"

# Pair from a separate process while serve is running: they share the data directory.
pair_output="$("$relay" pair --data-dir "$data" 2> /dev/null)"
link="$(echo "$pair_output" | grep '^musicapp://pair' | head -1)"
[ -n "$link" ] || fail "pair printed no link"
token="$(echo "$link" | sed -n 's/.*[?&]t=\([^&]*\).*/\1/p')"
pair_body="{\"token\":\"$token\",\"deviceName\":\"smoke phone\",\"platform\":\"test\"}"
paired="$(curl -sS --insecure -m 10 -X POST "$base/v1/pair" -H 'Content-Type: application/json' -d "$pair_body")" || fail "pairing request failed"
device_token="$(echo "$paired" | sed -n 's/.*"deviceToken":"\([^"]*\)".*/\1/p')"
[ -n "$device_token" ] || fail "pairing returned no device token: $paired"
echo "ok: a code from 'pair' (another process) pairs a device"

reuse="$(curl -sS --insecure -m 10 -o /dev/null -w '%{http_code}' -X POST "$base/v1/pair" -H 'Content-Type: application/json' -d "$pair_body")"
[ "$reuse" = "401" ] || fail "a pairing code worked twice (HTTP $reuse)"
echo "ok: a pairing code works once"

authed="$(curl -sS --insecure -m 10 -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $device_token" "$base/v1/changes")"
[ "$authed" = "200" ] || fail "the paired device could not use the API (HTTP $authed)"
echo "ok: the paired device can use the API"

"$relay" devices --data-dir "$data" 2> /dev/null | grep -q 'smoke phone' || fail "'devices' does not list the paired device"
echo "ok: 'devices' lists it"

echo "relay smoke test passed"
