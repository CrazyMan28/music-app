package com.crazyman28.musicapp.ui.library

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

@HiltViewModel
class LibraryViewModel @Inject constructor(
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
    private val downloadRepository: DownloadRepository,
) : ViewModel() {

    val playlists: StateFlow<List<PlaylistEntity>> = playlistRepository.allPlaylists()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val allSongs: StateFlow<List<SongEntity>> = playlistRepository.allSongs()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val downloadStatuses: StateFlow<List<DownloadStatus>> = combine(
        downloadRepository.observeAllDownloads(),
        downloadRepository.dismissedIds,
    ) { workInfos, dismissedIds -> workInfos.toDownloadStatuses(dismissedIds) }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    fun dismissDownload(status: DownloadStatus) = downloadRepository.dismiss(status.id)

    fun clearFinishedDownloads() = downloadRepository.clearFinished()

    fun createPlaylist(name: String) {
        if (name.isBlank()) return
        viewModelScope.launch { playlistRepository.createPlaylist(name) }
    }

    fun playSong(song: SongEntity) {
        val songs = allSongs.value
        val index = songs.indexOfFirst { it.id == song.id }.coerceAtLeast(0)
        playbackManager.playSong(songs, index)
    }
}
