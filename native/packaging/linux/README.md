# Linux packaging (native app)

How the Linux downloads of the GTK 4 app (`native/src/MusicApp.Linux`) are made and checked. CI runs
all of it on `ubuntu-latest` (`native/ci/linux-job.yml`); none of it needs Fedora.

| File | What it does |
|---|---|
| `build-packages.sh [out]` | `dotnet publish` (self-contained, Release) and builds `musicapp_<ver>_amd64.deb`, `musicapp-<ver>-1.x86_64.rpm` and `MusicApp-<ver>-linux-x64.tar.gz`. Version: `<Version>` in `native/Directory.Build.props`. |
| `package-lib.sh` | Helpers: version, Debian control/Depends, schema-v3 seed SQL, free X display, ... Tested by `test-package-lib.sh`. |
| `musicapp.spec`, `postinst` | RPM spec and the .deb's post-install (removes the old app's stale menu entry). |
| `smoke-test.sh [musicapp]` | Opens a seeded schema-v3 library (2 songs, like an upgrade from the old app) in the installed app under Xvfb, and checks through AT-SPI (`smoke_check.py`) that both songs are listed, one plays (MPRIS), and Settings has the Discord switch. Screenshots and the app log go to `$SMOKE_OUT`. |
| `generate-icons.sh` | Renders the hicolor icons (16–512 px) committed under `src/MusicApp.Linux/data/icons`. |

Installed layout: the app in `/opt/musicapp` (`/usr/bin/musicapp` links to it), menu entry
`io.github.crazyman28.MusicApp.desktop`, icons in `/usr/share/icons/hicolor`, AppStream data in
`/usr/share/metainfo`. The packages are called `musicapp` like the old app's, so they upgrade it in
place. The library in `~/.local/share/musicapp` (`$XDG_DATA_HOME/musicapp`) is never touched by the
packages.

Requirements: libadwaita 1.5 and GTK 4.12 or newer (Ubuntu 24.04+, Debian 13+, Fedora 40+). Audio is
GStreamer; M4A/AAC downloads need `gstreamer1.0-libav` (Fedora: `gstreamer1-plugin-libav`).

Locally (Ubuntu):

```
sudo apt-get install libgtk-4-1 libadwaita-1-0 gstreamer1.0-plugins-{base,good} gstreamer1.0-libav rpm \
  xvfb xdotool imagemagick sqlite3 dbus at-spi2-core python3-pyatspi
bash native/packaging/linux/build-packages.sh native/artifacts/linux
sudo apt-get install ./native/artifacts/linux/musicapp_*_amd64.deb
bash native/packaging/linux/smoke-test.sh /usr/bin/musicapp
```

Run from source on a throwaway library: `MUSICAPP_DATA_DIR=$(mktemp -d) dotnet run --project native/src/MusicApp.Linux`.
`MUSICAPP_DATA_DIR=/abs/path` points the app at another data folder; `MUSICAPP_AUDIO_SINK=fakesink`
plays into nothing (no sound card needed).
