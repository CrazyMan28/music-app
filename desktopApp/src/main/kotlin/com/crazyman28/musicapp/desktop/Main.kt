package com.crazyman28.musicapp.desktop

import androidx.compose.foundation.draganddrop.dragAndDropTarget
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.window.WindowDraggableArea
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draganddrop.DragAndDropEvent
import androidx.compose.ui.draganddrop.DragAndDropTarget
import androidx.compose.ui.draganddrop.awtTransferable
import androidx.compose.ui.input.key.KeyEvent
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.isAltPressed
import androidx.compose.ui.input.key.isCtrlPressed
import androidx.compose.ui.input.key.isMetaPressed
import androidx.compose.ui.input.key.isShiftPressed
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.type
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.ApplicationScope
import androidx.compose.ui.window.Tray
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.WindowPlacement
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.application
import androidx.compose.ui.window.isTraySupported
import androidx.compose.ui.window.rememberTrayState
import androidx.compose.ui.window.rememberWindowState
import com.crazyman28.musicapp.data.ai.DesktopOnDeviceAiEngine
import com.crazyman28.musicapp.data.localimport.LocalLibraryImporter
import com.crazyman28.musicapp.data.newpipe.NewPipeInit
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.desktop.di.desktopModule
import com.crazyman28.musicapp.desktop.drop.DropOverlay
import com.crazyman28.musicapp.desktop.drop.DroppedFiles
import com.crazyman28.musicapp.desktop.input.KeyModifiers
import com.crazyman28.musicapp.desktop.input.KeyboardShortcuts
import com.crazyman28.musicapp.desktop.input.ShortcutHandler
import com.crazyman28.musicapp.desktop.media.DesktopMediaIntegration
import com.crazyman28.musicapp.desktop.media.MediaCommand
import com.crazyman28.musicapp.desktop.settings.DesktopSettings
import com.crazyman28.musicapp.desktop.settings.DesktopSettingsSection
import com.crazyman28.musicapp.desktop.shell.MiniPlayerContent
import com.crazyman28.musicapp.desktop.sync.SyncHostController
import com.crazyman28.musicapp.desktop.sync.SyncHostSection
import com.crazyman28.musicapp.desktop.tray.TrayAction
import com.crazyman28.musicapp.desktop.tray.TrayMenuModel
import com.crazyman28.musicapp.desktop.window.SavedWindowState
import com.crazyman28.musicapp.desktop.window.ScreenArea
import com.crazyman28.musicapp.desktop.window.WindowStateMapping
import com.crazyman28.musicapp.desktop.window.WindowStateStore
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.VolumeControl
import com.crazyman28.musicapp.presence.DiscordPresenceController
import com.crazyman28.musicapp.sync.SyncCoordinator
import com.crazyman28.musicapp.ui.common.TextInputFocus
import com.crazyman28.musicapp.ui.settings.LocalPlatformSettingsSection
import com.crazyman28.musicapp.ui.shell.AppShell
import com.crazyman28.musicapp.ui.shell.DesktopShellOptions
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import com.crazyman28.musicapp.ui.theme.isDarkTheme
import com.crazyman28.musicapp.ui.theme.isPurple
import com.crazyman28.musicapp.util.AppPaths
import com.crazyman28.musicapp.util.OsFamily
import com.sun.jna.Native
import java.awt.Dimension
import java.awt.GraphicsEnvironment
import java.awt.Window as AwtWindow
import java.io.File
import javax.swing.SwingUtilities
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.launch
import org.koin.compose.KoinContext
import org.koin.core.context.startKoin

