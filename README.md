# Music App

Describe a song in plain text, Mistral AI figures out what you mean, the app finds it and downloads
the audio, and it lands in a playlist stored on your device. It runs on **Android**, **Windows** and
**Linux** (Fedora, Debian/Ubuntu and anywhere else via a portable archive), and your devices can
[sync with each other](docs/sync.md) through your own PC or a small relay server.

No backend - the app talks to Mistral and the YouTube Data API directly from the device, and
falls back to on-device search/extraction (via [NewPipeExtractor](https://github.com/TeamNewPipe/NewPipeExtractor))
when no YouTube API key is set or its quota is exhausted. For personal use - downloaded content may
be copyrighted; you're responsible for how you use it.

## Install

Every push to the repository is built and published as a [Release](../../releases) (`build-<number>`),
with files for each platform:

| Platform | File | Notes |
|---|---|---|
| Android | `app-debug.apk` | Sideload it. Each build is signed with a fresh debug key, so Android asks you to uninstall the previous build first, which clears the app's data. With [sync](docs/sync.md) set up, pairing again brings your library back. |
| Windows | `MusicApp-*.msi`, `.exe` or the portable `MusicApp-*-windows-x64.zip` | VLC is bundled. |
| Fedora | `musicapp-*.x86_64.rpm` | `sudo dnf install ./musicapp-*.rpm` (see below for VLC) |
| Debian, Ubuntu | `musicapp_*_amd64.deb` | `sudo apt install ./musicapp_*.deb` (pulls in VLC) |
| Any Linux (x86-64) | `MusicApp-*-linux-x64.tar.gz` | Unpack and run `MusicApp/bin/MusicApp`. Needs VLC installed. |
| A server (sync relay) | `musicapp-relay-*.tar.gz` + `install.sh`, or a container image | See [relay/README.md](relay/README.md) |

With the GitHub CLI (the repository is private, so `gh auth login` first):

```
gh release list --repo CrazyMan28/music-app --limit 3
gh release download build-123 --repo CrazyMan28/music-app --pattern '*.rpm'
```

### Linux and VLC

Playback uses the system's **VLC**. Debian and Ubuntu install it with the `.deb`. **Fedora does not ship
VLC**: it is in [RPM Fusion](https://rpmfusion.org/Configuration), so enable that once and then install it:

```
sudo dnf install https://mirrors.rpmfusion.org/free/fedora/rpmfusion-free-release-$(rpm -E %fedora).noarch.rpm
sudo dnf install vlc
```

The RPM only *recommends* VLC, so it installs either way; if VLC is missing the app tells you what to run.
User data lives in `~/.local/share/musicapp` (or `$XDG_DATA_HOME/musicapp`).

## How it works

1. **Ask** - type a request ("Blinding Lights by The Weeknd", or something vaguer). Mistral
   (JSON-mode chat completion) turns it into a structured `{title, artist, alternates, search_query}`.
2. **Search** - the YouTube Data API searches first; if it's not configured or hits its quota,
   NewPipeExtractor's on-device search takes over automatically. Results are ranked by a heuristic
   that favors "official audio/official video" and the artist's own channel, and penalizes junk
   (reactions, tutorials, lyric videos, hour-long loops, etc).
3. **Confirm** - pick the right candidate from a short ranked list.
4. **Download** - a WorkManager job resolves the actual audio stream via NewPipeExtractor and
   downloads it into the app's own storage (no storage permissions needed), showing progress in a
   notification.
5. **Library** - downloaded songs land in your library and, if you picked one, a playlist. Create,
   rename, and delete playlists; play songs back with lock-screen controls (Media3/ExoPlayer).

## Import your Spotify playlists

Spotify doesn't allow downloading its audio, but the app can rebuild your playlists: it reads the
song list, finds each song the same way a normal search does, and downloads it into a playlist
with the same name.

1. On spotify.com go to **Account → Privacy settings → Download your data**, tick
   **Account data**, and press **Request data**. Confirm the email Spotify sends you.
2. A few days later Spotify emails a download link. Download the ZIP to your phone.
3. In the app open **Library** and tap **Upload Spotify file**, then pick that ZIP.

Your own playlists and Liked Songs are imported (playlists you only follow aren't in Spotify's
export). A playlist CSV from [Exportify](https://exportify.net) or TuneMyMusic works too.
If you upload the **Extended streaming history** ZIP instead (it has the same `my_spotify_data.zip`
name but no playlists), your up to 500 most-played songs become a "Most played (Spotify)" playlist.
Background: [docs/spotify-import-research.md](docs/spotify-import-research.md).

## Sync across devices

Songs and their audio, playlists, liked songs, labels, AI chats, appearance settings (theme and accent)
and the Discord sharing switch can be kept the
same on your phone and computers, with no cloud account. Either let one computer host sync
(**Settings → Sync → Host sync on this computer**, then scan the QR code it shows from your phone), or
install the [relay](relay/README.md) on a server so sync works while your computers are off. API keys
never sync. Setup, security and troubleshooting: [docs/sync.md](docs/sync.md).

## Show what you're listening to on Discord

Turn on **Settings → Discord → Share what I'm listening to on Discord** and your Discord profile shows
"Listening to MusicApp" with the song, artist, cover and time. On Windows and Linux it uses the Discord
app running on the same computer (nothing to sign in to); on Android you press **Connect** once and
allow MusicApp in Discord. It is off by default, sends nothing while off, and never gets in the way of
playback when Discord isn't there. Developer Portal steps and building Android with Discord's SDK:
[docs/discord-setup.md](docs/discord-setup.md).

## On the computer

A wide window gets a sidebar, a player bar along the bottom (volume, queue, mini player) and
multi-column lists. The window opens where you left it.

- **Media keys and headphone buttons** work even when MusicApp is in the background: on Windows
  through the system media controls (the volume flyout and lock screen show the song too), on Linux
  through MPRIS (GNOME/KDE media widgets, `playerctl`).
- **Keyboard**: Space play/pause · ←/→ seek 5 s · Ctrl+←/→ previous/next · Ctrl+↑/↓ volume ·
  Ctrl+F search · Ctrl+M mini player. Typing in a text box is never interrupted.
- **Another app starts playing sound → MusicApp pauses**, like on a phone (Settings → Desktop; on by
  default). Short system sounds don't count.
- **Tray icon** with play/pause, next, previous and the mini player. Settings → Desktop → *Close to
  tray* keeps the music playing when you close the window.
- **Drag audio files or folders onto the window** to add them to your library.

| Wide window | Mini player | Dropping files |
|---|---|---|
| ![Wide desktop layout](docs/screenshots/desktop-wide.png) | ![Mini player](docs/screenshots/desktop-mini-player.png) | ![Drop overlay](docs/screenshots/desktop-drop-overlay.png) |

## Light and dark

**Settings → Appearance → Theme**: *System* (follows the phone or computer), *Light* or *Dark*, on
every platform. The player screen stays dark over the album art in both. The choice syncs with your
other devices.

| Light | Dark |
|---|---|
| ![Settings in light mode](docs/screenshots/desktop-settings-light.png) | ![Settings in dark mode](docs/screenshots/desktop-settings-dark.png) |

## Setup

Open **Settings** in the app and pick an **AI provider** - OpenRouter (has free `:free` models;
quickest way to start), Mistral (needs prepaid credit: its free mode no longer includes API use), or
on Windows/Linux a local model via Ollama or LM Studio (no key at all). Android can also run a model
on the phone itself (**Settings → AI engine → On-device**). Step-by-step for each, with recommended
models and a troubleshooting table, written for non-technical friends: [docs/ai-setup.md](docs/ai-setup.md).
Optionally also enter:
- A **YouTube Data API key** (optional) - a Google Cloud project with the YouTube Data API v3
  enabled. Leave blank to always use the quota-free on-device fallback.

Keys are stored with `EncryptedSharedPreferences` on-device only - never committed to this repo,
never baked into the APK, never sent anywhere except directly to the AI provider's and Google's APIs.

## Building

```
./gradlew assembleDebug
```

The desktop packages are built in GitHub Actions (Windows on a Windows runner, Linux on Ubuntu), or
locally on the matching OS:

```
./gradlew :desktopApp:packageReleaseMsi :desktopApp:packageReleaseExe          # Windows
./gradlew :desktopApp:packageReleaseDeb :desktopApp:packageReleaseRpm          # Linux (needs fakeroot, binutils, rpm)
./gradlew :desktopApp:createReleaseDistributable                               # the app image the tarball is made from
./gradlew :relay:installDist                                                   # the sync relay (relay/build/install)
```

The desktop target is isolated from the Android module and uses JetBrains Compose Multiplatform,
so it runs natively without AndroidX Compose platform stubs. The version of every artifact comes from
`appVersion` in `gradle.properties`. The desktop app is called MusicApp everywhere (`MusicApp.exe`,
the installers, Start menu, taskbar and Task Manager) and uses the phone's launcher icon; the icon
files in `desktopApp/packaging/icons` are generated from the Android icon by
`python3 desktopApp/packaging/icons/generate-icons.py` (needs Pillow), which also writes the
Discord Rich Presence logo to `docs/discord/musicapp_logo.png`. The Linux packaging (including why
the RPM is built from its own spec) is described in [desktopApp/packaging/linux](desktopApp/packaging/linux).

Every push also builds automatically via GitHub Actions and publishes the debug APK, the Windows and
Linux packages and the relay as a [Release](../../releases) - open this repo in the GitHub mobile app,
go to Releases, and download the latest APK to sideload and test.

## Troubleshooting downloads

Failed downloads show up in **Library -> Downloads** with the song title, the real error, and when
the download was requested. Tap **X** to dismiss one entry, or **Clear failed** to remove all
finished entries (entries from older app builds say so, so they can't be confused with a fresh
failure). For the full stack trace, run this while retrying the download:

```
adb logcat -s DownloadWorker NewPipeStreamResolver WM-WorkerWrapper
```

## Tests

```
./gradlew :app:testDebugUnitTest                  # Android unit tests (incl. that every WorkManager worker can be created)
./gradlew :shared:desktopTest                     # shared logic, the database migrations and the sync engine against a real hub
./gradlew :desktopApp:test                        # desktop app, host-sync switch, offscreen renders of the Sync screen
./gradlew :syncprotocol:test :relay:test          # wire protocol and the hub (runs a real TLS server on loopback)
./gradlew connectedDebugAndroidTest               # Room DAOs (needs a device/emulator)
```
