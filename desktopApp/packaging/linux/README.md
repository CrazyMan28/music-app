# Linux packaging

How the Linux downloads are made. CI runs all of this on an Ubuntu runner (`build-linux` in
`.github/workflows/build-and-release.yml`); none of it needs a Fedora machine.

| File | What it does |
|---|---|
| `patch-deb-depends.sh` | Runs after jpackage builds the `.deb` (`patchDebDepends`). jpackage's dependency list names Ubuntu-24.04-only `t64` packages and has no VLC, so the control file is rewritten with portable `Depends` (`libasound2t64 \| libasound2`, ...) and VLC. |
| `build-rpm.sh`, `musicapp.spec` | Builds the `.rpm` from the jpackage app image (`packageReleaseRpm`). jpackage's own RPM turns automatic dependency generation off and cannot declare any, so the spec states them: soname `Requires` for the libraries the bundled JRE needs and `Recommends: vlc`. VLC is *recommended*, not required, because on Fedora it is only in RPM Fusion; the app explains how to enable it when it is missing. |
| `musicapp.desktop` | The RPM's menu entry, using the app icon jpackage puts in `/opt/musicapp/lib/MusicApp.png` (jpackage writes an equivalent entry into the `.deb`). |
| `verify-packages.sh` | Checks both packages after building: the runtime has the modules the app needs (`jdk.crypto.ec`, `java.naming`, ...), the control file and `Requires` are right, and the payload is complete. |
| `smoke-test.sh` | Starts the packaged app under Xvfb with "host sync" switched on, waits for its database in the XDG data directory, and checks the embedded sync hub answers over TLS. Proves the trimmed runtime, the Linux paths and the bundled SQLite and TLS stack work together. |

Install paths: the app is in `/opt/musicapp`, with `/usr/bin/musicapp` and a menu entry. Data is in
`~/.local/share/musicapp` (`$XDG_DATA_HOME/musicapp`).

Run it locally on Linux:

```
./gradlew :desktopApp:createReleaseDistributable :desktopApp:packageReleaseDeb :desktopApp:packageReleaseRpm
bash desktopApp/packaging/linux/verify-packages.sh desktopApp/build/compose/binaries/main-release
bash desktopApp/packaging/linux/smoke-test.sh desktopApp/build/compose/binaries/main-release/app/MusicApp
```