@OptIn(ExperimentalComposeUiApi::class, FlowPreview::class)
fun main() {
    AppIdentity.applyWindowsAppUserModelId()
    val koin = startKoin { modules(desktopModule) }.koin
    // Must run before any search/download: NewPipeExtractor (and Rhino JS decryption) needs
    // a one-time init. Packaged Windows builds also need jdk.dynalink in the jlink image -
    // see desktopApp nativeDistributions.modules.
    NewPipeInit.ensureInitialized()
    val appPreferences = koin.get<AppPreferences>()
    val desktopSettings = koin.get<DesktopSettings>()
    val playback = koin.get<PlaybackManager>()
    val volume = koin.get<VolumeControl>()
    val importer = koin.get<LocalLibraryImporter>()
    // Does nothing until this computer is connected to a host (or hosts one itself).
    koin.get<SyncCoordinator>().start()
    val syncHost = koin.get<SyncHostController>()
    syncHost.startIfEnabled()
    // "Listening to ..." on Discord. Sends nothing unless the user turned it on in Settings.
    val discordPresence = koin.get<DiscordPresenceController>().also { it.start() }

    val windowStateStore = WindowStateStore(File(AppPaths.default.dataDir, WindowStateStore.FILE_NAME))
    var savedWindow = WindowStateStore.sanitize(windowStateStore.load(), attachedScreens())
    val backgroundScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    val trayAvailable = isTraySupported

    application {
        val windowState = remember { WindowStateMapping.toWindowState(savedWindow) }
        var mainVisible by remember { mutableStateOf(true) }
        var miniPlayerOpen by remember { mutableStateOf(false) }
        var mainAwtWindow by remember { mutableStateOf<AwtWindow?>(null) }
        val searchRequests = remember { MutableStateFlow(0) }
        val messages = remember { Channel<String>(Channel.BUFFERED) }
        val uiScope = rememberCoroutineScope()
        val closeToTray by desktopSettings.closeToTray.collectAsState()
        val playbackState by playback.state.collectAsState()

        fun showMainWindow() {
            mainVisible = true
            windowState.isMinimized = false
            mainAwtWindow?.let { SwingUtilities.invokeLater { it.toFront(); it.requestFocus() } }
        }

        // Holds the media integration so quitting (from MPRIS, the tray or the window) can close it.
        val mediaHolder = remember { mutableListOf<DesktopMediaIntegration>() }

        fun quitApp() {
            savedWindow = WindowStateMapping.toSaved(windowState, savedWindow)
            quit(windowStateStore, savedWindow, syncHost, discordPresence, mediaHolder.firstOrNull(), koin.get(), ::exitApplication)
        }

        val media = remember {
            DesktopMediaIntegration(
                playback = playback,
                volume = volume,
                pauseForOtherApps = desktopSettings.pauseForOtherApps,
                onUi = { block -> SwingUtilities.invokeLater(block) },
                onRaise = ::showMainWindow,
                onQuit = { SwingUtilities.invokeLater { quitApp() } },
                scope = backgroundScope,
            ).also {
                mediaHolder += it
                it.start()
            }
        }

        val shortcuts = remember {
            ShortcutHandler(
                playback = playback,
                volume = volume,
                onFocusSearch = {
                    showMainWindow()
                    searchRequests.value += 1
                },
                onToggleMiniPlayer = { miniPlayerOpen = !miniPlayerOpen },
            )
        }

        fun onKey(event: KeyEvent): Boolean {
            if (event.type != KeyEventType.KeyDown) return false
            val primary = if (OsFamily.of() == OsFamily.MAC) event.isMetaPressed else event.isCtrlPressed
            val action = KeyboardShortcuts.actionFor(
                event.key,
                KeyModifiers(primary = primary, shift = event.isShiftPressed, alt = event.isAltPressed),
                textInputFocused = TextInputFocus.isActive,
            ) ?: return false
            shortcuts.handle(action)
            return true
        }

        if (trayAvailable) {
            AppTray(
                isPlaying = playbackState.isPlaying,
                hasMedia = playbackState.hasMedia,
                tooltip = TrayMenuModel.tooltip(playbackState.title, playbackState.artist, playbackState.hasMedia),
                miniPlayerOpen = miniPlayerOpen,
                onAction = { action ->
                    when (action) {
                        TrayAction.PLAY_PAUSE -> MediaCommand.PLAY_PAUSE.applyTo(playback)
                        TrayAction.NEXT -> MediaCommand.NEXT.applyTo(playback)
                        TrayAction.PREVIOUS -> MediaCommand.PREVIOUS.applyTo(playback)
                        TrayAction.SHOW -> showMainWindow()
                        TrayAction.MINI_PLAYER -> miniPlayerOpen = !miniPlayerOpen
                        TrayAction.QUIT -> quitApp()
                    }
                },
            )
        }

        Window(
            onCloseRequest = {
                // Closing to the tray needs a tray to come back from.
                if (closeToTray && trayAvailable) mainVisible = false else quitApp()
            },
            visible = mainVisible,
            title = "MusicApp",
            icon = AppIdentity.windowIcon,
            state = windowState,
            onKeyEvent = ::onKey,
        ) {
            LaunchedEffect(Unit) {
                val restored = savedWindow
                window.minimumSize = Dimension(SavedWindowState.MIN_WIDTH, SavedWindowState.MIN_HEIGHT)
                mainAwtWindow = window
                if (OsFamily.of() == OsFamily.WINDOWS) {
                    val hwnd = runCatching { Native.getWindowPointer(window) }.getOrNull()
                    backgroundScope.launch { media.attachWindow(hwnd) }
                }
                // AWT sizes a new window with guessed frame insets before the window manager reports
                // the real title bar and borders. Where they differ (seen with openbox), the restored
                // window came back a few pixels smaller on every launch. Re-applying the saved size
                // once the real frame is known makes the restore exact.
                if (windowState.placement == WindowPlacement.Floating) {
                    delay(FRAME_SETTLE_MS)
                    if (window.width != restored.width || window.height != restored.height) {
                        window.setSize(restored.width, restored.height)
                    }
                }
            }
            // Save the window as it changes too, so a crash or a forced shutdown keeps it.
            LaunchedEffect(Unit) {
                snapshotFlow { Triple(windowState.size, windowState.position, windowState.placement to windowState.isMinimized) }
                    .debounce(750)
                    .collect {
                        savedWindow = WindowStateMapping.toSaved(windowState, savedWindow)
                        backgroundScope.launch { windowStateStore.save(savedWindow) }
                    }
            }

            var dragging by remember { mutableStateOf(false) }
            val dropTarget = remember {
                object : DragAndDropTarget {
                    override fun onEntered(event: DragAndDropEvent) {
                        dragging = true
                    }

                    override fun onExited(event: DragAndDropEvent) {
                        dragging = false
                    }

                    override fun onEnded(event: DragAndDropEvent) {
                        dragging = false
                    }

                    override fun onDrop(event: DragAndDropEvent): Boolean {
                        dragging = false
                        val files = DroppedFiles.files(event.awtTransferable)
                        if (files.isEmpty()) return false
                        uiScope.launch {
                            messages.send("Adding to your library…")
                            messages.send(importer.import(files).message)
                        }
                        return true
                    }
                }
            }

            KoinContext {
                val accent by appPreferences.accent.collectAsState()
                val themeMode by appPreferences.themeMode.collectAsState()
                MusicAppTheme(accent = AccentOption.fromName(accent), darkTheme = themeMode.isDarkTheme(), purple = themeMode.isPurple) {
                    CompositionLocalProvider(
                        LocalPlatformSettingsSection provides { DesktopSettingsSection(desktopSettings, trayAvailable) },
                    ) {
                        Box(
                            Modifier.fillMaxSize().dragAndDropTarget(
                                shouldStartDragAndDrop = { event -> DroppedFiles.canImport(event.awtTransferable) },
                                target = dropTarget,
                            ),
                        ) {
                            AppShell(
                                appPreferences,
                                syncHostSection = { SyncHostSection(syncHost) },
                                desktop = DesktopShellOptions(
                                    volume = volume,
                                    onToggleMiniPlayer = { miniPlayerOpen = !miniPlayerOpen },
                                    searchRequests = searchRequests,
                                    overlay = { DropOverlay(visible = dragging) },
                                    messages = messages.receiveAsFlow(),
                                ),
                            )
                        }
                    }
                }
            }
        }

        if (miniPlayerOpen) {
            MiniPlayerWindow(
                appPreferences = appPreferences,
                playback = playback,
                onKey = ::onKey,
                onShowMainWindow = ::showMainWindow,
                onClose = { miniPlayerOpen = false },
            )
        }
    }
}

