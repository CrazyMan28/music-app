#!/usr/bin/env bash
# Installs, upgrades or removes the MusicApp relay on a Linux server that uses systemd.
#
#   sudo ./install.sh                     install (or upgrade to) the newest build
#   sudo ./install.sh --tag build-123     install a specific build
#   sudo ./install.sh uninstall           remove the program (your library stays; add --purge to delete it too)
#
# What it does: downloads the relay from this project's GitHub releases and checks its SHA-256,
# creates an unprivileged `musicapp-relay` user, unpacks the program into /opt/musicapp-relay/releases/<build>
# (the `current` link points at the active one, so an upgrade is one atomic switch and the previous builds
# stay for rolling back), installs a hardened systemd service, opens the port in firewalld or ufw if one is
# running, and starts it. Your library lives in /var/lib/musicapp-relay and is never touched by an upgrade.
#
# Needs: bash, curl, tar, sha256sum, Java 17 or newer, and either jq or python3.
# A private repository needs a token that can read it. Export it in your shell and use sudo -E, so it
# never appears on a command line (where other users could read it):
#   read -rs GITHUB_TOKEN; export GITHUB_TOKEN; sudo -E ./install.sh
#
# Options:
#   --prefix DIR     where the program goes (default /opt/musicapp-relay)
#   --tag TAG        a release tag such as build-123 (installs exactly that build)
#   --branch NAME    which branch's builds count as "newest" (default: main; "any" accepts every branch,
#                    including experimental ones: every push is built and released)
#   --no-service     only unpack the program; no user, systemd unit, wrapper or firewall changes
#   --no-firewall    do not open the port in firewalld / ufw
#   --no-start       install the service but do not start it
#   --purge          with uninstall: also delete the library and the settings
# Environment: MUSICAPP_REPO (owner/name, default CrazyMan28/music-app), GITHUB_TOKEN, and for testing
# MUSICAPP_API_URL and MUSICAPP_JSON_PARSER=python (use python3 even when jq is installed).
set -euo pipefail

REPO="${MUSICAPP_REPO:-CrazyMan28/music-app}"
API="${MUSICAPP_API_URL:-https://api.github.com}"
PREFIX="/opt/musicapp-relay"
SERVICE_USER="musicapp-relay"
DATA_DIR="/var/lib/musicapp-relay"
CONF_DIR="/etc/musicapp-relay"
UNIT="/etc/systemd/system/musicapp-relay.service"
WRAPPER="/usr/local/bin/musicapp-relay"
KEEP_RELEASES=3

TAG=""
BRANCH="main"
ACTION="install"
DO_SERVICE=1
DO_FIREWALL=1
DO_START=1
PURGE=0

say() { printf '%s\n' "$*"; }
step() { printf '\n==> %s\n' "$*"; }
die() { printf 'install.sh: %s\n' "$*" >&2; exit 1; }

usage() { sed -n '2,/^set -euo/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//'; }

while [ $# -gt 0 ]; do
  case "$1" in
    install | uninstall) ACTION="$1" ;;
    --prefix) PREFIX="${2:?--prefix needs a directory}"; shift ;;
    --tag) TAG="${2:?--tag needs a release tag}"; shift ;;
    --branch) BRANCH="${2:?--branch needs a branch name, or 'any'}"; shift ;;
    --no-service) DO_SERVICE=0 ;;
    --no-firewall) DO_FIREWALL=0 ;;
    --no-start) DO_START=0 ;;
    --purge) PURGE=1 ;;
    -h | --help) usage; exit 0 ;;
    *) die "unknown option '$1' (try --help)" ;;
  esac
  shift
done

need_root() { [ "$(id -u)" -eq 0 ] || die "run this as root, for example: sudo $0 $*"; }

has() { command -v "$1" > /dev/null 2>&1; }

# ---- uninstall -----------------------------------------------------------------------------------------------------

