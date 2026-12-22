# MusicApp native PC apps

The PC versions of MusicApp, rebuilt as real native apps. They replace the old Compose Desktop app
(`desktopApp/`). Android (`app/`, `shared/`) is unchanged.

| Folder | What | Runs on |
|---|---|---|
| `src/MusicApp.Core` | Shared C# engine: library, playback queue, YouTube search and download, Discord, settings | Windows + Linux |
| `tests/MusicApp.Core.Tests` | xUnit tests for the engine (no UI, no network, no audio device) | Windows + Linux |
| `src/MusicApp.Presentation` | View models for the screens (Library, Search, Playlists, Settings, AI, phone sync, player bar); no UI toolkit | Windows + Linux |
| `tests/MusicApp.Presentation.Tests` | xUnit tests for the view models, including "every change happens on the UI thread" | Windows + Linux |
| `src/MusicApp.Windows` | WinUI 3 app (Windows App SDK, Mica, NavigationView, SMTC media keys, keyboard shortcuts, mini player, tray icon, taskbar buttons, Ask AI and AI settings, phone sync) | Windows 10 1809+ / 11 |
| `src/MusicApp.Linux` | GTK 4 + libadwaita app (Gir.Core), GStreamer audio (gapless, crossfade), MPRIS media keys, tray icon (StatusNotifierItem), mini player, keyboard shortcuts, headphone auto-pause (PulseAudio/PipeWire), Ask AI and AI settings, phone sync (host or pair) | Linux x64 |
| `tests/MusicApp.Windows.UiTests` | FlaUI tests of the published Windows app (not in the solution) | Windows |
| `packaging/windows` | Inno Setup script + `build.ps1` for `MusicApp-Setup-<version>.exe` | |
| `ci/windows-job.yml` | The Windows CI job, to paste into `.github/workflows/build-and-release.yml` | |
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
  The Windows app builds only on Windows (`windows-latest` in CI); elsewhere the solution build skips it.
- Windows installer: `pwsh native/packaging/windows/build.ps1` (needs Inno Setup 6.3+). It installs to
  `%LOCALAPPDATA%\Programs\MusicApp`, never into the data folder `%LOCALAPPDATA%\MusicApp`, and removes
  the old jpackage MSI first. That MSI was installed *into* the data folder and deletes its whole install
  folder on uninstall, so setup backs up `music-app.db` to `%LOCALAPPDATA%\MusicApp-backups`, disarms that
  delete, and moves the data folder aside (`MusicApp.keep-<stamp>`) around the uninstall; CI proves it
  with the real 0.2.0 MSI. See the top of `packaging/windows/MusicApp.iss`.
- Windows UI tests: `build.ps1 -SkipInstaller`, then `dotnet test native/tests/MusicApp.Windows.UiTests`.

## Linux desktop notes

- **Tray**: StatusNotifierItem + dbusmenu. KDE, XFCE, Cinnamon, MATE and Budgie show it; GNOME only with
  the AppIndicator extension. Without a tray, "Close button keeps playing in the background" is not offered.
- **Mini player**: GTK 4 apps can't keep themselves on top on Wayland (GNOME: Super+Space → Always on Top);
  on X11 the pin button asks the window manager (`_NET_WM_STATE_ABOVE`).
- **Headphones**: `pactl` (pulseaudio-utils, also for PipeWire) is watched; without it the setting is greyed out.

## Stages

1. **Stage 1 (this PR):** engine; library brought over from the old app (plus recovery when the
   database is empty but songs are in the music folder); player with queue, shuffle, repeat, media
   keys and pause-when-another-app-plays; YouTube search and download; playlists and Liked Songs;
   Settings (theme, Discord on/off, playback, storage, about); Discord "Listening to"; Windows .exe
   installer; Linux .deb/.rpm/.tar.gz. The old `desktopApp` is removed.
2. AI: Mistral, OpenRouter, Ollama / LM Studio, "Name that song", library chat.
3. Sync with the phone, library backup import/export, tray and mini player.
4. On-device AI (llama.cpp).
