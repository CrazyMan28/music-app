package com.crazyman28.musicapp.ui.playlist

import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.ui.navigation.Destination
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

@HiltViewModel
class PlaylistDetailViewModel @Inject constructor(
    savedStateHandle: SavedStateHandle,
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
) : ViewModel() {

    private val playlistId: Long =
        checkNotNull(savedStateHandle.get<Long>(Destination.PlaylistDetail.ARG_PLAYLIST_ID))

    val playlist: StateFlow<PlaylistEntity?> = playlistRepository.playlist(playlistId)
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), null)

    val songs: StateFlow<List<SongEntity>> = playlistRepository.songsInPlaylist(playlistId)
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    fun playSong(song: SongEntity) {
        val current = songs.value
        val index = current.indexOfFirst { it.id == song.id }.coerceAtLeast(0)
        playbackManager.playSong(current, index)
    }

    fun removeSong(song: SongEntity) {
        viewModelScope.launch { playlistRepository.removeSongFromPlaylist(playlistId, song.id) }
    }

    fun rename(newName: String) {
        if (newName.isBlank()) return
        viewModelScope.launch { playlistRepository.renamePlaylist(playlistId, newName) }
    }

    fun deletePlaylist(onDeleted: () -> Unit) {
        viewModelScope.launch {
            playlistRepository.deletePlaylist(playlistId)
            onDeleted()
        }
    }
}
