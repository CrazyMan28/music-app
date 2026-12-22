package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.util.LinuxOsRelease
import com.crazyman28.musicapp.util.OsFamily
import java.io.File
import java.net.URI
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import uk.co.caprica.vlcj.factory.MediaPlayerFactory
import uk.co.caprica.vlcj.factory.discovery.NativeDiscovery
import uk.co.caprica.vlcj.player.base.MediaPlayer
import uk.co.caprica.vlcj.player.base.MediaPlayerEventAdapter

/**
 * Desktop's PlaybackManager actual, backed by VLCJ (libVLC).
 *
 * The packaged Windows build ships a bundled VLC runtime under the Compose application
 * resources directory. VLCJ objects wrap native resources and **must** be retained as hard
 * references for as long as playback is used — letting [MediaPlayerFactory] become eligible for
 * GC is a classic VLCJ failure mode where media may prepare but never actually play (and where
 * finished/playing events stop reaching Java).
 */
class DesktopPlaybackManager(
    private val playlistRepository: PlaylistRepository,
) : PlaybackManager, VolumeControl {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var playerInitializationError: Throwable? = null

    /**
     * Hard reference required by VLCJ. Do not make this a local/temporary in the player lazy
     * initializer — GC of the factory breaks native event delivery and playback.
     */
    private var mediaPlayerFactory: MediaPlayerFactory? = null

    /**
     * VLCJ loads the native libVLC runtime while constructing the factory. Do not make app
     * startup depend on a machine-wide VLC installation; initialize it only when playback is
     * requested and surface a useful UI error when the optional backend is unavailable.
     */
    private val player: MediaPlayer? by lazy(LazyThreadSafetyMode.NONE) {
        runCatching {
            val created = DesktopPlaybackSupport.createMediaPlayer()
            mediaPlayerFactory = created.factory
            created.mediaPlayer.also(::registerListeners)
        }
            .onFailure { playerInitializationError = it }
            .getOrNull()
    }

    private var queueSongs: List<SongEntity> = emptyList()
    private var currentIndex: Int = 0
    private val durationsPersisted = mutableSetOf<Long>()
    private var positionTicker: Job? = null

    private val _state = MutableStateFlow(PlaybackUiState(connected = true))
    override val state: StateFlow<PlaybackUiState> = _state.asStateFlow()

    private val volumeLevel = VolumeLevel()
    override val volume: StateFlow<Int> = volumeLevel.value

    /**
     * The app's own volume, applied to libVLC (whose 100 is unity gain). Setting it never loads
     * libVLC: until something plays, the value is only remembered and applied on the next start.
     */
    override fun setVolume(volume: Int) {
        volumeLevel.set(volume)
        applyVolume()
    }

    private fun applyVolume() {
        if (mediaPlayerFactory == null) return
        runCatching { player?.audio()?.setVolume(volumeLevel.value.value) }
    }

    private fun registerListeners(mediaPlayer: MediaPlayer) {
        mediaPlayer.events().addMediaPlayerEventListener(object : MediaPlayerEventAdapter() {
            override fun playing(mediaPlayer: MediaPlayer) {
                // libVLC can reset the volume when new media starts; re-apply ours.
                mediaPlayer.submit { runCatching { mediaPlayer.audio().setVolume(volumeLevel.value.value) } }
                _state.value = _state.value.copy(isPlaying = true, isBuffering = false)
                startPositionTicker()
            }

            override fun paused(mediaPlayer: MediaPlayer) {
                _state.value = _state.value.copy(isPlaying = false)
                positionTicker?.cancel()
            }

            override fun buffering(mediaPlayer: MediaPlayer, newCache: Float) {
                _state.value = _state.value.copy(isBuffering = newCache < 100f)
            }

            override fun finished(mediaPlayer: MediaPlayer) {
                // VLCJ registers internal ResetMediaEventHandler + RepeatPlayEventHandler that
                // stop() (and optionally play() again when controls().setRepeat(true)) on the
                // media-player task executor. Calling back into LibVLC from this native thread
                // is forbidden; also avoid racing stop() via Dispatchers.Main — submit onto the
                // same serial executor so queue/OFF advance runs after the reset stop.
                if (_state.value.repeatMode == RepeatMode.ONE) return
                mediaPlayer.submit { advanceAfterFinish() }
            }

            override fun error(mediaPlayer: MediaPlayer) {
                _state.value = _state.value.copy(isPlaying = false, errorMessage = "Can't play this song.")
            }

            override fun lengthChanged(mediaPlayer: MediaPlayer, newLength: Long) {
                _state.value = _state.value.copy(durationMs = newLength.coerceAtLeast(0L))
            }
        })
    }

    private fun playerOrReportUnavailable(): MediaPlayer? = player ?: run {
        _state.value = _state.value.copy(
            isPlaying = false,
            isBuffering = false,
            errorMessage = DesktopPlaybackSupport.unavailableMessage(
                os = OsFamily.of(),
                initializationFailed = playerInitializationError != null,
            ),
        )
        null
    }

    private fun reportPlaybackFailure(cause: Throwable? = null) {
        cause?.let { System.err.println("MusicApp desktop playback failed: ${it.message ?: it::class.simpleName}") }
        positionTicker?.cancel()
        _state.value = _state.value.copy(
            isPlaying = false,
            isBuffering = false,
            errorMessage = when {
                cause == null -> "Couldn't play this song."
                cause.message?.contains("libvlc", ignoreCase = true) == true ->
                    DesktopPlaybackSupport.unavailableMessage(os = OsFamily.of(), initializationFailed = true)
                else -> "Couldn't play this song: ${cause.message ?: "the media file could not be opened"}"
            },
        )
    }

    private fun startPositionTicker() {
        val mediaPlayer = player ?: return
        positionTicker?.cancel()
        positionTicker = scope.launch {
            while (isActive) {
                val status = runCatching { mediaPlayer.status() }.getOrElse {
                    reportPlaybackFailure(it)
                    return@launch
                }
                val positionMs = status.time().coerceAtLeast(0L)
                val durationMs = status.length().coerceAtLeast(0L)
                _state.value = _state.value.copy(positionMs = positionMs, durationMs = durationMs)
                persistDurationIfUnknown(_state.value.songId, durationMs)
                delay(500)
            }
        }
    }

    private fun persistDurationIfUnknown(songId: Long?, durationMs: Long) {
        if (songId == null || durationMs <= 0L || !durationsPersisted.add(songId)) return
        val song = queueSongs.firstOrNull { it.id == songId } ?: return
        if (song.durationMs > 0L) return
        scope.launch { playlistRepository.updateSongDuration(songId, durationMs) }
    }

    /**
     * Advances after end-of-track for ALL / OFF. RepeatMode.ONE is handled by VLCJ's built-in
     * [uk.co.caprica.vlcj.player.base.ControlsApi.setRepeat] path.
     */
    private fun advanceAfterFinish() {
        when (_state.value.repeatMode) {
            RepeatMode.ONE -> Unit
            RepeatMode.ALL -> {
                if (playOrder.isEmpty()) return
                orderPosition = (orderPosition + 1) % playOrder.size
                currentIndex = playOrder[orderPosition]
                playCurrent()
            }
            RepeatMode.OFF -> {
                if (orderPosition < playOrder.lastIndex) {
                    orderPosition++
                    currentIndex = playOrder[orderPosition]
                    playCurrent()
                } else {
                    _state.value = _state.value.copy(isPlaying = false)
                }
            }
        }
    }

    private var playOrder: List<Int> = emptyList()
    private var orderPosition: Int = 0

    override fun playSong(songs: List<SongEntity>, startIndex: Int) {
        if (songs.isEmpty()) return
        _state.value = _state.value.copy(errorMessage = null, shuffleEnabled = false)
        queueSongs = songs
        playOrder = songs.indices.toList()
        orderPosition = playOrder.indexOf(startIndex.coerceIn(0, songs.lastIndex)).coerceAtLeast(0)
        currentIndex = playOrder[orderPosition]
        _state.value = _state.value.copy(queue = songs, currentIndex = currentIndex)
        playCurrent()
    }

    override fun playShuffled(songs: List<SongEntity>) {
        if (songs.isEmpty()) return
        queueSongs = songs
        playOrder = songs.indices.shuffled()
        orderPosition = 0
        currentIndex = playOrder[orderPosition]
        _state.value = _state.value.copy(errorMessage = null, shuffleEnabled = true, queue = songs, currentIndex = currentIndex)
        playCurrent()
    }

    private fun playCurrent() {
        val song = queueSongs.getOrNull(currentIndex) ?: return
        positionTicker?.cancel()
        _state.value = _state.value.copy(
            songId = song.id,
            title = song.title,
            artist = song.artist,
            artworkUrl = song.thumbnailUrl,
            positionMs = 0L,
            currentIndex = currentIndex,
            errorMessage = null,
        )
        val mediaPlayer = playerOrReportUnavailable() ?: return
        val mediaMrl = DesktopPlaybackSupport.resolveMediaMrl(song.localUri).getOrElse {
            reportPlaybackFailure(it)
            return
        }
        // Keep VLCJ's single-track repeat flag in sync whenever we (re)start media.
        runCatching { mediaPlayer.controls().setRepeat(_state.value.repeatMode == RepeatMode.ONE) }
        val started = runCatching { mediaPlayer.media().play(mediaMrl) }.getOrElse {
            reportPlaybackFailure(it)
            return
        }
        if (!started) reportPlaybackFailure()
    }

    override fun playNext(song: SongEntity) {
        if (queueSongs.isEmpty()) {
            playSong(listOf(song), 0)
            return
        }
        val insertAt = currentIndex + 1
        queueSongs = queueSongs.toMutableList().apply { add(insertAt.coerceIn(0, size), song) }
        playOrder = queueSongs.indices.toList()
        _state.value = _state.value.copy(queue = queueSongs)
    }

    override fun addToQueue(song: SongEntity) {
        if (queueSongs.isEmpty()) {
            playSong(listOf(song), 0)
            return
        }
        queueSongs = queueSongs + song
        playOrder = queueSongs.indices.toList()
        _state.value = _state.value.copy(queue = queueSongs)
    }

    override fun removeFromQueue(index: Int) {
        if (index !in queueSongs.indices) return
        queueSongs = queueSongs.toMutableList().apply { removeAt(index) }
        playOrder = queueSongs.indices.toList()
        if (currentIndex > index) currentIndex--
        orderPosition = playOrder.indexOf(currentIndex).coerceAtLeast(0)
        _state.value = _state.value.copy(queue = queueSongs, currentIndex = currentIndex)
    }

    override fun removeSongEverywhere(songId: Long) {
        val index = queueSongs.indexOfFirst { it.id == songId }
        if (index >= 0) removeFromQueue(index)
    }

    override fun skipToQueueIndex(index: Int) {
        if (index !in queueSongs.indices) return
        currentIndex = index
        orderPosition = playOrder.indexOf(index).coerceAtLeast(0)
        playCurrent()
    }

    override fun togglePlayPause() {
        val mediaPlayer = playerOrReportUnavailable() ?: return
        runCatching {
            if (mediaPlayer.status().isPlaying) mediaPlayer.controls().pause() else mediaPlayer.controls().play()
        }.onFailure(::reportPlaybackFailure)
    }

    override fun pause() {
        val mediaPlayer = playerOrReportUnavailable() ?: return
        // setPause(true) only ever pauses, also while VLC is still opening or buffering the song.
        runCatching { mediaPlayer.controls().setPause(true) }.onFailure(::reportPlaybackFailure)
    }

    override fun seekTo(positionMs: Long) {
        val mediaPlayer = playerOrReportUnavailable() ?: return
        runCatching { mediaPlayer.controls().setTime(positionMs) }
            .onSuccess { _state.value = _state.value.copy(positionMs = positionMs) }
            .onFailure(::reportPlaybackFailure)
    }

    override fun skipNext() {
        if (playOrder.isEmpty()) return
        orderPosition = (orderPosition + 1) % playOrder.size
        currentIndex = playOrder[orderPosition]
        playCurrent()
    }

    override fun skipPrevious() {
        if (playOrder.isEmpty()) return
        orderPosition = (orderPosition - 1 + playOrder.size) % playOrder.size
        currentIndex = playOrder[orderPosition]
        playCurrent()
    }

    override fun toggleShuffle() {
        val enabled = !_state.value.shuffleEnabled
        playOrder = if (enabled) queueSongs.indices.shuffled() else queueSongs.indices.toList()
        orderPosition = playOrder.indexOf(currentIndex).coerceAtLeast(0)
        _state.value = _state.value.copy(shuffleEnabled = enabled)
    }

    override fun cycleRepeatMode() {
        val next = when (_state.value.repeatMode) {
            RepeatMode.OFF -> RepeatMode.ONE
            RepeatMode.ONE -> RepeatMode.ALL
            RepeatMode.ALL -> RepeatMode.OFF
        }
        _state.value = _state.value.copy(repeatMode = next)
        // Prefer VLCJ's built-in single-track repeat so finished → stop → play stays on the
        // native-safe executor and does not race our queue-advance path.
        runCatching { player?.controls()?.setRepeat(next == RepeatMode.ONE) }
            .onFailure(::reportPlaybackFailure)
    }

    override fun stop() {
        runCatching { player?.controls()?.stop() }.onFailure(::reportPlaybackFailure)
        queueSongs = emptyList()
        playOrder = emptyList()
        _state.value = _state.value.copy(
            songId = null,
            queue = emptyList(),
            isPlaying = false,
            positionMs = 0L,
            durationMs = 0L,
            errorMessage = null,
        )
    }
}

