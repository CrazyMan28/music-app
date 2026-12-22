# MusicApp native PC apps

The PC versions of MusicApp, rebuilt as real native apps. They replace the old Compose Desktop app
(`desktopApp/`). Android (`app/`, `shared/`) is unchanged.

| Folder | What | Runs on |
|---|---|---|
| `src/MusicApp.Core` | Shared C# engine: library, playback queue, YouTube search and download, Discord, settings | Windows + Linux |
| `tests/MusicApp.Core.Tests` | xUnit tests for the engine (no UI, no network, no audio device) | Windows + Linux |
| `src/MusicApp.Windows` | WinUI 3 app (Windows App SDK, Mica, NavigationView, SMTC media keys) | Windows 10 1809+ / 11 |
| `src/MusicApp.Linux` | GTK 4 + libadwaita app (Gir.Core), GStreamer audio, MPRIS media keys | Linux x64 |
| `packaging/windows` | Inno Setup script for `MusicApp-Setup-<version>.exe` | |
| `packaging/linux` | `.deb`, `.rpm` and `.tar.gz` | |

## Rules

- **Keep the user's library.** The apps open the same data folder and SQLite file as the old PC app
  (`AppPaths`, schema v3 in `shared/schemas/com.crazyman28.musicapp.data.db.AppDatabase/3.json`).
  They never drop, recreate or migrate tables destructively. Before opening the database, the app
  copies it to `backups/` (the newest 5 are kept).
- **Strict TDD.** Every behaviour in `MusicApp.Core` starts as a failing test. Tests use temp folders,
  fake HTTP handlers and fake platform services; they never touch the network or the real data folder.
- **No secrets in the repo.** API keys live in `ISecretStore`.
- Build: `dotnet build native/MusicApp.Native.slnx`. Test: `dotnet test native/MusicApp.Native.slnx`.
  The Windows app builds only on Windows (`windows-latest` in CI).

## Stages

1. **Stage 1 (this PR):** engine; library brought over from the old app (plus recovery when the
   database is empty but songs are in the music folder); player with queue, shuffle, repeat, media
   keys and pause-when-another-app-plays; YouTube search and download; playlists and Liked Songs;
   Settings (theme, Discord on/off, playback, storage, about); Discord "Listening to"; Windows .exe
   installer; Linux .deb/.rpm/.tar.gz. The old `desktopApp` is removed.
2. AI: Mistral, OpenRouter, Ollama / LM Studio, "Name that song", library chat.
3. Sync with the phone, library backup import/export, tray and mini player.
4. On-device AI (llama.cpp).
