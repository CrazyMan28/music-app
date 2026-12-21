# Sync across your devices

MusicApp can keep your library the same on your phone and your computers: songs **and their audio**,
playlists (names and order), liked songs, labels, AI chats and your appearance settings. Add a song on
the phone and it appears on the laptop; delete it on the laptop and it goes from the phone.

Nothing goes through a company's servers. Your devices talk to **one host that you run**:

| | The host is | Good when |
|---|---|---|
| **Direct to a PC** | MusicApp on one of your computers | You have a computer that is usually on. Nothing to install: it is a switch in the app. |
| **Relay** | The small `musicapp-relay` program on a VM, home server or spare PC | You want sync to work while your computers are off. |

Both speak the same protocol, so a device does not care which one it is paired with. A device pairs
with **one** host. Pairing is a one-time step: scan a QR code or paste a link.

## What syncs, and what never does

| Syncs | Stays on the device |
|---|---|
| Songs and their audio files | **API keys** (Mistral, OpenRouter, YouTube): never leave the device they were typed on |
| Playlists, their order and renames | Which AI engine, AI provider and model you picked |
| Liked songs, labels | Download history cards, notification and permission flags |
| AI chat history | The on-device AI models themselves |
| Accent colour, theme (System / Light / Dark), library sort, artwork backdrop, recent searches | Whether this device is signed in to Discord |
| The "Share what I'm listening to on Discord" switch | |

A synced song shows up on another device once its audio has arrived there, so you never see a song
you cannot play. Songs still on their way are counted on the Sync screen ("12 songs are waiting to
download"). **On Android, audio downloads only on Wi-Fi by default** (Settings → Sync → *Download songs on Wi-Fi
only*); playlists, likes and everything else sync on any connection. Computers cannot tell a
tethered connection from any other, so they always download and the switch is not shown.

### When two devices disagree

Every change is stamped with the time and the device. For each item the **latest edit wins**:

- Rename a playlist on two devices while both are offline: the later rename wins on both, once they sync.
- Delete a song on one device and re-add it later on another: the re-add wins, because it is newer.
- Deletes are remembered, so a device that was off for a month still removes what you deleted.

This relies on each device's clock being right. If one is more than two minutes off, the Sync screen
says so; switch on automatic date and time on that device.

The first time a device with songs of its own pairs with a host that already has a library, the two
are **merged**: songs match by their YouTube id, and playlists with the same name become one playlist.
Nothing is deleted by pairing.

**Disconnect** only forgets the host. Everything already on the device stays.

## Option A: host sync on a PC

1. Open MusicApp on the computer: **Settings → Sync → Host sync on this computer**, and switch it on.
2. Press **Show pairing code**. A QR code and a link appear, valid for ten minutes and for one device.
3. On your phone: **Settings → Sync → Scan QR code**. On another computer: **Settings → Sync**, paste the
   link into *Pairing link* and press **Connect**.

The first sync starts by itself. The paired devices are listed under the code, each with **Remove**.
**Hide code** (or showing a new one) withdraws the code at once, not just its picture, so a code someone
photographed stops working; so does switching hosting off or closing the app.

Things to know:

- The host only serves **while MusicApp is open** on that computer. If it is closed or asleep, the other
  devices say "can't reach" and retry on their own (every 30 s, then 1, 2, 4 ... up to 15 minutes).
  For sync that is always available, use a relay.
- The PC is a device too: it syncs through its own host like any other. Because of that, a computer
  either hosts or is connected to someone else's host, never both. The switch explains it if you try.
