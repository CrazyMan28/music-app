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
import dagger.hilt.android.qualifiers.ApplicationContext
import java.io.File
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

@Singleton
class PlaybackManager @Inject constructor(
    @ApplicationContext private val context: Context,
    private val playlistRepository: PlaylistRepository,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var controller: MediaController? = null
    private var positionTicker: Job? = null

    /** Songs currently loaded into the player, in their original (unshuffled) order. */
    private var queueSongs: List<SongEntity> = emptyList()
    private val durationsPersisted = mutableSetOf<Long>()

    // The controller connects asynchronously; a Play tap right after launch can otherwise land
    // before it's ready and silently no-op. Queue it and run it once connect() finishes instead.
    private var pendingPlayRequest: (() -> Unit)? = null
    private var connecting = false

    private val _state = MutableStateFlow(PlaybackUiState())
    val state: StateFlow<PlaybackUiState> = _state.asStateFlow()

    init {
        connect()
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
                    // Without this the pending Play tap is dropped silently and nothing ever plays.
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
                        repeatMode = c.repeatMode,
                    )
                }
                syncFromController()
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
            _state.value = _state.value.copy(repeatMode = repeatMode)
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            _state.value = _state.value.copy(isBuffering = playbackState == Player.STATE_BUFFERING)
            if (playbackState == Player.STATE_READY) refreshPosition()
        }

        override fun onTimelineChanged(timeline: androidx.media3.common.Timeline, reason: Int) {
            syncQueueFromController()
        }
    }

    /** Artwork for a queued song, for when the media item's metadata doesn't carry it. */
    private fun artworkFor(songId: Long?): String? =
        songId?.let { id -> queueSongs.firstOrNull { it.id == id }?.thumbnailUrl }

    /** Picks up whatever the service is already playing (e.g. after the UI reconnects). */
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

    /** Downloads are saved with durationMs = 0; once the player knows the real length, keep it. */
    private fun persistDurationIfUnknown(songId: Long?, durationMs: Long) {
        if (songId == null || durationMs <= 0L || !durationsPersisted.add(songId)) return
        val song = queueSongs.firstOrNull { it.id == songId } ?: return
        if (song.durationMs > 0L) return
        scope.launch { playlistRepository.updateSongDuration(songId, durationMs) }
    }

    /** Rebuilds [queueSongs] ordering from the controller (after add/remove/move operations). */
    private fun syncQueueFromController() {
        val c = controller ?: return
        val byId = queueSongs.associateBy { it.id.toString() }
        val ordered = (0 until c.mediaItemCount).mapNotNull { byId[c.getMediaItemAt(it).mediaId] }
        queueSongs = ordered
        _state.value = _state.value.copy(queue = ordered, currentIndex = c.currentMediaItemIndex)
    }

    /** Plays a specific song, using the surrounding list (e.g. a playlist) for next/previous. */
    fun playSong(songs: List<SongEntity>, startIndex: Int) {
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

    /** Starts [songs] in shuffle mode from a random position. */
    fun playShuffled(songs: List<SongEntity>) {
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

    /** Inserts [song] right after the current item (or starts playback if the queue is empty). */
    fun playNext(song: SongEntity) {
        val c = controller ?: return
        if (c.mediaItemCount == 0) {
            playSong(listOf(song), 0)
            return
        }
        queueSongs = queueSongs.filterNot { it.id == song.id } + song
        c.addMediaItem(c.currentMediaItemIndex + 1, song.toMediaItem())
    }

    /** Appends [song] to the end of the queue. */
    fun addToQueue(song: SongEntity) {
        val c = controller ?: return
        if (c.mediaItemCount == 0) {
            playSong(listOf(song), 0)
            return
        }
        queueSongs = queueSongs.filterNot { it.id == song.id } + song
        c.addMediaItem(song.toMediaItem())
    }

    fun removeFromQueue(index: Int) {
        val c = controller ?: return
        if (index !in 0 until c.mediaItemCount) return
        c.removeMediaItem(index)
    }

    /** Removes every queued instance of [songId] (used when a song is deleted from the device). */
    fun removeSongEverywhere(songId: Long) {
        val c = controller ?: return
        for (i in c.mediaItemCount - 1 downTo 0) {
            if (c.getMediaItemAt(i).mediaId == songId.toString()) c.removeMediaItem(i)
        }
    }

    fun skipToQueueIndex(index: Int) {
        val c = controller ?: return
        if (index !in 0 until c.mediaItemCount) return
        c.seekTo(index, 0L)
        c.play()
    }

    fun togglePlayPause() {
        val c = controller ?: return
        if (c.isPlaying) c.pause() else c.play()
    }

    fun seekTo(positionMs: Long) {
        controller?.seekTo(positionMs)
        _state.value = _state.value.copy(positionMs = positionMs)
    }

    fun skipNext() {
        controller?.seekToNextMediaItem()
    }

    fun skipPrevious() {
        // Standard player behaviour: restart the song if we're more than a few seconds in.
        controller?.seekToPrevious()
    }

    fun toggleShuffle() {
        val c = controller ?: return
        c.shuffleModeEnabled = !c.shuffleModeEnabled
    }

    /**
     * Cycles off -> repeat this song -> repeat the queue -> off. "Loop this song" comes first
     * because that's what a single tap on the loop button is expected to do.
     */
    fun cycleRepeatMode() {
        val c = controller ?: return
        c.repeatMode = when (c.repeatMode) {
            Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ONE
            Player.REPEAT_MODE_ONE -> Player.REPEAT_MODE_ALL
            else -> Player.REPEAT_MODE_OFF
        }
    }

    /** Stops playback and clears the queue; the mini-player disappears. */
    fun stop() {
        val c = controller ?: return
        c.stop()
        c.clearMediaItems()
        queueSongs = emptyList()
        _state.value = _state.value.copy(
            songId = null,
            queue = emptyList(),
            isPlaying = false,
            positionMs = 0L,
            durationMs = 0L,
            errorMessage = null,
        )
    }

    private fun SongEntity.toMediaItem(): MediaItem =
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

    private companion object {
        const val TAG = "PlaybackManager"
    }
}

/**
 * Songs store `File.toURI()` strings ("file:/storage/..."); normalize those to a proper
 * `file:///` Uri so every data source resolves the path the same way.
 */
private fun String.toPlayableUri(): Uri =
    if (startsWith("file:")) Uri.fromFile(File(Uri.parse(this).path ?: removePrefix("file:"))) else Uri.parse(this)
