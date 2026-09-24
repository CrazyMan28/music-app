package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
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
import uk.co.caprica.vlcj.player.base.MediaPlayer
import uk.co.caprica.vlcj.player.base.MediaPlayerEventAdapter

/**
 * Desktop's PlaybackManager actual, backed by VLCJ (libVLC). VLCJ talks to a system-installed
 * VLC via native bindings rather than bundling its own decoder, which gives it broad format
 * coverage (M4A/AAC, WebM/Opus, etc.) when VLC is available. The optional backend is initialized
 * lazily so a missing VLC installation cannot prevent the desktop UI from opening.
 */
class DesktopPlaybackManager(
    private val playlistRepository: PlaylistRepository,
) : PlaybackManager {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var playerInitializationError: Throwable? = null

    /**
     * VLCJ loads the native libVLC runtime while constructing the factory. Do not make app
     * startup depend on a machine-wide VLC installation; initialize it only when playback is
     * requested and surface a useful UI error when the optional backend is unavailable.
     */
    private val player: MediaPlayer? by lazy(LazyThreadSafetyMode.NONE) {
        DesktopPlaybackSupport.configureBundledVlcRuntime()
        runCatching { MediaPlayerFactory().mediaPlayers().newMediaPlayer() }
            .onSuccess(::registerListeners)
            .onFailure { playerInitializationError = it }
            .getOrNull()
    }

    private var queueSongs: List<SongEntity> = emptyList()
    private var currentIndex: Int = 0
    private val durationsPersisted = mutableSetOf<Long>()
    private var positionTicker: Job? = null

    private val _state = MutableStateFlow(PlaybackUiState(connected = true))
    override val state: StateFlow<PlaybackUiState> = _state.asStateFlow()

    private fun registerListeners(mediaPlayer: MediaPlayer) {
        mediaPlayer.events().addMediaPlayerEventListener(object : MediaPlayerEventAdapter() {
            override fun playing(mediaPlayer: MediaPlayer) {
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
                scope.launch { advanceAfterFinish() }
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
            errorMessage = if (playerInitializationError == null) {
                "Desktop playback is unavailable. Reinstall the latest MusicApp release."
            } else {
                "Desktop playback is unavailable because its media runtime could not start.",
            },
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
                    "Desktop playback is unavailable because its media runtime could not start."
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

    private suspend fun advanceAfterFinish() {
        when (_state.value.repeatMode) {
            RepeatMode.ONE -> playCurrent()
            RepeatMode.ALL -> {
                currentIndex = (currentIndex + 1) % queueSongs.size.coerceAtLeast(1)
                playCurrent()
            }
            RepeatMode.OFF -> {
                if (currentIndex < queueSongs.lastIndex) {
                    currentIndex++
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

internal object DesktopPlaybackSupport {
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

    internal fun configureBundledVlcRuntime() {
        val resourcesDir = System.getProperty("compose.application.resources.dir")?.let(::File)
        val bundledVlc = listOfNotNull(
            resourcesDir?.resolve("vlc"),
            resourcesDir,
            File(System.getProperty("user.dir"), "vlc"),
        ).firstOrNull { directory ->
            directory.resolve("libvlc.dll").isFile && directory.resolve("libvlccore.dll").isFile
        } ?: return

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