- Your devices must be able to reach the PC: the same Wi-Fi, or [Tailscale](https://tailscale.com) so it
  also works away from home (see [Reaching the host](#reaching-the-host)).
- **Firewall.** The first time, your OS may block incoming connections. On Fedora:

  ```
  sudo firewall-cmd --add-port=8443/tcp --permanent && sudo firewall-cmd --reload
  ```

  Windows asks whether MusicApp may use the network: allow private networks. The port (8443 by
  default) is remembered, so paired devices keep working; if another program holds it the first time,
  MusicApp picks a free one.

## Option B: run a relay

The relay is a small headless program. It needs Java 17+ (or use the container image) and keeps your library
and audio in one directory. See [relay/README.md](../relay/README.md) for all commands and settings.

### On a Linux server or VM (systemd)

```
# Fedora; on Debian/Ubuntu: sudo apt-get install openjdk-17-jre-headless
sudo dnf install java-17-openjdk-headless

# Get the installer from a recent build release (a private repository needs `gh auth login` first)
gh release list --repo CrazyMan28/music-app --limit 5
gh release download build-123 --repo CrazyMan28/music-app --pattern install.sh   # use a number from the list

# A private repository also needs a token for the installer's downloads. Export it and use `sudo -E`
# so it never appears on a command line, where other users on the machine could read it.
export GITHUB_TOKEN="$(gh auth token)"
sudo -E bash install.shsitory
```

The installer verifies the download's SHA-256, creates an unprivileged `musicapp-relay` user, installs a
hardened systemd service, opens the port in firewalld (or ufw), starts it and waits until the relay
answers. Run it again at any time to upgrade; the previous builds are kept for rolling back and your
library is never touched.

By default it installs the newest build **of the `main` branch**. Every push to the repository is built
and released, so experimental branches have builds too; take one on purpose with `--branch <name>`
(or `--branch any`), or pin an exact build with `--tag build-123`.

Then show a pairing code:

```
sudo musicapp-relay pair
```

It prints a QR code in the terminal and the link below it. Scan it from the phone, or paste the link on
a computer. Other commands: `sudo musicapp-relay devices`, `sudo musicapp-relay revoke <id>`.

### As a container (Docker or Podman)

```
echo "$GITHUB_TOKEN" | podman login ghcr.io -u <your github user> --password-stdin   # token with read:packages
podman run -d --name musicapp-relay --restart=always \
  -p 8443:8443 -v musicapp-relay:/data \
  -e MUSICAPP_RELAY_ADDRESSES=myserver.example.com:8443 \
  ghcr.io/crazyman28/music-app-relay:latest
podman exec musicapp-relay musicapp-relay pair
```

`docker` works the same way. Images are tagged `build-<number>` (matching the release) and `latest` (the
newest build from `main`). Two details matter:

- **`MUSICAPP_RELAY_ADDRESSES` is required in a container.** The relay inside cannot know which address
  your devices use to reach it, so tell it (`host:port`, comma separated).
- The image is **private until you make the package public** (GitHub → the repository's *Packages* →
  *music-app-relay* → *Package settings*). Until then `login` as above.

On Fedora, with SELinux enforcing, a bind mount needs relabelling and the right owner:
`-v /srv/musicapp:/data:Z,U`. A named volume (as above) needs neither. To run it as a service, use a
Podman Quadlet in `~/.config/containers/systemd/musicapp-relay.container`:

```
[Container]
Image=ghcr.io/crazyman28/music-app-relay:latest
PublishPort=8443:8443
Volume=musicapp-relay:/data
Environment=MUSICAPP_RELAY_ADDRESSES=myserver.example.com:8443

[Service]
Restart=always

[Install]
WantedBy=default.target
```

then `systemctl --user daemon-reload && systemctl --user start musicapp-relay`.

### By hand

```
tar -xzf musicapp-relay-*.tar.gz && cd musicapp-relay-*/
bin/musicapp-relay serve --data-dir ~/musicapp-relay --public-address myserver.example.com:8443
bin/musicapp-relay pair  --data-dir ~/musicapp-relay        # in a second terminal
```

## Reaching the host

A pairing code carries up to four addresses. The app tries them all at once and uses the first that
answers, so it works at home and away without any switch.

| Where the devices are | What to use |
|---|---|
| Same Wi-Fi | The host's LAN address. Found automatically. |
| Anywhere, no router changes | **Tailscale** on the host and the devices. The Tailscale address (`100.x.y.z`) is found automatically; the MagicDNS name too when the `tailscale` command is available to the host. |
| A server with a public name or a port forward | Set it: `--public-address relay.example.com:8443`, `MUSICAPP_RELAY_ADDRESSES` or `/etc/musicapp-relay/relay.conf`. |

If a device cannot reach the host, open the port (8443/tcp by default) in the host's firewall, and in
your provider's network firewall for a cloud VM.

## How it is secured

- **Everything is encrypted (TLS), with no certificate authority involved.** The host makes its own
  certificate (ECDSA P-256). The pairing code contains that certificate's SHA-256 fingerprint, and the
  device accepts **only** that certificate afterwards, whatever address it connects to. Someone else's
  server on the same network, or someone intercepting the connection, is refused. There is no plain
  HTTP port.
- **A pairing code is a secret until used.** It is random (128 bits), works for **one** device, expires
  after **ten minutes**, and repeated wrong guesses from one address are throttled. The QR code and the
  link are the same secret, so do not post a screenshot.
- **Each device gets its own key** (256 bits). The host stores only its hash, so a copy of the host's
  database does not let anyone impersonate a device. **Remove** (or `revoke`) cuts a device off at once;
  it shows "This device was removed" and can pair again with a new code.
- Keys are only ever sent in a request header, never in a URL, and the sync client does not log requests.
- **API keys never sync.** They are not in the records the host receives.
- The host's files (database, private key) are readable only by the user running it.

What this does **not** do: the host sees your library, including AI chat history, in the clear (it is
encrypted on the way, not end-to-end). Run it where you trust the machine and whoever administers it.

## Troubleshooting

| You see | What to do |
|---|---|
| *Couldn't reach "…"* while pairing | Same network? Is the host running (MusicApp open, or `systemctl status musicapp-relay`)? Is the port open in its firewall? Try the host's address in a browser: a certificate warning means you reached it. |
| *That pairing code has already been used or has expired* | Show a new code. Each works once, for ten minutes. |
| *Too many failed attempts* | Wait a few minutes. |
| *Needs attention / Can't reach … right now* | The host is off or away. It retries by itself; **Sync now** tries immediately. |
| *This device was removed* | It was removed on the host. **Disconnect**, then connect again with a new code. |
| *This device's clock is off* | Turn on automatic date and time. Until then this device's edits can lose to older ones. |
| *N songs are waiting to download* | On Android, audio waits for Wi-Fi: connect to it, or turn off *Download songs on Wi-Fi only* and press **Sync now**. Otherwise the host was unreachable part-way; they come over on the next sync. |
| A song is missing on one device | It appears once its audio has arrived; check the waiting count. If the audio is gone from every device it cannot be copied; re-download it from the song search. |

**Restoring a device.** Reinstall the app (or the new phone), pair it with the host as a new device, and
the library comes back, audio included. This is also the way through Android's "uninstall before
installing a newer build" step for debug builds, which wipes the app's data.

**Backing up a relay.** Everything is in `/var/lib/musicapp-relay` (or your `--data-dir`). Stop the
service, copy that directory, start it again. Copying while it runs can capture a database mid-write.

## For developers

The host is schema-agnostic: it stores **records** `{type, key, modifiedAt, deviceId, deleted, fields}`
that win by `(modifiedAt, deviceId)`, plus audio files by name. Only audio is interpreted: a song's
tombstone deletes its file. Record types: `song`, `playlist`, `playlist_item`, `label`, `song_label`,
`chat_session`, `chat_message` and `pref` (an allowlist; a test pins it so a secret cannot be added by
accident).

| Endpoint | Auth | Purpose |
|---|---|---|
| `GET /v1/info` | none | Probe: hub id, kind, name, protocol version, server time (for the clock check) |
| `POST /v1/pair` | pairing code | Redeem a code for a device key |
| `GET /v1/changes?since=&limit=` | device key | Pull records after a cursor |
| `POST /v1/changes` | device key | Push records (up to 200 per request, 5 MB body) |
| `HEAD`/`GET /v1/blobs/{videoId}.{ext}` | device key | Audio, with `Range`, `ETag` = SHA-256 |
| `PUT /v1/blobs/{videoId}.{ext}` | device key | Upload (up to 512 MB, `X-Content-SHA256` verified, atomic) |
| `DELETE /v1/devices/me` | device key | Unpair this device |

### Protocol versions

`GET /v1/info` reports protocol **2**. Version 2 only adds two `pref` records, `theme_mode` and
`discord_presence`; the wire format, endpoints and record shapes are the same as version 1, so 1 and 2
sync with each other in both directions:

- An older app ignores pref keys it does not know, so it simply keeps its own theme and has no Discord switch.
- A newer app paired with an older one keeps its defaults (System theme, sharing off) until a newer device sends a value.
- The pairing link keeps `v=1` (`Protocol.PAIRING_LINK_VERSION`): an older app rejects any link above its
  own version, so the link only changes number when the link itself changes shape.

Turning on Discord sharing on one device turns the switch on everywhere, but a device shows nothing on
Discord until you press **Connect** on it: the sign-in (`discord_linked`) never syncs.

A sync pass runs in a fixed order: detect local changes, pull and apply, retry what could not be applied
yet, push (a song's audio before its record, so no device ever sees a song it cannot fetch). Passes
never overlap, and any step can be repeated safely.

Known limits: deleted items are remembered forever (a few dozen bytes each); a device's edit that was
made while its clock was far behind loses to the other devices' edits; the PC host only runs while the
app is open. The code is in `syncprotocol/` (wire types, pinned TLS, pairing link, QR), `relay/` (the
host), and `shared/src/jvmCommonMain/.../sync/` (the engine); `shared/src/desktopTest/.../sync/` runs two
real clients against a real host.