internal data class CreatedMediaPlayer(
    val factory: MediaPlayerFactory,
    val mediaPlayer: MediaPlayer,
)

internal object DesktopPlaybackSupport {
    /**
     * VLCJ's [uk.co.caprica.vlcj.player.base.MediaApi.play] treats strings matching `.+://.*` as
     * locations and everything else as filesystem paths (`libvlc_media_new_path`). On Windows that
     * means a native absolute path (`C:\...`) is correct; a `file:///` URI also works as a
     * location. We validate the file exists, then pass the absolute path so local downloads open
     * via the path API.
     */
    fun resolveMediaMrl(localUri: String): Result<String> = runCatching {
        val parsed = URI(localUri)
        val file = if (parsed.scheme.equals("file", ignoreCase = true)) {
            File(parsed)
        } else {
            null
        }
        if (file != null) {
            check(file.isFile) { "Downloaded audio file is missing." }
            file.absolutePath
        } else {
            localUri
        }
    }

    fun createMediaPlayer(): CreatedMediaPlayer {
        val bundledVlc = findBundledVlcDirectory()
        val args = factoryArguments(bundledVlc)
        val factory = if (bundledVlc != null) {
            configureBundledVlcRuntime(bundledVlc)
            // Skip default discovery so a mismatched system VLC install cannot win over the
            // runtime we ship in the Windows package. JNA loads libvlc from jna.library.path.
            MediaPlayerFactory(null as NativeDiscovery?, *args)
        } else {
            MediaPlayerFactory(*args)
        }
        return CreatedMediaPlayer(factory, factory.mediaPlayers().newMediaPlayer())
    }