@Composable
private fun ApplicationScope.AppTray(
    isPlaying: Boolean,
    hasMedia: Boolean,
    tooltip: String,
    miniPlayerOpen: Boolean,
    onAction: (TrayAction) -> Unit,
) {
    val icon = AppIdentity.windowIcon ?: return
    Tray(
        icon = icon,
        state = rememberTrayState(),
        tooltip = tooltip,
        // Clicking the icon itself (double-click on Windows) brings the window back.
        onAction = { onAction(TrayAction.SHOW) },
    ) {
        TrayMenuModel.entries(isPlaying, hasMedia, miniPlayerOpen).forEach { entry ->
            val id = entry.id
            when {
                entry.label == null || id == null -> Separator()
                entry.checked != null -> CheckboxItem(entry.label, checked = entry.checked, enabled = entry.enabled) { onAction(id) }
                else -> Item(entry.label, enabled = entry.enabled) { onAction(id) }
            }
        }
    }
}

/**
 * The always-on-top mini player. Undecorated, so the whole window is a drag handle; it opens in the
 * bottom-right corner, above the taskbar.
 */
@Composable
private fun MiniPlayerWindow(
    appPreferences: AppPreferences,
    playback: PlaybackManager,
    onKey: (KeyEvent) -> Boolean,
    onShowMainWindow: () -> Unit,
    onClose: () -> Unit,
) {
    val state by playback.state.collectAsState()
    Window(
        onCloseRequest = onClose,
        title = "MusicApp mini player",
        icon = AppIdentity.windowIcon,
        state = rememberWindowState(
            position = WindowPosition.Aligned(Alignment.BottomEnd),
            size = DpSize(360.dp, 168.dp),
            placement = WindowPlacement.Floating,
        ),
        undecorated = true,
        resizable = false,
        alwaysOnTop = true,
        onKeyEvent = onKey,
    ) {
        val accent by appPreferences.accent.collectAsState()
        val themeMode by appPreferences.themeMode.collectAsState()
        MusicAppTheme(accent = AccentOption.fromName(accent), darkTheme = themeMode.isDarkTheme(), purple = themeMode.isPurple) {
            WindowDraggableArea {
                MiniPlayerContent(
                    state = state,
                    onTogglePlay = playback::togglePlayPause,
                    onNext = playback::skipNext,
                    onPrevious = playback::skipPrevious,
                    onSeek = playback::seekTo,
                    onShowMainWindow = onShowMainWindow,
                    onClose = onClose,
                )
            }
        }
    }
}

