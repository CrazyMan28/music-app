package com.crazyman28.musicapp.ui.nowplaying

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.PlaybackUiState
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

@HiltViewModel
class PlayerViewModel @Inject constructor(
    private val playbackManager: PlaybackManager,
    private val playlistRepository: PlaylistRepository,
    appPreferences: AppPreferences,
) : ViewModel() {

    val state: StateFlow<PlaybackUiState> = playbackManager.state

    val isCurrentLiked: StateFlow<Boolean> = combine(playbackManager.state, playlistRepository.likedSongIds()) { s, liked ->
        s.songId != null && s.songId in liked
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), false)

    val artworkBackdrop: StateFlow<Boolean> = appPreferences.artworkBackdrop

    /** The full entity for the current song (for the action sheet), if it's in the queue. */
    fun currentSong(): SongEntity? = state.value.let { s -> s.queue.firstOrNull { it.id == s.songId } }

    fun togglePlayPause() = playbackManager.togglePlayPause()
    fun skipNext() = playbackManager.skipNext()
    fun skipPrevious() = playbackManager.skipPrevious()
    fun seekTo(positionMs: Long) = playbackManager.seekTo(positionMs)
    fun toggleShuffle() = playbackManager.toggleShuffle()
    fun cycleRepeat() = playbackManager.cycleRepeatMode()
    fun skipToQueueIndex(index: Int) = playbackManager.skipToQueueIndex(index)
    fun removeFromQueue(index: Int) = playbackManager.removeFromQueue(index)

    fun toggleLike() {
        val id = state.value.songId ?: return
        viewModelScope.launch { playlistRepository.toggleLiked(id) }
    }
}