if [ "$ACTION" = "uninstall" ]; then
  need_root "$@"
  step "Removing the MusicApp relay"
  if [ "$DO_SERVICE" -eq 1 ]; then
    if has systemctl; then
      systemctl disable --now musicapp-relay 2> /dev/null || true
    fi
    rm -f "$UNIT" "$WRAPPER"
    has systemctl && systemctl daemon-reload 2> /dev/null || true
  fi
  # Remove only what this script puts there, then the directory if that leaves it empty: a mistyped
  # --prefix must never delete anything else.
  rm -rf "$PREFIX/releases" "$PREFIX/current" "$PREFIX/current.new"
  rmdir "$PREFIX" 2> /dev/null || true
  if [ "$DO_SERVICE" -eq 0 ]; then
    say "Removed the program from $PREFIX (--no-service: the service, settings and library were not touched)."
  elif [ "$PURGE" -eq 1 ]; then
    rm -rf "$DATA_DIR" "$CONF_DIR"
    id "$SERVICE_USER" > /dev/null 2>&1 && userdel "$SERVICE_USER" 2> /dev/null || true
    say "Removed the program, the library in $DATA_DIR and the settings."
  else
    say "Removed the program. The library in $DATA_DIR and the settings in $CONF_DIR are kept."
    say "Delete them too with: sudo $0 uninstall --purge"
  fi
  exit 0
fi

# ---- install: checks -----------------------------------------------------------------------------------------------

need_root "$@"
[ "$(uname -s)" = "Linux" ] || die "this installer is for Linux"
for tool in curl tar sha256sum; do has "$tool" || die "'$tool' is required but not installed"; done
has jq || has python3 || die "either jq or python3 is required to read the GitHub release list"
[ "$DO_SERVICE" -eq 0 ] || has systemctl || die "systemd was not found. Use --no-service to only unpack the program."

java_major() {
  local out
  out="$(java -version 2>&1 | sed -n 's/.*version "\([0-9]*\)\.\{0,1\}\([0-9]*\).*/\1 \2/p' | head -1)" || return 1
  [ -n "$out" ] || return 1
  set -- $out
  if [ "$1" = "1" ]; then echo "${2:-0}"; else echo "$1"; fi
}

if ! has java || [ "$(java_major || echo 0)" -lt 17 ]; then
  say "Java 17 or newer is required (the relay is a JVM program) and was not found."
  say "Install it, then run this again:"
  if has dnf; then say "  sudo dnf install java-17-openjdk-headless"
  elif has apt-get; then say "  sudo apt-get install openjdk-17-jre-headless"
  elif has zypper; then say "  sudo zypper install java-17-openjdk-headless"
  elif has pacman; then say "  sudo pacman -S jre17-openjdk-headless"
  else say "  (install an OpenJDK 17+ runtime with your package manager)"
  fi
  exit 1
fi

# ---- install: find and download the release ------------------------------------------------------------------------

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

# The token goes to curl through a private config file, not an argument: arguments are visible to every
# user on the machine (ps, /proc/<pid>/cmdline) for as long as the download runs.
AUTH=()
if [ -n "${GITHUB_TOKEN:-}" ]; then
  case "$GITHUB_TOKEN" in *[!A-Za-z0-9_.-]*) die "GITHUB_TOKEN contains characters a GitHub token never has" ;; esac
  (umask 077; printf 'header = "Authorization: Bearer %s"\n' "$GITHUB_TOKEN" > "$WORK/curl-auth")
  AUTH=(-K "$WORK/curl-auth")
fi

# ${AUTH[@]+...} keeps an empty array from tripping `set -u` on older bash.
api() { curl -fsSL ${AUTH[@]+"${AUTH[@]}"} -H "Accept: application/vnd.github+json" "$API$1"; }

