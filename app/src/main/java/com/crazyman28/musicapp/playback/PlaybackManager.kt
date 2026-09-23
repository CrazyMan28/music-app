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
import java.io.File
import com.crazyman28.musicapp.data.db.SongEntity
import com.google.common.util.concurrent.MoreExecutors
import dagger.hilt.android.qualifiers.ApplicationContext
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
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var controller: MediaController? = null
    private var positionTicker: Job? = null

    // The controller connects asynchronously; a Play tap right after launch can otherwise land
    // before it's ready and silently no-op. Queue it and run it once connect() finishes instead.
    private var pendingPlayRequest: (() -> Unit)? = null

    private val _state = MutableStateFlow(PlaybackUiState())
    val state: StateFlow<PlaybackUiState> = _state.asStateFlow()

    private var connecting = false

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
                    _state.value = _state.value.copy(connected = true)
                }
                pendingPlayRequest?.invoke()
                pendingPlayRequest = null
            },
            MoreExecutors.directExecutor(),
        )
    }

    private val playerListener = object : Player.Listener {
        override fun onIsPlayingChanged(isPlaying: Boolean) {
            _state.value = _state.value.copy(isPlaying = isPlaying)
            if (isPlaying) startPositionTicker() else positionTicker?.cancel()
        }

        override fun onMediaMetadataChanged(mediaMetadata: MediaMetadata) {
            _state.value = _state.value.copy(
                title = mediaMetadata.title?.toString().orEmpty(),
                artist = mediaMetadata.artist?.toString().orEmpty(),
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
                durationMs = controller?.duration?.coerceAtLeast(0L) ?: 0L,
            )
        }
    }

    private fun startPositionTicker() {
        positionTicker?.cancel()
        positionTicker = scope.launch {
            while (true) {
                val c = controller ?: break
                _state.value = _state.value.copy(
                    positionMs = c.currentPosition.coerceAtLeast(0L),
                    durationMs = c.duration.coerceAtLeast(0L),
                )
                delay(500)
            }
        }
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
        val mediaItems = songs.map { it.toMediaItem() }
        c.setMediaItems(mediaItems, startIndex.coerceIn(0, songs.lastIndex), 0L)
        c.prepare()
        c.play()
    }

    fun togglePlayPause() {
        val c = controller ?: return
        if (c.isPlaying) c.pause() else c.play()
    }

    fun seekTo(positionMs: Long) {
        controller?.seekTo(positionMs)
    }

    fun skipNext() {
        controller?.seekToNextMediaItem()
    }

    fun skipPrevious() {
        controller?.seekToPreviousMediaItem()
    }

    private fun SongEntity.toMediaItem(): MediaItem =
        MediaItem.Builder()
            .setMediaId(id.toString())
            .setUri(localUri.toPlayableUri())
            .setMediaMetadata(
                MediaMetadata.Builder()
                    .setTitle(title)
                    .setArtist(artist)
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
