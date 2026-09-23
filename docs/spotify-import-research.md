# Research: importing Spotify music into the app (issue #1)

_Researched September 2026._

## Short answer

**Yes, for playlists. No, for audio.**

- **Audio: no.** Spotify doesn't let you download its audio. Its streams are DRM-protected, and
  the Developer Terms forbid downloading or caching them. Nothing on Spotify's side gives this app
  playable files.
- **Playlists: yes.** The app can import a playlist's **track list** (title, artist, album) and run
  each track through the search → rank → download pipeline it already has
  (`SongSearchRepository` → `CandidateRanker` → `DownloadRepository`). "Import from Spotify" really
  means "rebuild my Spotify playlist here", which is how tools like Soundiiz and TuneMyMusic work.

The hard part is getting the track list. Spotify's official API has become much harder for hobby
apps to use.

## Spotify Web API status (2025–2026)

| Change | When | Effect on us |
|---|---|---|
| Extended Quota Mode only for registered businesses with at least 250k monthly active users | 15 May 2025 | We can't leave Development Mode. |
| Development Mode now requires the app **owner to have Spotify Premium** | New apps: 11 Feb 2026. Existing apps: 9 Mar 2026 | The owner must pay for Premium. If the subscription lapses, the app stops working. |
| **5 users per app**, 1 Client ID per developer (down from 25 users) | Same dates | Only you and up to 4 friends, each added by hand in the dashboard. |
| Playlist `items` are only returned for playlists the user **owns or collaborates on** | Same dates | Can't import followed playlists or Spotify-curated ones like "Today's Top Hits". |
| `/playlists/{id}/tracks` renamed to `/playlists/{id}/items`, and the `tracks` field renamed to `items` | Same dates | Only affects code we'd write. |
| Batch `GET /tracks`, browse endpoints, and artist top tracks removed; search limit cut to 10 | Same dates | We don't need them. |

The endpoints we'd need are still available in Development Mode:
`GET /me/playlists`, `GET /playlists/{id}`, `GET /playlists/{id}/items`, `GET /me/tracks` (Liked
Songs).

Auth would be **Authorization Code + PKCE**, which needs no client secret and is safe for a
backend-less Android app. Options are the `spotify-auth` Android library or AppAuth, with a custom
`musicapp://callback` redirect. Tokens would go in `SecurePrefs`, like the existing API keys.

## Ways to get the track list

### A. Spotify "Download your data" file: **recommended first step**
Spotify account → Privacy → *Download your data* → "Account data". A ZIP arrives by email,
usually within a few days. It contains:
- `Playlist1.json` (sometimes more than one file): every playlist **you created**, with
  `name` and `items[].track.{trackName, artistName, albumName, trackUri}`.
- `YourLibrary.json`: Liked Songs (`tracks[].{artist, album, track, uri}`), plus saved albums
  and artists.

Pros: no API, no Premium, no 5-user cap, no developer account. Can't break when Spotify changes
the API. Fits the app's "no backend, no required keys" design, and parsing it is plain JSON.
Cons: takes days, only a snapshot, and doesn't include playlists you only follow.
**Check the field names against a real export before building the parser.** Third-party write-ups
show `trackName`/`artistName`/`albumName`, but Spotify doesn't officially document the schema.

### B. CSV from an export tool: easy add-on to A
Exportify (open source, runs in the browser, uses the user's own Spotify login) and TuneMyMusic
both export a playlist as CSV with track name, artist, and album columns. A CSV importer accepts
their files and any other tool that produces similar CSVs. Nothing to register on our side.

### C. Official Web API with in-app Spotify login: optional, for personal use
Live and one-tap, and it can re-sync. But it needs your own Premium, a Spotify developer app, and
each user registered by hand (5 maximum). It still can't read followed or editorial playlists.
Worth doing only if the app stays a personal or friends-only project. The client ID would be
entered in Settings like the other keys, never committed.

### D. Scrape the public web or embed player without login: **not recommended**
Libraries like SpotifyScraper get an anonymous token from `open.spotify.com/embed/...` and read
the web player's internal endpoints. This works for any public playlist, followed ones included,
but it is undocumented, breaks whenever Spotify changes its front end, and breaks the Terms of
Service. It's also the kind of automated access the 2026 changes were meant to stop. Keeping it
working would take ongoing effort.

> **Status:** implemented (options A and B): Library → "Upload Spotify file".

## Recommended plan

1. **Import screen**: add "Import playlist" to the Library. It uses the Storage Access Framework
   file picker (`ACTION_OPEN_DOCUMENT`) and needs no storage permission. It accepts:
   - `Playlist*.json` / `YourLibrary.json` from the Spotify data export (option A)
   - `.csv` from Exportify or TuneMyMusic (option B)
2. **Parser layer** (`data/spotify/`): turn each format into
   `ImportedPlaylist(name, tracks: List<ImportedTrack(title, artist, album)>)`. Cover it with unit
   tests using sample files, like `MistralQueryParserTest`.
3. **Matching**: for each track, build a `SongQuery(title, artist, alternates = [], searchQuery =
   "$artist - $title official audio")`. This skips Mistral, since the track is already known. Run
   it through `SongSearchRepository.search()` and take the top-ranked candidate. Show a review list
   with a confidence indicator and a "pick a different match" option that reuses
   `CandidatePickerScreen`. Only then start the downloads.
4. **Batch download**: create a local playlist with the Spotify playlist's name, then enqueue one
   `DownloadRepository.startDownload(..., targetPlaylistId)` per track. The existing WorkManager
   queue and the progress display in the Library already cover this.
5. **Quota and throttling**: a 200-track playlist can use up the YouTube Data API quota
   (100 units per search, 10k per day by default, so about 100 searches). Do batch imports with
   the NewPipe fallback directly, or throttle them, instead of spending the API quota.
6. _(Optional, later)_ Option C, "Connect Spotify" with PKCE, if live sync becomes worth the
   Premium requirement and 5-user cap.

## Legal note
Importing *metadata* (your own playlist names and track lists) is fine; it's your data. The audio
still comes from YouTube through the existing pipeline, so the README disclaimer about copyrighted
downloads applies unchanged.

## Sources
- [Spotify: February 2026 Web API Dev Mode Changes, migration guide](https://developer.spotify.com/documentation/web-api/tutorials/february-2026-migration-guide)
- [TechCrunch: Spotify changes developer mode API to require Premium accounts, limits test users (Feb 2026)](https://techcrunch.com/2026/02/06/spotify-changes-developer-mode-api-to-require-premium-accounts-limits-test-users/)
- [Vorp Labs: Spotify API changes 2026](https://vorplabs.com/agent-tools/spotify-api-changes)
- [Spotify Community: Extended Quota Mode eligibility (250k MAU, organizations only)](https://community.spotify.com/t5/Spotify-for-Developers/Clarification-on-Extended-Quota-Mode-Eligibility/td-p/7503072)
- [Spotify Support: Understanding your data](https://support.spotify.com/us/article/understanding-your-data/)
- [Analysis of the Spotify GDPR data export (Playlist1.json structure)](https://edbro.net/posts/an-analysis-of-the-spotify-gdpr-data-export/)
- [SpotifyScraper (example of the unofficial embed-token approach)](https://github.com/AliAkhtari78/SpotifyScraper)
