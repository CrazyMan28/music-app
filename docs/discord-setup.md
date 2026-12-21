# Discord "Listening to" setup

MusicApp can show what you're playing on your Discord profile: **Listening to MusicApp**, the song,
the artist, the cover art and a bar with the time played and left. It is off until you turn it on in
**Settings → Discord → Share what I'm listening to on Discord**, and nothing is sent to Discord while
it's off.

| | Windows / Linux | Android |
|---|---|---|
| How it talks to Discord | Discord's local connection to the **Discord app on the same computer** (the official desktop Rich Presence connection) | **Discord Social SDK**, signed in with your Discord account |
| What you do | Turn sharing on. Have the Discord desktop app running. | Turn sharing on and press **Connect**: Discord (or a browser) asks you to allow MusicApp, then you're back in the app. |
| Updates | Play, pause, seek and song changes; cleared on stop, on switching off, on Disconnect and when the app closes | The same; when the app is closed, Discord clears it as the connection ends |

If Discord isn't running or can't be reached, the switch stays on, Settings says what's wrong, and the
music keeps playing. MusicApp retries by itself on a computer; on Android press **Connect** again.

The *switch* syncs between your devices ([sync](sync.md)); the Discord *sign-in* never does, so a
device only shows your music on Discord after you connected it there.

## Why two different ways

- **Windows/Linux**: Discord's desktop app already offers Rich Presence over a local connection
  (named pipe `\\.\pipe\discord-ipc-0` on Windows, a socket in `$XDG_RUNTIME_DIR` on Linux). It needs
  no sign-in, no download and no extra files in the installer, and it is what the Social SDK itself
  uses for desktop presence. The Social SDK's desktop binaries are behind a Discord login and may not
  be redistributed from a public repository, so shipping them would gain nothing.
- **Android**: there is no Discord desktop app to talk to, so the app uses the Social SDK, which signs
  in with OAuth (PKCE, no client secret anywhere in the app) and keeps the refresh token encrypted on
  the phone (Android Keystore). The SDK is not redistributable either, which is why it is fetched from a
  **private** repository at build time (below). Builds without it work normally and Settings says that
  Discord isn't included.

## One-time setup in the Discord Developer Portal

Only the app's owner does this, once. Never share, copy or reset the **Client Secret**: MusicApp
doesn't use one.

1. Go to <https://discord.com/developers/applications>, **New Application**, name it **MusicApp**
   (this name is what profiles show: "Listening to MusicApp").
2. **General Information**: copy the **Application ID**. It is public, not a secret. MusicApp's is
   `1584451436337696870`, set in `gradle.properties` as `discordAppId` (or the `DISCORD_APP_ID`
   environment variable for a different app).
3. **OAuth2 → Redirects**: add these exactly, then **Save Changes**:
   - `discord-1584451436337696870:/authorize/callback` (Android sign-in)
   - `http://127.0.0.1/callback` (desktop sign-in through the SDK, kept for later)
4. **OAuth2**: turn **Public Client** on. The sign-in then needs no server or secret.
5. **Getting Started** (Social SDK): fill in the short form to enable the Social SDK for the app.
6. **Rich Presence → Art Assets**: upload [`docs/discord/musicapp_logo.png`](discord/musicapp_logo.png)
   (1024×1024) with the name **`musicapp_logo`**. It is shown when a song has no cover art, and as the
   small badge when it has.
7. **Downloads** (Social SDK): download the latest C++ SDK zip (`DiscordSocialSdk-<version>.zip`);
   its Android library is what the app needs.

## Building Android with Discord

The SDK must not go into this public repository.

1. Create a **private** repository, e.g. `CrazyMan28/discord-social-sdk`. Discord's download
   (`DiscordSocialSdk-<version>.zip`, about 750 MB with every platform) is too big to commit, since GitHub
   refuses files over 100 MB, so either:
   - open the zip, find the Android library (`discord_partner_sdk.aar`) and commit **only that file**, or
   - create a **Release** in the private repository and attach the whole zip (or the `.aar`) to it;
     CI downloads it from the latest release and takes the `.aar` out.
2. Create a fine-grained GitHub token with **Contents: Read-only** on that repository only.
3. In this repository: **Settings → Secrets and variables → Actions**:
   - secret **`DISCORD_SDK_TOKEN`** = that token
   - optional variable **`DISCORD_SDK_REPO`** = `owner/name` if it isn't `CrazyMan28/discord-social-sdk`

CI then builds the APK with Discord (the *Android build with Discord SDK* job, and the released APK).
Without the secret those builds skip Discord and still pass.

To build locally, point Gradle at the `.aar` (the NDK and CMake 3.22.1 must be installed):

```bash
DISCORD_SOCIAL_SDK_AAR=/path/to/discord_partner_sdk.aar ./gradlew :app:assembleDebug
```

or put `discordSocialSdkAar=/path/to/discord_partner_sdk.aar` in `~/.gradle/gradle.properties`.

What that switches on: the JNI bridge in `app/src/discordSdk/cpp`, Discord's sign-in activity for
`discord-<APP_ID>:/authorize/callback` (`app/src/discordSdk/AndroidManifest.xml`) and
`BuildConfig.DISCORD_SDK`.

## Troubleshooting

| Settings says | Meaning |
|---|---|
| Discord isn't running on this computer | Start the Discord desktop app; MusicApp connects by itself within about 15 seconds. The browser version of Discord can't show Rich Presence. |
| Discord refused the connection | The Application ID in the build is wrong or the app was deleted in the portal. |
| This build of MusicApp doesn't include Discord's SDK | An Android build made without the SDK (above). |
| Your Discord sign-in has expired | Press **Connect** and allow MusicApp again. |
| Nothing shows on the profile | In Discord: **User Settings → Activity Privacy → Share your detected activities** must be on. |

## Where the code is

- `shared/.../presence/`: what is shown (`PresenceMapper`), when it is resent (`PresenceDecider`,
  rate limited, seeks under 2 s ignored) and the fail-closed `DiscordPresenceController`.
- `shared/src/desktopMain/.../presence/`: the desktop IPC client.
- `app/.../presence/`: the Android transport, token store and JNI bridge (`NativeDiscordBridge`).
- Tests: `shared/src/desktopTest/.../presence/` (including a fake Discord on a real socket) and
  `app/src/test/.../presence/`.
