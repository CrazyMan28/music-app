#!/bin/sh
# Runs the relay's management commands (pair, devices, revoke, version) as the service user, on the
# service's own library and settings. Installed as /usr/local/bin/musicapp-relay by install.sh.
if [ "$(id -u)" -ne 0 ]; then
  echo "musicapp-relay: run this with sudo:  sudo musicapp-relay $*" >&2
  exit 1
fi

# Read the same settings file the systemd service reads (KEY=value lines; surrounding quotes optional).
if [ -r "@CONF@" ]; then
  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in
      MUSICAPP_RELAY_*=*)
        key="${line%%=*}"
        value="${line#*=}"
        case "$value" in
          \"*\") value="${value#\"}"; value="${value%\"}" ;;
          \'*\') value="${value#\'}"; value="${value%\'}" ;;
        esac
        export "$key=$value"
        ;;
    esac
  done < "@CONF@"
fi
export MUSICAPP_RELAY_DATA="@DATA_DIR@"

exec runuser -u "@USER@" -- "@PREFIX@/current/bin/musicapp-relay" "$@"
