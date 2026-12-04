#!/usr/bin/env bash
# Tests relay/install.sh against a fake GitHub API on localhost, using the real relay tarball: which
# release it picks, that the download is verified, that a private repository needs the token, that an
# upgrade is an atomic switch that keeps older builds for a rollback, and that uninstall removes only
# what the installer put there. It uses --no-service, so it needs root (the installer insists) but
# touches nothing outside a temp directory.
#
# Usage: test-install.sh <musicapp-relay-*.tar.gz>        (run as root: sudo bash test-install.sh ...)
set -euo pipefail

tarball="$(readlink -f "${1:?usage: $0 <relay tarball>}")"
[ -f "$tarball" ] || { echo "test-install: $tarball not found" >&2; exit 1; }
installer="$(cd "$(dirname "$0")/.." && pwd)/install.sh"

work="$(mktemp -d)"
server_pid=""
cleanup() {
  [ -z "$server_pid" ] || kill "$server_pid" 2> /dev/null || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() { echo "test-install FAILED: $*" >&2; exit 1; }
pass() { echo "ok: $*"; }

expected_version="$(basename "$tarball" | sed -n 's/^musicapp-relay-\(.*\)\.tar\.gz$/\1/p')"
[ -n "$expected_version" ] || fail "cannot read the version from the tarball name: $tarball"
cp "$tarball" "$work/relay.tar.gz"
sha256sum "$work/relay.tar.gz" | awk '{print $1 "  musicapp-relay.tar.gz"}' > "$work/relay.sha256"
echo ok > "$work/mode"

cat > "$work/mock.py" << 'PY'
import json, os, sys
from http.server import BaseHTTPRequestHandler, HTTPServer

here = os.path.dirname(os.path.abspath(__file__))
TOKEN = "secret-token"

def release(tag, assets, branch="main"):
    number = tag.split("-")[1]
    return {"tag_name": tag, "name": "Build %s (%s)" % (number, branch), "prerelease": True,
            "assets": [{"id": i, "name": n} for i, n in assets]}

def releases(mode):
    relay = [(101, "musicapp-relay-0.2.0.tar.gz")]
    if mode != "no-sum":
        relay.append((102, "musicapp-relay-0.2.0.tar.gz.sha256"))
    return [
        release("build-10", relay, branch="feature/experiment"),  # newest of all, but an experimental branch
        release("build-9", [(900, "app-debug.apk")]),  # newest on main, but nothing for the relay yet
        release("build-8", relay),
        release("build-7", relay),
        release("build-6", relay),
        release("build-5", relay),
        {"tag_name": "v1.0", "name": "v1.0", "prerelease": False, "assets": [{"id": i, "name": n} for i, n in relay]},
    ]

class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, code, body, kind="application/json"):
        self.send_response(code)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        mode = open(os.path.join(here, "mode")).read().strip()
        with open(os.path.join(here, "requests.log"), "a") as log:
            log.write(self.path + " " + str(self.headers.get("Authorization")) + " " + str(self.headers.get("Accept")) + "\n")
        if mode == "private" and self.headers.get("Authorization") != "Bearer " + TOKEN:
            return self.reply(404, b'{"message":"Not Found"}')
        path = self.path
        if path.startswith("/repos/o/r/releases?"):
            return self.reply(200, json.dumps(releases(mode)).encode())
        if path.startswith("/repos/o/r/releases/tags/"):
            tag = path.rsplit("/", 1)[1]
            for r in releases(mode):
                if r["tag_name"] == tag:
                    return self.reply(200, json.dumps(r).encode())
            return self.reply(404, b'{"message":"Not Found"}')
        if path == "/repos/o/r/releases/assets/101":
            return self.reply(200, open(os.path.join(here, "relay.tar.gz"), "rb").read(), "application/octet-stream")
        if path == "/repos/o/r/releases/assets/102":
            text = open(os.path.join(here, "relay.sha256")).read()
            if mode == "bad-sum":
                text = "0" * 64 + "  x\n"
            return self.reply(200, text.encode(), "application/octet-stream")
        self.reply(404, b"{}")

server = HTTPServer(("127.0.0.1", 0), Handler)
open(os.path.join(here, "port"), "w").write(str(server.server_address[1]))
server.serve_forever()
PY

python3 "$work/mock.py" &
server_pid=$!
for _ in $(seq 1 50); do [ -s "$work/port" ] && break; sleep 0.1; done
[ -s "$work/port" ] || fail "the fake GitHub API did not start"

export MUSICAPP_REPO=o/r
export MUSICAPP_API_URL="http://127.0.0.1:$(cat "$work/port")"
unset GITHUB_TOKEN
prefix="$work/opt"

install() { bash "$installer" --prefix "$prefix" --no-service "$@" 2>&1; }

# True if the text contains the pattern. (grep -q straight off a pipe can fail with SIGPIPE under pipefail.)
contains() { grep -q -- "$1" <<< "$2"; }

# The release list is read with jq when it is installed and python3 otherwise; both must agree.
parsers="python"
command -v jq > /dev/null 2>&1 && parsers="jq python"
for parser in $parsers; do
  if [ "$parser" = "python" ]; then export MUSICAPP_JSON_PARSER=python; else unset MUSICAPP_JSON_PARSER; fi
  rm -rf "$prefix"
  out="$(install)" || fail "install with the $parser parser failed: $out"
  contains "Found build-8" "$out" || fail "the $parser parser did not pick build-8: $out"
  pass "the $parser parser reads the release list"
