package com.crazyman28.musicapp.desktop.media.linux

import com.crazyman28.musicapp.desktop.media.MediaCommand
import com.crazyman28.musicapp.desktop.media.MprisMetadata
import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.launch
import org.freedesktop.dbus.DBusPath
import org.freedesktop.dbus.connections.impl.DBusConnection
import org.freedesktop.dbus.interfaces.Properties
import org.freedesktop.dbus.types.Variant

/**
 * Publishes MusicApp on the session bus as an MPRIS player, so Linux desktops treat it like any
 * other music app: keyboard and headset media keys (GNOME, KDE and most window managers route them
 * to MPRIS), the media widget in the GNOME/KDE panel with title, artist and art, and playerctl.
 *
 * Everything the bus asks for is handed to [dispatch] (the UI thread in the app) because the player
 * is not thread-safe; D-Bus calls arrive on dbus-java's worker threads.
 */
class MprisServer(
    private val connection: DBusConnection,
    private val state: StateFlow<PlaybackUiState>,
    private val volume: StateFlow<Int>?,
    private val onCommand: (MediaCommand) -> Unit,
    private val onSeekTo: (Long) -> Unit,
    private val onSetVolume: (Int) -> Unit,
    private val onRaise: () -> Unit,
    private val onQuit: () -> Unit,
    private val dispatch: (() -> Unit) -> Unit,
    private val scope: CoroutineScope,
) : AutoCloseable {
    /** The well-known name we got, e.g. org.mpris.MediaPlayer2.musicapp; null until [start]. */
    @Volatile
    var busName: String? = null
        private set

    private var announcer: Job? = null
    private val exported = Exported()

    /** Exports the player and takes a bus name; throws when the bus refuses (the caller logs and carries on). */
    fun start() {
        connection.exportObject(OBJECT_PATH, exported)
        busName = claimName()
        announcer = scope.launch {
            // Desktops update their widgets from PropertiesChanged; Position is polled by them, so
            // the once-a-second position ticks are not announced.
            combine(state, volume ?: flowOf(null)) { s, v -> Announced(s.copy(positionMs = 0), v) }
                .distinctUntilChanged()
                .collect { announced -> runCatching { announce(announced.state) } }
        }
    }

    /**
     * MPRIS asks a second instance to add ".instance<pid>"; that is also how two test players share
     * one bus.
     */
    private fun claimName(): String {
        val names = listOf(BUS_NAME, "$BUS_NAME.instance${ProcessHandle.current().pid()}", "$BUS_NAME.instance${System.nanoTime()}")
        var lastError: Exception? = null
        for (name in names) {
            try {
                connection.requestBusName(name)
                return name
            } catch (e: Exception) {
                lastError = e
            }
        }
        throw lastError ?: IllegalStateException("No MPRIS bus name available")
    }

    private fun announce(current: PlaybackUiState) {
        val changed = playerProperties(current) - "Position"
        connection.sendMessage(Properties.PropertiesChanged(OBJECT_PATH, PLAYER_INTERFACE, changed, emptyList()))
    }

    override fun close() {
        announcer?.cancel()
        runCatching { busName?.let(connection::releaseBusName) }
        runCatching { connection.unExportObject(OBJECT_PATH) }
    }

    private data class Announced(val state: PlaybackUiState, val volume: Int?)

    private fun rootProperties(): Map<String, Variant<*>> = mapOf(
        "CanQuit" to Variant(true),
        "CanRaise" to Variant(true),
        "HasTrackList" to Variant(false),
        "Identity" to Variant("MusicApp"),
        // Matches packaging/linux/musicapp.desktop, so the panel shows the app's icon.
        "DesktopEntry" to Variant("musicapp"),
        "SupportedUriSchemes" to Variant(emptyList<String>(), "as"),
        "SupportedMimeTypes" to Variant(emptyList<String>(), "as"),
    )

    private fun playerProperties(current: PlaybackUiState = state.value): Map<String, Variant<*>> {
        val hasMedia = current.hasMedia
        val metadata = MprisMetadata.metadata(current).mapValues { (key, value) -> variantOf(key, value) }
        return mapOf(
            "PlaybackStatus" to Variant(MprisMetadata.playbackStatus(current)),
            "LoopStatus" to Variant(
                when (current.repeatMode) {
                    com.crazyman28.musicapp.playback.RepeatMode.OFF -> "None"
                    com.crazyman28.musicapp.playback.RepeatMode.ONE -> "Track"
                    com.crazyman28.musicapp.playback.RepeatMode.ALL -> "Playlist"
                },
            ),
            "Rate" to Variant(1.0),
            "Shuffle" to Variant(current.shuffleEnabled),
            "Metadata" to Variant(metadata, "a{sv}"),
            "Volume" to Variant((volume?.value ?: 100) / 100.0),
            "Position" to Variant(MprisMetadata.positionMicros(current)),
            "MinimumRate" to Variant(1.0),
            "MaximumRate" to Variant(1.0),
            "CanGoNext" to Variant(hasMedia),
            "CanGoPrevious" to Variant(hasMedia),
            "CanPlay" to Variant(hasMedia),
            "CanPause" to Variant(hasMedia),
            "CanSeek" to Variant(hasMedia && current.durationMs > 0),
            "CanControl" to Variant(true),
        )
    }

    private fun variantOf(key: String, value: Any): Variant<*> = when {
        key == "mpris:trackid" -> Variant(DBusPath(value as String))
        value is List<*> -> Variant(value.map { it.toString() }, "as")
        else -> Variant(value)
    }

    private fun currentTrackId(): String = MprisMetadata.trackId(state.value.songId)

    /** The object on the bus. Only ever called by dbus-java, on its threads. */
    private inner class Exported : MediaPlayer2, MediaPlayer2Player, Properties {
        override fun getObjectPath(): String = OBJECT_PATH

        override fun Raise() = dispatch(onRaise)
        override fun Quit() = dispatch(onQuit)

        override fun Next() = command(MediaCommand.NEXT)
        override fun Previous() = command(MediaCommand.PREVIOUS)
        override fun Pause() = command(MediaCommand.PAUSE)
        override fun PlayPause() = command(MediaCommand.PLAY_PAUSE)
        override fun Stop() = command(MediaCommand.STOP)
        override fun Play() = command(MediaCommand.PLAY)

        override fun Seek(offset: Long) {
            val current = state.value
            if (!current.hasMedia) return
            val target = (current.positionMs + offset / 1_000L).coerceAtLeast(0L)
            dispatch { onSeekTo(if (current.durationMs > 0) target.coerceAtMost(current.durationMs) else target) }
        }

        override fun SetPosition(trackId: DBusPath, position: Long) {
            // The spec says to ignore requests for a track that is no longer current.
            if (trackId.path != currentTrackId() || position < 0) return
            dispatch { onSeekTo(position / 1_000L) }
        }

        override fun OpenUri(uri: String) = Unit

        @Suppress("UNCHECKED_CAST")
        override fun <A : Any?> Get(interfaceName: String, propertyName: String): A =
            (all(interfaceName)[propertyName] ?: Variant("")) as A

        override fun <A : Any?> Set(interfaceName: String, propertyName: String, value: A) {
            if (interfaceName != PLAYER_INTERFACE) return
            val raw = (value as? Variant<*>)?.value ?: value
            when (propertyName) {
                "Volume" -> (raw as? Number)?.toDouble()?.let { v ->
                    dispatch { onSetVolume((v.coerceIn(0.0, 1.0) * 100).roundToInt()) }
                }
            }
        }

        override fun GetAll(interfaceName: String): Map<String, Variant<*>> = all(interfaceName)

        private fun all(interfaceName: String): Map<String, Variant<*>> = when (interfaceName) {
            ROOT_INTERFACE -> rootProperties()
            PLAYER_INTERFACE -> playerProperties()
            else -> emptyMap()
        }

        private fun command(command: MediaCommand) = dispatch { onCommand(command) }
    }

    companion object {
        const val OBJECT_PATH = "/org/mpris/MediaPlayer2"
        const val BUS_NAME = "org.mpris.MediaPlayer2.musicapp"
        const val PLAYER_INTERFACE = "org.mpris.MediaPlayer2.Player"
        const val ROOT_INTERFACE = "org.mpris.MediaPlayer2"
    }
}