# Prints "<tag> <tarball asset id> <sha256 asset id>" for the wanted release.
resolve_release() {
  local json
  if [ -n "$TAG" ]; then
    json="$(api "/repos/$REPO/releases/tags/$TAG")" || return 1
    json="[$json]"
  else
    json="$(api "/repos/$REPO/releases?per_page=30")" || return 1
  fi
  if has jq && [ "${MUSICAPP_JSON_PARSER:-}" != "python" ]; then
    printf '%s' "$json" | jq -r --arg branch "$BRANCH" --arg pinned "$([ -n "$TAG" ] && echo yes || echo no)" '
      [ .[] | select(.tag_name | startswith("build-"))
            | select($branch == "any" or $pinned == "yes" or ((.name // "") | endswith("(" + $branch + ")")))
            | select(any(.assets[]?; .name | test("^musicapp-relay-.*\\.tar\\.gz$"))) ][0]
      | if . == null then empty else
          [ .tag_name,
            (.assets[] | select(.name | test("^musicapp-relay-.*\\.tar\\.gz$")) | .id),
            (.assets[] | select(.name | test("^musicapp-relay-.*\\.tar\\.gz\\.sha256$")) | .id) ] | map(tostring) | join(" ")
        end'
  else
    BRANCH="$BRANCH" PINNED="$([ -n "$TAG" ] && echo yes || echo no)" python3 -c '
import json, os, re, sys
branch, pinned = os.environ["BRANCH"], os.environ["PINNED"] == "yes"
for release in json.load(sys.stdin):
    if not release["tag_name"].startswith("build-"):
        continue
    if not (branch == "any" or pinned or (release.get("name") or "").endswith("(" + branch + ")")):
        continue
    assets = {a["name"]: a["id"] for a in release.get("assets", [])}
    tarball = next((n for n in assets if re.fullmatch(r"musicapp-relay-.*\.tar\.gz", n)), None)
    if tarball:
        print(release["tag_name"], assets[tarball], assets.get(tarball + ".sha256", ""))
        break' <<< "$json"
  fi
}

if [ -n "$TAG" ]; then WANTED="release $TAG"; else WANTED="the newest build of branch '$BRANCH'"; fi
step "Looking for $WANTED on github.com/$REPO"
RELEASE="$(resolve_release)" || die "could not read the release information from GitHub (see the error above). Check the tag name and your network; for a private repository set GITHUB_TOKEN to a token that can read it."
[ -n "$RELEASE" ] || die "no build-* release with a musicapp-relay tarball was found for $WANTED. Builds of other branches need --branch <name> (or --branch any)."
set -- $RELEASE
TAG="$1"; TARBALL_ID="$2"; SUM_ID="${3:-}"
# The tag becomes a directory name below $PREFIX/releases.
case "$TAG" in *[!A-Za-z0-9._-]* | .* | "") die "refusing a release tag with unexpected characters: '$TAG'" ;; esac
[ -n "$SUM_ID" ] || die "release $TAG has no .sha256 file for the tarball; refusing to install something that cannot be verified"
say "Found $TAG"

download() { # id, destination
  curl -fsSL ${AUTH[@]+"${AUTH[@]}"} -H "Accept: application/octet-stream" -o "$2" "$API/repos/$REPO/releases/assets/$1"
}

step "Downloading and verifying"
download "$TARBALL_ID" "$WORK/relay.tar.gz"
download "$SUM_ID" "$WORK/relay.sha256"
expected="$(awk '{print $1; exit}' "$WORK/relay.sha256")"
actual="$(sha256sum "$WORK/relay.tar.gz" | awk '{print $1}')"
[ -n "$expected" ] && [ "$expected" = "$actual" ] || die "the download does not match its SHA-256 (expected '$expected', got '$actual'); nothing was installed"
say "SHA-256 matches"

# ---- install: put it in place --------------------------------------------------------------------------------------

step "Installing into $PREFIX"
mkdir -p "$PREFIX/releases"
TARGET="$PREFIX/releases/$TAG"
rm -rf "$TARGET.new"
mkdir -p "$TARGET.new"
tar -xzf "$WORK/relay.tar.gz" -C "$TARGET.new" --strip-components=1
[ -x "$TARGET.new/bin/musicapp-relay" ] || die "the tarball does not look like the relay (no bin/musicapp-relay)"
rm -rf "$TARGET"
mv "$TARGET.new" "$TARGET"
ln -sfn "$TARGET" "$PREFIX/current.new"
mv -T "$PREFIX/current.new" "$PREFIX/current"
say "Active build: $TAG"

# Keep the newest few builds for rolling back; remove the rest.
# shellcheck disable=SC2012
ls -1dt "$PREFIX"/releases/*/ 2> /dev/null | tail -n +$((KEEP_RELEASES + 1)) | while read -r old; do rm -rf "$old"; done

if [ "$DO_SERVICE" -eq 0 ]; then
  say ""
  say "Unpacked only (--no-service). Run it with:"
  say "  $PREFIX/current/bin/musicapp-relay serve --data-dir <dir> --public-address <host:port>"
  exit 0
fi

# ---- install: user, settings, service ------------------------------------------------------------------------------

step "Setting up the service"
if ! id "$SERVICE_USER" > /dev/null 2>&1; then
  nologin="$(command -v nologin || echo /usr/sbin/nologin)"
  useradd --system --home-dir "$DATA_DIR" --no-create-home --shell "$nologin" "$SERVICE_USER"
  say "Created the unprivileged user $SERVICE_USER"
fi
install -d -m 0700 -o "$SERVICE_USER" -g "$SERVICE_USER" "$DATA_DIR"
install -d -m 0755 "$CONF_DIR"
if [ ! -e "$CONF_DIR/relay.conf" ]; then
  install -m 0644 "$TARGET/share/relay.conf" "$CONF_DIR/relay.conf"
  say "Wrote $CONF_DIR/relay.conf (all settings are optional)"
fi

# The unit names /opt/musicapp-relay; follow --prefix when it was changed.
sed "s#/opt/musicapp-relay/#${PREFIX%/}/#g" "$TARGET/share/musicapp-relay.service" > "$UNIT"
chmod 0644 "$UNIT"

# `musicapp-relay pair|devices|revoke` must run as the service user against the service's library.
sed -e "s#@PREFIX@#${PREFIX%/}#g" -e "s#@DATA_DIR@#$DATA_DIR#g" -e "s#@CONF@#$CONF_DIR/relay.conf#g" -e "s#@USER@#$SERVICE_USER#g" \
  "$TARGET/share/musicapp-relay-admin.sh" > "$WRAPPER"
chmod 0755 "$WRAPPER"

# A value from relay.conf the way systemd reads it: KEY=value, surrounding quotes optional, the last line wins.
conf_value() {
  sed -n "s/^[[:space:]]*$1=//p" "$CONF_DIR/relay.conf" | tail -1 | sed -e 's/^"\(.*\)"[[:space:]]*$/\1/' -e "s/^'\\(.*\\)'[[:space:]]*\$/\\1/" -e 's/[[:space:]]*$//'
}

PORT="$(conf_value MUSICAPP_RELAY_PORT)"
case "$PORT" in "" | *[!0-9]*) PORT=8443 ;; esac
BIND="$(conf_value MUSICAPP_RELAY_BIND)"
case "$BIND" in "" | 0.0.0.0 | "::") PROBE_HOST=127.0.0.1 ;; *) PROBE_HOST="$BIND" ;; esac

# True once the relay itself answers on its port. Anything else listening there (another service holding the
# port) must not count: the relay would be crash-looping while this reported success.
port_open() {
  case "$PROBE_HOST" in *:*) host="[$PROBE_HOST]" ;; *) host="$PROBE_HOST" ;; esac
  curl -fsS --insecure -m 3 "https://$host:$PORT/v1/info" 2> /dev/null | grep -q '"kind":"relay"'
}

systemctl daemon-reload
if [ "$DO_START" -eq 1 ]; then
  systemctl enable musicapp-relay > /dev/null 2>&1
  systemctl restart musicapp-relay
  # "active" only means the process exists. The JVM needs a few seconds to start, and a port that is already
  # taken (or a bad setting) makes it exit and restart in a loop; report success only when the relay answers.
  say "Waiting for the relay to answer on port $PORT..."
  started=0
  for _ in $(seq 1 40); do
    if port_open; then started=1; break; fi
    sleep 1
  done
  if [ "$started" -eq 1 ]; then
    say "The relay is running."
  else
    say "The relay did not answer on port $PORT within 40 seconds." >&2
    say "Is another program using that port? Is a setting in $CONF_DIR/relay.conf wrong? See:" >&2
    say "  journalctl -u musicapp-relay -n 50 --no-pager" >&2
    exit 1
  fi
else
  say "Installed but not started (--no-start). Start it with: sudo systemctl enable --now musicapp-relay"
fi

# ---- install: firewall ---------------------------------------------------------------------------------------------

if [ "$DO_FIREWALL" -eq 1 ]; then
  step "Firewall (port $PORT/tcp)"
  if has firewall-cmd && firewall-cmd --state > /dev/null 2>&1; then
    firewall-cmd --permanent --add-port="$PORT/tcp" > /dev/null && firewall-cmd --reload > /dev/null
    say "Opened $PORT/tcp in firewalld."
  elif has ufw && ufw status 2> /dev/null | grep -q "Status: active"; then
    ufw allow "$PORT/tcp" > /dev/null
    say "Opened $PORT/tcp in ufw."
  else
    say "No active firewalld or ufw found; nothing to open. If your provider has a network firewall, allow $PORT/tcp there."
  fi
fi

cat << EOF

Done. Next:
  1. Show a pairing code (QR + link) and scan it with MusicApp on your phone (Settings > Sync):
       sudo musicapp-relay pair
  2. Paste the link on a computer (Settings > Sync > Connect) instead of scanning.
  3. See or remove paired devices:  sudo musicapp-relay devices   /   sudo musicapp-relay revoke <id>

If your devices reach this server by a name or an address the relay cannot see (router port forward,
DNS name, Tailscale name), set it in $CONF_DIR/relay.conf:
  MUSICAPP_RELAY_ADDRESSES=relay.example.com:$PORT
then: sudo systemctl restart musicapp-relay
EOF