/** Stops everything that should end cleanly, saves the window, then exits. */
private fun quit(
    store: WindowStateStore,
    window: SavedWindowState,
    syncHost: SyncHostController,
    discordPresence: DiscordPresenceController,
    media: DesktopMediaIntegration?,
    onDeviceAi: DesktopOnDeviceAiEngine,
    exit: () -> Unit,
) {
    store.save(window)
    // Stop serving cleanly so the hub's database is closed before the process ends.
    syncHost.shutdown()
    // Clear "Listening to ..." now rather than when Discord notices the process is gone.
    discordPresence.shutdown()
    media?.close()
    // Free the on-device AI model (hundreds of MB of native memory) if one is loaded.
    onDeviceAi.close()
    exit()
}

/** The usable area of every attached screen, for putting a saved window back where it can be seen. */
private fun attachedScreens(): List<ScreenArea> = runCatching {
    if (GraphicsEnvironment.isHeadless()) return@runCatching emptyList()
    GraphicsEnvironment.getLocalGraphicsEnvironment().screenDevices.map { device ->
        val bounds = device.defaultConfiguration.bounds
        ScreenArea(bounds.x, bounds.y, bounds.width, bounds.height)
    }
}.getOrDefault(emptyList())

/** How long to wait for the window manager to report the real window frame after showing. */
private const val FRAME_SETTLE_MS = 400L
