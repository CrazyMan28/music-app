package com.crazyman28.musicapp.desktop

import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.application
import androidx.compose.ui.window.rememberWindowState
import com.crazyman28.musicapp.data.ai.DesktopOnDeviceAiEngine
import com.crazyman28.musicapp.data.newpipe.NewPipeInit
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.desktop.di.desktopModule
import com.crazyman28.musicapp.desktop.sync.SyncHostController
import com.crazyman28.musicapp.desktop.sync.SyncHostSection
import com.crazyman28.musicapp.presence.DiscordPresenceController
import com.crazyman28.musicapp.sync.SyncCoordinator
import com.crazyman28.musicapp.ui.shell.AppShell
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import com.crazyman28.musicapp.ui.theme.isDarkTheme
import org.koin.compose.KoinContext
import org.koin.core.context.startKoin

fun main() {
    AppIdentity.applyWindowsAppUserModelId()
    val koin = startKoin { modules(desktopModule) }.koin
    // Must run before any search/download: NewPipeExtractor (and Rhino JS decryption) needs
    // a one-time init. Packaged Windows builds also need jdk.dynalink in the jlink image -
    // see desktopApp nativeDistributions.modules.
    NewPipeInit.ensureInitialized()
    val appPreferences = koin.get<AppPreferences>()
    // Does nothing until this computer is connected to a host (or hosts one itself).
    koin.get<SyncCoordinator>().start()
    val syncHost = koin.get<SyncHostController>()
    syncHost.startIfEnabled()
    // "Listening to ..." on Discord. Sends nothing unless the user turned it on in Settings.
    val discordPresence = koin.get<DiscordPresenceController>().also { it.start() }

    application {
        Window(
            onCloseRequest = {
                // Stop serving cleanly so the hub's database is closed before the process ends.
                syncHost.shutdown()
                // Clear "Listening to ..." now rather than when Discord notices the process is gone.
                discordPresence.shutdown()
                // Free the on-device AI model (hundreds of MB of native memory) if one is loaded.
                koin.get<DesktopOnDeviceAiEngine>().close()
                exitApplication()
            },
            title = "MusicApp",
            icon = AppIdentity.windowIcon,
            state = rememberWindowState(width = 480.dp, height = 860.dp),
        ) {
            KoinContext {
                val accent by appPreferences.accent.collectAsState()
                val themeMode by appPreferences.themeMode.collectAsState()
                MusicAppTheme(accent = AccentOption.fromName(accent), darkTheme = themeMode.isDarkTheme()) {
                    AppShell(appPreferences, syncHostSection = { SyncHostSection(syncHost) })
                }
            }
        }
    }
}
