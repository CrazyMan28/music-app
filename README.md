# Music App

A standalone Android app: describe a song in plain text, Mistral AI figures out what you mean,
the app finds it and downloads the audio, and it lands in a playlist stored locally on your phone.

No backend - the app talks to Mistral and the YouTube Data API directly from the device, and
falls back to on-device search/extraction (via [NewPipeExtractor](https://github.com/TeamNewPipe/NewPipeExtractor))
when no YouTube API key is set or its quota is exhausted. For personal use - downloaded content may
be copyrighted; you're responsible for how you use it.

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

## Setup

Open **Settings** in the app and enter:
- A **Mistral API key** ([console.mistral.ai](https://console.mistral.ai)) - required for AI song search.
- A **YouTube Data API key** (optional) - a Google Cloud project with the YouTube Data API v3
  enabled. Leave blank to always use the quota-free on-device fallback.

Keys are stored with `EncryptedSharedPreferences` on-device only - never committed to this repo,
never baked into the APK, never sent anywhere except directly to Mistral/Google's APIs.

## Building

```
./gradlew assembleDebug
```

The Windows desktop target is built in GitHub Actions and published as MSI and EXE artifacts:

```
./gradlew :desktopApp:packageReleaseMsi :desktopApp:packageReleaseExe
```

The desktop target is isolated from the Android module and uses JetBrains Compose Multiplatform,
so it can run natively on Windows without AndroidX Compose platform stubs.

Every push also builds automatically via GitHub Actions and publishes the debug APK as a
[Release](../../releases) - open this repo in the GitHub mobile app, go to Releases, and download
the latest APK to sideload and test.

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
./gradlew testDebugUnitTest        # ranking heuristic + Mistral JSON parsing
./gradlew connectedDebugAndroidTest # Room DAOs (needs a device/emulator)
```
