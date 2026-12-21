package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.desktop.media.linux.MprisPlayerWatcher
import com.crazyman28.musicapp.desktop.media.linux.MprisServer
import com.crazyman28.musicapp.desktop.media.windows.WindowsAudioSessions
import com.crazyman28.musicapp.desktop.media.windows.WindowsMediaKeyHook
import com.crazyman28.musicapp.desktop.media.windows.WindowsSmtc
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.playback.VolumeControl
import com.crazyman28.musicapp.util.OsFamily
import com.sun.jna.Pointer
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import org.freedesktop.dbus.connections.impl.DBusConnection
import org.freedesktop.dbus.connections.impl.DBusConnectionBuilder

/**
 * Connects playback to the operating system, so MusicApp behaves like Spotify outside its window:
 *
 * - Windows: the media overlay (SMTC), which also delivers keyboard media keys and Bluetooth/wired
 *   headset buttons; a low-level media-key hook only if SMTC cannot start. Volume keys are left to
 *   Windows. Other apps' audio sessions are watched for "pause when another app plays sound".
 * - Linux: an MPRIS player on the session bus (media keys, GNOME/KDE media widget, playerctl), and
 *   the other MPRIS players for "pause when another app plays sound".
 *
 * Every part is optional: anything that fails to start is logged and skipped, never fatal.
 */
class DesktopMediaIntegration(
    private val playback: PlaybackManager,
    private val volume: VolumeControl?,
    private val pauseForOtherApps: StateFlow<Boolean>,
    /** Runs a block on the UI thread; the player is not thread-safe. */
    private val onUi: (() -> Unit) -> Unit,
    private val onRaise: () -> Unit,
    private val onQuit: () -> Unit,
    private val scope: CoroutineScope,
    private val os: OsFamily = OsFamily.of(),
) : AutoCloseable {
    private val closeables = mutableListOf<AutoCloseable>()
    private var watching: Job? = null

    /** Feeds playback state to the media overlay; cancelled in [close] before the overlay's thread goes away. */
    private var mirroring: Job? = null

    private fun command(command: MediaCommand) = onUi { command.applyTo(playback) }

    /** Starts what does not need the window: MPRIS on Linux, the audio-session watcher on Windows. */
    fun start() {
        when (os) {
            OsFamily.LINUX -> startLinux()
            OsFamily.WINDOWS -> {
                val sessions = WindowsAudioSessions().also { closeables += it }
                startOtherAudioWatch(
                    isOwnSource = { it == "pid:${ProcessHandle.current().pid()}" },
                    sampler = sessions::sample,
                )
            }
            OsFamily.MAC -> Unit
        }
    }

    /** Windows needs the main window's handle for the media overlay; called once it exists. */
    fun attachWindow(hwnd: Pointer?) {
        if (os != OsFamily.WINDOWS || hwnd == null) return
        val smtc = WindowsSmtc(hwnd, ::command)
        val started = runCatching { smtc.start() }
            .onFailure { log("Windows media overlay unavailable (${it.message}); using the media-key hook") }
            .isSuccess
        if (started) {
            closeables += smtc
            mirrorPlayback(smtc::update)
        } else {
            runCatching { smtc.close() }
            runCatching { WindowsMediaKeyHook(::command).also { it.start(); closeables += it } }
                .onFailure { log("Media keys unavailable: ${it.message}") }
        }
    }

    /** Sends every playback state to [update] until [close]. */
    internal fun mirrorPlayback(update: (PlaybackUiState) -> Unit) {
        mirroring?.cancel()
        mirroring = scope.launch { playback.state.collect(update) }
    }

    private fun startLinux() {
        val connection: DBusConnection = runCatching { DBusConnectionBuilder.forSessionBus().withShared(false).build() }
            .onFailure { log("No D-Bus session bus (${it.message}); media keys and the media widget are off") }
            .getOrNull() ?: return
        closeables += AutoCloseable { connection.close() }
        val server = MprisServer(
            connection = connection,
            state = playback.state,
            volume = volume?.volume,
            onCommand = { it.applyTo(playback) },
            onSeekTo = playback::seekTo,
            onSetVolume = { volume?.setVolume(it) },
            onRaise = onRaise,
            onQuit = onQuit,
            dispatch = onUi,
            scope = scope,
        )
        runCatching { server.start() }
            .onSuccess { closeables.add(0, server) }
            .onFailure { log("MPRIS unavailable: ${it.message}") }
        val watcher = MprisPlayerWatcher(connection, ownMetadata = { MprisMetadata.metadata(playback.state.value) }) { server.busName }
        startOtherAudioWatch(isOwnSource = { it == server.busName }, sampler = { AudioSourceSample(watcher.sample()) })
    }

    private fun startOtherAudioWatch(isOwnSource: (String) -> Boolean, sampler: () -> AudioSourceSample) {
        watching = OtherAudioPauseController(
            playback = playback,
            enabled = pauseForOtherApps,
            decider = OtherAudioPauseDecider(isOwnSource),
            sampler = sampler,
            onPause = { command(MediaCommand.PAUSE) },
            sampleContext = Dispatchers.IO,
        ).start(scope)
    }

    override fun close() {
        mirroring?.cancel()
        watching?.cancel()
        closeables.forEach { runCatching { it.close() } }
        closeables.clear()
    }

    private fun log(message: String) = System.err.println("MusicApp: $message")
}
