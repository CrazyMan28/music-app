package com.crazyman28.musicapp.ui.nowplaying

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.playback.SleepTimer
import com.crazyman28.musicapp.playback.SleepTimerState
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

class PlayerViewModel(
    private val playbackManager: PlaybackManager,
    private val playlistRepository: PlaylistRepository,
    appPreferences: AppPreferences,
    private val sleepTimer: SleepTimer,
) : ViewModel() {

    val state: StateFlow<PlaybackUiState> = playbackManager.state

    val isCurrentLiked: StateFlow<Boolean> = combine(playbackManager.state, playlistRepository.likedSongIds()) { s, liked ->
        s.songId != null && s.songId in liked
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), false)

    val artworkBackdrop: StateFlow<Boolean> = appPreferences.artworkBackdrop

    val sleepTimerState: StateFlow<SleepTimerState> = sleepTimer.state

    fun setSleepTimer(choice: SleepTimerChoice) = when (choice) {
        is SleepTimerChoice.Minutes -> sleepTimer.start(choice.minutes)
        SleepTimerChoice.EndOfSong -> sleepTimer.stopAtEndOfSong()
        SleepTimerChoice.Off -> sleepTimer.cancel()
    }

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