done
unset MUSICAPP_JSON_PARSER
rm -rf "$prefix"

# 1. Picks the newest build that actually has the relay, and what it unpacks runs.
out="$(install)" || fail "install failed: $out"
contains "Found build-8" "$out" || fail "expected build-8 (the newest with a relay tarball): $out"
[ "$(readlink "$prefix/current")" = "$prefix/releases/build-8" ] || fail "current does not point at build-8"
version_out="$("$prefix/current/bin/musicapp-relay" version 2>&1)" || fail "the installed relay does not run"
contains "musicapp-relay $expected_version" "$version_out" || fail "unexpected version output: $version_out"
for file in musicapp-relay.service relay.conf musicapp-relay-admin.sh; do
  [ -f "$prefix/current/share/$file" ] || fail "share/$file is missing from the tarball"
done
pass "picks the newest main build with a relay tarball, skipping another branch's build and one without a tarball, and the result runs"

# Other branches are opt-in: every push is released, and a server must not upgrade to an experiment by default.
out="$(install --branch feature/experiment)" || fail "--branch failed: $out"
contains "Found build-10" "$out" || fail "--branch feature/experiment should find build-10: $out"
out="$(install --branch any)" || fail "--branch any failed: $out"
contains "Found build-10" "$out" || fail "--branch any should take the newest build of any branch: $out"
out="$(install --branch no-such-branch || true)"
contains "--branch" "$out" || fail "an unknown branch should explain how to pick another: $out"
install > /dev/null || fail "reinstalling the default failed"
[ "$(readlink "$prefix/current")" = "$prefix/releases/build-8" ] || fail "the default must be the newest main build again"
pass "other branches need --branch, and 'any' takes the newest of all"

# 2. A specific tag, then upgrading: the link flips and older builds stay for a rollback.
out="$(install --tag build-7)" || fail "--tag build-7 failed: $out"
contains "Active build: build-7" "$out" || fail "--tag build-7 was not installed: $out"
[ "$(readlink "$prefix/current")" = "$prefix/releases/build-7" ] || fail "current did not move to build-7"
[ -d "$prefix/releases/build-8" ] || fail "the previous build was removed instead of kept"
out="$(install)" || fail "upgrade failed: $out"
contains "Active build: build-8" "$out" || fail "upgrading did not move to build-8: $out"
[ "$(readlink "$prefix/current")" = "$prefix/releases/build-8" ] || fail "current did not move back to build-8"
pass "a tag can be chosen, the active link switches, older builds are kept"

# 3. Only the newest few builds are kept, and never the active one.
for tag in build-6 build-5; do install --tag "$tag" > /dev/null; sleep 1; done
install > /dev/null
count="$(find "$prefix/releases" -mindepth 1 -maxdepth 1 -type d | wc -l)"
[ "$count" -le 3 ] || fail "expected at most 3 builds kept, found $count"
[ -d "$(readlink "$prefix/current")" ] || fail "the active build was pruned"
pass "old builds are pruned, the active one never"

# 4. Unknown tag, and an unreadable release list, fail with a pointer to what to check.
out="$(install --tag build-99 || true)"
contains "could not read the release information" "$out" || fail "an unknown tag gave an unhelpful message: $out"
pass "an unknown tag is explained"

# 5. A private repository: the token is required, and sent only to the API.
echo private > "$work/mode"
out="$(install || true)"
contains "GITHUB_TOKEN" "$out" || fail "no token: the message should mention GITHUB_TOKEN: $out"
: > "$work/requests.log"
out="$(GITHUB_TOKEN=secret-token install)" || fail "the right token failed: $out"
contains "Found build-8" "$out" || fail "the right token should work: $out"
grep -q "assets/101 Bearer secret-token application/octet-stream" "$work/requests.log" || fail "the asset download did not use the token and octet-stream"
out="$(GITHUB_TOKEN='bad token; rm -rf /' install || true)"
contains "characters a GitHub token never has" "$out" || fail "a malformed token should be refused up front: $out"
pass "a private repository works with GITHUB_TOKEN and is refused without it"
echo ok > "$work/mode"

# 6. A download that does not match its checksum is never installed; a release without a checksum is refused.
rm -rf "$work/opt2"
echo bad-sum > "$work/mode"
out="$(bash "$installer" --prefix "$work/opt2" --no-service 2>&1 || true)"
contains "does not match its SHA-256" "$out" || fail "a bad checksum was not caught: $out"
[ ! -e "$work/opt2/current" ] || fail "something was installed despite the checksum failure"
echo no-sum > "$work/mode"
out="$(bash "$installer" --prefix "$work/opt2" --no-service 2>&1 || true)"
contains "cannot be verified" "$out" || fail "a release without a checksum file was accepted: $out"
[ ! -e "$work/opt2/current" ] || fail "something was installed without a checksum"
pass "a bad or missing checksum stops the install before anything is unpacked"
echo ok > "$work/mode"

# 7. Uninstall removes what the installer created and leaves the rest of the directory alone.
touch "$prefix/precious-file"
bash "$installer" uninstall --prefix "$prefix" --no-service > /dev/null 2>&1 || fail "uninstall failed"
[ ! -e "$prefix/current" ] && [ ! -e "$prefix/releases" ] || fail "uninstall left the program behind"
[ -f "$prefix/precious-file" ] || fail "uninstall deleted a file it did not create"
pass "uninstall removes only what the installer put there"

echo "install.sh tests passed"
