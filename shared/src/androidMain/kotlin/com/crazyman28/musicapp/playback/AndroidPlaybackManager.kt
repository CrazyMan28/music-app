package com.crazyman28.musicapp.playback

import android.content.ComponentName
import android.content.Context
import android.net.Uri
import android.util.Log
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.google.common.util.concurrent.MoreExecutors
import java.io.File
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

private fun Int.toRepeatMode(): RepeatMode = when (this) {
    Player.REPEAT_MODE_ONE -> RepeatMode.ONE
    Player.REPEAT_MODE_ALL -> RepeatMode.ALL
    else -> RepeatMode.OFF
}

private fun RepeatMode.toPlayerInt(): Int = when (this) {
    RepeatMode.ONE -> Player.REPEAT_MODE_ONE
    RepeatMode.ALL -> Player.REPEAT_MODE_ALL
    RepeatMode.OFF -> Player.REPEAT_MODE_OFF
}

class AndroidPlaybackManager(
    private val context: Context,
    private val playlistRepository: PlaylistRepository,
    /** Where playback was, so reopening the app (even after Android killed it) carries on from there. */
    private val resumeStore: PlaybackResumeStore,
) : PlaybackManager {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var controller: MediaController? = null
    private var positionTicker: Job? = null

    private var queueSongs: List<SongEntity> = emptyList()
    private val queueLookup = QueueSongs { playlistRepository.allSongsOnce() }
    private var queueSync: Job? = null
    private val durationsPersisted = mutableSetOf<Long>()

    private var pendingPlayRequest: (() -> Unit)? = null
    private var connecting = false

    private val _state = MutableStateFlow(PlaybackUiState())
    override val state: StateFlow<PlaybackUiState> = _state.asStateFlow()

    private val resumeTracker = ResumeTracker(resumeStore)

    init {
        connect()
        scope.launch { state.collect { resumeTracker.onState(it) } }
    }

    /**
     * Puts back the queue and position from last time, paused, when the player starts out empty (the
     * app was closed or killed). Nothing is prepared or played until the user presses play.
     */
    private fun restoreLastSession(c: MediaController) {
        if (c.mediaItemCount > 0) return
        val point = resumeStore.load() ?: return
        scope.launch {
            val restored = try {
                point.restore(playlistRepository.allSongsOnce())
            } catch (e: Exception) {
                Log.w(TAG, "Couldn't restore the last queue", e)
                null
            } ?: return@launch
            // The user may have started something while the library loaded.
            if (controller !== c || c.mediaItemCount > 0 || pendingPlayRequest != null) return@launch
            queueSongs = restored.songs
            c.setMediaItems(restored.songs.map { it.toMediaItem() }, restored.index, restored.positionMs)
            _state.value = _state.value.copy(queue = restored.songs, currentIndex = restored.index)
            syncFromController()
        }
    }

    private fun connect() {
        connecting = true
        val sessionToken = SessionToken(context, ComponentName(context, MusicPlaybackService::class.java))
        val future = MediaController.Builder(context, sessionToken).buildAsync()
        future.addListener(
            {
                connecting = false
                val connected = try {
                    future.get()
                } catch (e: Exception) {
                    Log.e(TAG, "Couldn't connect to the playback service", e)
                    pendingPlayRequest = null
                    _state.value = _state.value.copy(errorMessage = "Couldn't start the player: ${e.message}")
                    return@addListener
                }
                controller = connected.also { c ->
                    c.addListener(playerListener)
                    _state.value = _state.value.copy(
                        connected = true,
                        shuffleEnabled = c.shuffleModeEnabled,
                        repeatMode = c.repeatMode.toRepeatMode(),
                    )
                }
                syncFromController()
                syncQueueFromController() // the service may already hold items (a headset/car resume)
                if (pendingPlayRequest == null) restoreLastSession(connected)
                pendingPlayRequest?.invoke()
                pendingPlayRequest = null
            },
            MoreExecutors.directExecutor(),
        )
    }

    private val playerListener = object : Player.Listener {
        override fun onIsPlayingChanged(isPlaying: Boolean) {
            _state.value = _state.value.copy(isPlaying = isPlaying)
            if (isPlaying) startPositionTicker() else {
                positionTicker?.cancel()
                refreshPosition()
            }
        }

        override fun onMediaMetadataChanged(mediaMetadata: MediaMetadata) {
            _state.value = _state.value.copy(
                title = mediaMetadata.title?.toString().orEmpty(),
                artist = mediaMetadata.artist?.toString().orEmpty(),
                artworkUrl = mediaMetadata.artworkUri?.toString() ?: artworkFor(_state.value.songId) ?: _state.value.artworkUrl,
            )
        }

        override fun onPlayerError(error: PlaybackException) {
            Log.e(TAG, "Playback failed", error)
            _state.value = _state.value.copy(
                isPlaying = false,
                errorMessage = "Can't play this song: ${error.errorCodeName}",
            )
        }

        override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) {
            val id = mediaItem?.mediaId?.toLongOrNull()
            _state.value = _state.value.copy(
                songId = id,
                artworkUrl = mediaItem?.mediaMetadata?.artworkUri?.toString() ?: artworkFor(id),
                positionMs = 0L,
                durationMs = controller?.duration?.coerceAtLeast(0L) ?: 0L,
                currentIndex = controller?.currentMediaItemIndex ?: 0,
            )
        }

        override fun onShuffleModeEnabledChanged(shuffleModeEnabled: Boolean) {
            _state.value = _state.value.copy(shuffleEnabled = shuffleModeEnabled)
        }

        override fun onRepeatModeChanged(repeatMode: Int) {
            _state.value = _state.value.copy(repeatMode = repeatMode.toRepeatMode())
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            _state.value = _state.value.copy(isBuffering = playbackState == Player.STATE_BUFFERING)
            if (playbackState == Player.STATE_READY) refreshPosition()
        }

        override fun onTimelineChanged(timeline: androidx.media3.common.Timeline, reason: Int) {
            syncQueueFromController()
        }
    }

    private fun artworkFor(songId: Long?): String? =
        songId?.let { id -> queueSongs.firstOrNull { it.id == id }?.thumbnailUrl }

    private fun syncFromController() {
        val c = controller ?: return
        val item = c.currentMediaItem ?: return
        val metadata = c.mediaMetadata
        val id = item.mediaId.toLongOrNull()
        _state.value = _state.value.copy(
            songId = id,
            title = metadata.title?.toString().orEmpty(),
            artist = metadata.artist?.toString().orEmpty(),
            artworkUrl = metadata.artworkUri?.toString() ?: artworkFor(id),
            isPlaying = c.isPlaying,
            currentIndex = c.currentMediaItemIndex,
            shuffleEnabled = c.shuffleModeEnabled,
            repeatMode = c.repeatMode.toRepeatMode(),
        )
        refreshPosition()
        if (c.isPlaying) startPositionTicker()
    }

    private fun startPositionTicker() {
        positionTicker?.cancel()
        positionTicker = scope.launch {
            while (true) {
                controller ?: break
                refreshPosition()
                delay(500)
            }
        }
    }

    private fun refreshPosition() {
        val c = controller ?: return
        val duration = c.duration.coerceAtLeast(0L)
        _state.value = _state.value.copy(
            positionMs = c.currentPosition.coerceAtLeast(0L),
            durationMs = duration,
        )
        persistDurationIfUnknown(_state.value.songId, duration)
    }

    private fun persistDurationIfUnknown(songId: Long?, durationMs: Long) {
        if (songId == null || durationMs <= 0L || !durationsPersisted.add(songId)) return
        val song = queueSongs.firstOrNull { it.id == songId } ?: return
        if (song.durationMs > 0L) return
        scope.launch { playlistRepository.updateSongDuration(songId, durationMs) }
    }

    private fun mediaIds(c: MediaController): List<String> = (0 until c.mediaItemCount).map { c.getMediaItemAt(it).mediaId }

    /**
     * Mirrors the player's items into [queueSongs] and the state. Items this process didn't queue
     * itself (the service filled the player on a headset or car "resume" of a killed app) are looked
     * up in the library, so the queue screen, the resume point and Discord's button still work.
     */
    private fun syncQueueFromController() {
        val c = controller ?: return
        val ids = mediaIds(c)
        val byId = queueSongs.associateBy { it.id.toString() }
        if (ids.all { it in byId }) {
            applyQueue(c, ids.mapNotNull { byId[it] })
            return
        }
        queueSync?.cancel()
        queueSync = scope.launch {
            val songs = try {
                queueLookup.resolve(ids, queueSongs)
            } catch (e: Exception) {
                Log.w(TAG, "Couldn't look up the queued songs", e)
                return@launch
            }
            // A newer change will sync again by itself.
            if (controller !== c || mediaIds(c) != ids) return@launch
            applyQueue(c, songs)
        }
    }

    private fun applyQueue(c: MediaController, songs: List<SongEntity>) {
        queueSongs = songs
        val id = _state.value.songId
        _state.value = _state.value.copy(
            queue = songs,
            currentIndex = c.currentMediaItemIndex,
            artworkUrl = _state.value.artworkUrl ?: artworkFor(id),
        )
    }

    override fun playSong(songs: List<SongEntity>, startIndex: Int) {
        if (songs.isEmpty()) return
        val c = controller
        if (c == null) {
            pendingPlayRequest = { playSong(songs, startIndex) }
            if (!connecting) connect()
            return
        }
        _state.value = _state.value.copy(errorMessage = null)
        queueSongs = songs
        val mediaItems = songs.map { it.toMediaItem() }
        c.setMediaItems(mediaItems, startIndex.coerceIn(0, songs.lastIndex), 0L)
        c.prepare()
        c.play()
        _state.value = _state.value.copy(queue = songs, currentIndex = startIndex.coerceIn(0, songs.lastIndex))
    }

    override fun playShuffled(songs: List<SongEntity>) {
        if (songs.isEmpty()) return
        val c = controller
        if (c == null) {
            pendingPlayRequest = { playShuffled(songs) }
            if (!connecting) connect()
            return
        }
        c.shuffleModeEnabled = true
        playSong(songs, songs.indices.random())
    }

    override fun playNext(song: SongEntity) {
        val c = controller ?: return
        if (c.mediaItemCount == 0) {
            playSong(listOf(song), 0)
            return
        }
        queueSongs = queueSongs.filterNot { it.id == song.id } + song
        c.addMediaItem(c.currentMediaItemIndex + 1, song.toMediaItem())
    }

    override fun addToQueue(song: SongEntity) {
        val c = controller ?: return
        if (c.mediaItemCount == 0) {
            playSong(listOf(song), 0)
            return
        }
        queueSongs = queueSongs.filterNot { it.id == song.id } + song
        c.addMediaItem(song.toMediaItem())
    }

    override fun removeFromQueue(index: Int) {
        val c = controller ?: return
        if (index !in 0 until c.mediaItemCount) return
        c.removeMediaItem(index)
    }

    override fun removeSongEverywhere(songId: Long) {
        val c = controller ?: return
        for (i in c.mediaItemCount - 1 downTo 0) {
            if (c.getMediaItemAt(i).mediaId == songId.toString()) c.removeMediaItem(i)
        }
    }

    override fun skipToQueueIndex(index: Int) {
        val c = controller ?: return
        if (index !in 0 until c.mediaItemCount) return
        c.seekTo(index, 0L)
        c.play()
    }

    override fun togglePlayPause() {
        val c = controller ?: return
        if (c.isPlaying) {
            c.pause()
            return
        }
        // A restored queue is not prepared until the user asks for it.
        if (c.playbackState == Player.STATE_IDLE && c.mediaItemCount > 0) c.prepare()
        c.play()
    }

    override fun pause() {
        // playWhenReady = false: also holds back a song that is still buffering.
        controller?.pause()
    }

    override fun seekTo(positionMs: Long) {
        controller?.seekTo(positionMs)
        _state.value = _state.value.copy(positionMs = positionMs)
    }

    override fun skipNext() {
        controller?.seekToNextMediaItem()
    }

    override fun skipPrevious() {
        controller?.seekToPrevious()
    }

    override fun toggleShuffle() {
        val c = controller ?: return
        c.shuffleModeEnabled = !c.shuffleModeEnabled
    }

    override fun cycleRepeatMode() {
        val c = controller ?: return
        if (!c.isCommandAvailable(Player.COMMAND_SET_REPEAT_MODE)) {
            Log.w(TAG, "Repeat mode command unavailable on media controller")
            return
        }
        val next = when (c.repeatMode) {
            Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ONE
            Player.REPEAT_MODE_ONE -> Player.REPEAT_MODE_ALL
            else -> Player.REPEAT_MODE_OFF
        }
        c.repeatMode = next
        // Optimistic UI update: MediaController applies setRepeatMode asynchronously over the
        // session connection, and onRepeatModeChanged can lag or be dropped on some devices.
        _state.value = _state.value.copy(repeatMode = next.toRepeatMode())
    }

    override fun stop() {
        val c = controller ?: return
        c.stop()
        c.clearMediaItems()
        queueSongs = emptyList()
        resumeTracker.stopped()
        _state.value = _state.value.copy(
            songId = null,
            queue = emptyList(),
            isPlaying = false,
            positionMs = 0L,
            durationMs = 0L,
            errorMessage = null,
        )
    }

    private companion object {
        const val TAG = "PlaybackManager"
    }
}

/** The player's item for a song: its file, and the title/artist/cover the notification, lock screen,
 * Bluetooth (AVRCP) and the car show. */
internal fun SongEntity.toMediaItem(): MediaItem =
    MediaItem.Builder()
        .setMediaId(id.toString())
        .setUri(localUri.toPlayableUri())
        .setMediaMetadata(
            MediaMetadata.Builder()
                .setTitle(title)
                .setArtist(artist)
                .setArtworkUri(thumbnailUrl?.let(Uri::parse))
                .build(),
        )
        .build()

private fun String.toPlayableUri(): Uri =
    if (startsWith("file:")) Uri.fromFile(File(Uri.parse(this).path ?: removePrefix("file:"))) else Uri.parse(this)
