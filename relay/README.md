# MusicApp relay

The relay is the always-on host for [syncing your MusicApp library](../docs/sync.md) between your
phone and computers. It stores your records and audio, pairs devices with one-time codes, and serves
them over TLS only. It has no accounts, no cloud, and no dependencies besides Java 17+.

If you only want to sync between your phone and one PC, you do not need it: the desktop app can host
sync itself (**Settings → Sync → Host sync on this computer**). Run the relay when sync should work
while your computers are off.

## Install on a Linux server (systemd)

```
sudo bash install.sh              # newest build; run again to upgrade
sudo musicapp-relay pair          # QR code + link for a new device
```

`install.sh` is attached to every build's [release](../../../releases). It needs `curl`, `tar`,
`sha256sum`, Java 17+ and `jq` or `python3`. It checks the download against the release's SHA-256,
creates an unprivileged `musicapp-relay` user, unpacks into `/opt/musicapp-relay/releases/<build>`
(`current` points at the active one; the last three builds are kept for rolling back), installs a
hardened systemd service, opens the port in firewalld or ufw if one is active, starts it, and checks that the relay answers (it reports a failure if another program holds the port).

```
sudo bash install.sh --tag build-123    # a specific build (also how you roll back)
sudo bash install.sh --branch any       # the newest build of any branch (the default is main)
sudo bash install.sh uninstall          # remove the program, keep the library
sudo bash install.sh uninstall --purge  # also delete the library, settings and user
```

Every push is built and released, so by default only builds of `main` count as "newest"; other
branches are opt-in with `--branch`.

A private repository needs a token that can read it. Export it and use `sudo -E`, so it never shows up
on a command line (visible to other users via `ps`):

```
read -rs GITHUB_TOKEN; export GITHUB_TOKEN
sudo -E bash install.sh
```

| Path | What |
|---|---|
| `/opt/musicapp-relay/current` | The program |
| `/etc/musicapp-relay/relay.conf` | Settings (optional) |
| `/var/lib/musicapp-relay` | **Your library**: database, audio, the host's private key. Back this up. |
| `/usr/local/bin/musicapp-relay` | Runs the commands below as the service user |

Fedora notes: `sudo dnf install java-17-openjdk-headless` first. The installer opens the port with
`firewall-cmd`. SELinux needs nothing for the systemd service.

## Commands

```
musicapp-relay serve    [--data-dir DIR] [--port N] [--bind ADDR] [--name NAME] [--public-address HOST:PORT]...
musicapp-relay pair     [--ttl-minutes N]      # QR code and link, valid once, 10 minutes by default
musicapp-relay devices                         # who is paired, and when they last synced
musicapp-relay revoke <id>                     # cut a device off (at least 6 characters of its id)
musicapp-relay version
```

`pair`, `devices` and `revoke` work while `serve` runs. With the installer, run them as
`sudo musicapp-relay ...`.

## Settings

Flags win over environment variables, which win over defaults. In `relay.conf` use `KEY=value` lines.

| Variable | Flag | Default | Meaning |
|---|---|---|---|
| `MUSICAPP_RELAY_DATA` | `--data-dir` | `./relay-data` | Where everything is kept (the service uses `/var/lib/musicapp-relay`) |
| `MUSICAPP_RELAY_PORT` | `--port` | `8443` | TLS port. Open it in the firewall. |
| `MUSICAPP_RELAY_BIND` | `--bind` | `0.0.0.0` | Interface to listen on |
| `MUSICAPP_RELAY_NAME` | `--name` | the host name | Name shown on your devices |
| `MUSICAPP_RELAY_ADDRESSES` | `--public-address` | detected | Where devices reach it, `host:port`, comma separated. **Set this** behind a router, on a DNS name, over Tailscale, or in a container. |

Without `--public-address` the relay lists the addresses of its network interfaces (LAN and Tailscale,
plus the MagicDNS name when the `tailscale` command is available to it).

## Container

```
./gradlew :relay:installDist
docker build -t musicapp-relay relay/
docker run -d --name musicapp-relay -p 8443:8443 -v musicapp-relay:/data \
  -e MUSICAPP_RELAY_ADDRESSES=myserver.example.com:8443 musicapp-relay
docker exec musicapp-relay musicapp-relay pair
```

Released images are on `ghcr.io/crazyman28/music-app-relay` (amd64 and arm64). The image runs as an
unprivileged user (uid 10001) and keeps everything in the `/data` volume. With Podman and SELinux, bind
mounts need `:Z,U` (see [docs/sync.md](../docs/sync.md)).

## Security in short

TLS only (no plain HTTP port), with a certificate the relay creates and the devices pin by fingerprint,
so no certificate authority is involved. Pairing codes are single-use and expire after ten minutes;
each device then has its own key, stored only as a hash and revocable. The database and the private key
are readable only by the service user. The relay can read your library, including AI chats: it is
encrypted on the way, not end-to-end, so run it on a machine you trust. Details and limits:
[docs/sync.md](../docs/sync.md#how-it-is-secured).

## Development

```
./gradlew :syncprotocol:test :relay:test
./gradlew :relay:installDist && bash relay/scripts/smoke.sh relay/build/install/musicapp-relay
./gradlew :relay:distTar && sudo bash relay/scripts/test-install.sh relay/build/distributions/musicapp-relay-*.tar.gz
```

`smoke.sh` runs the installed relay and checks it with `curl` and `openssl`; `test-install.sh` runs
`install.sh` against a fake GitHub API with the real tarball.