    internal fun factoryArguments(bundledVlc: File?): Array<String> {
        val args = mutableListOf(
            "--intf=dummy",
            "--no-video-title-show",
            "--quiet",
        )
        val plugins = bundledVlc?.resolve("plugins")
        if (plugins != null && plugins.isDirectory) {
            // libVLC needs an explicit plugin path when loaded from a non-standard directory;
            // without it demux/codec plugins never load and downloaded audio won't play.
            args += "--plugin-path=${plugins.absolutePath}"
        }
        return args.toTypedArray()
    }

    internal fun findBundledVlcDirectory(os: OsFamily = OsFamily.of()): File? {
        val resourcesDir = System.getProperty("compose.application.resources.dir")?.let(::File)
        return listOfNotNull(
            resourcesDir?.resolve("vlc"),
            resourcesDir,
            File(System.getProperty("user.dir"), "vlc"),
        ).firstOrNull { directory -> hasVlcLibraries(directory, os) }
    }

    /**
     * Whether [directory] holds the libVLC core libraries for [os]. Linux packages normally rely on
     * the system VLC instead of a bundled copy, so this returns false there unless someone drops a
     * `libvlc.so[.N]` next to the app.
     */
    internal fun hasVlcLibraries(directory: File, os: OsFamily): Boolean {
        val names = directory.list()?.toSet() ?: return false
        return when (os) {
            OsFamily.WINDOWS -> "libvlc.dll" in names && "libvlccore.dll" in names
            OsFamily.MAC -> "libvlc.dylib" in names && "libvlccore.dylib" in names
            OsFamily.LINUX -> names.any { it == "libvlc.so" || it.startsWith("libvlc.so.") } &&
                names.any { it == "libvlccore.so" || it.startsWith("libvlccore.so.") }
        }
    }

    /** What to tell the user when libVLC could not be started. */
    internal fun unavailableMessage(
        os: OsFamily,
        initializationFailed: Boolean,
        osRelease: () -> LinuxOsRelease = { LinuxOsRelease.read() },
    ): String = when {
        os == OsFamily.LINUX -> {
            // Linux builds use the system VLC rather than shipping one, so a missing VLC is the
            // overwhelmingly likely cause. Tell the user how to get it on their distribution.
            val how = osRelease().vlcInstallHint() ?: "install it with your package manager"
            "Playback needs VLC. To fix it, $how. Then restart MusicApp."
        }
        initializationFailed -> "Desktop playback is unavailable because its media runtime could not start."
        else -> "Desktop playback is unavailable. Reinstall the latest MusicApp release."
    }

    internal fun configureBundledVlcRuntime(bundledVlc: File? = findBundledVlcDirectory()) {
        if (bundledVlc == null) return
        val existing = System.getProperty("jna.library.path")
            ?.split(File.pathSeparator)
            ?.filter { it.isNotBlank() }
            .orEmpty()
        System.setProperty(
            "jna.library.path",
            (listOf(bundledVlc.absolutePath) + existing).distinct().joinToString(File.pathSeparator),
        )
    }
}
