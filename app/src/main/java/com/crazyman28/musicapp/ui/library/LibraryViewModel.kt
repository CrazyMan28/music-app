package com.crazyman28.musicapp.ui.library

import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.spotify.ImportStartResult
import com.crazyman28.musicapp.data.spotify.SpotifyImportRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

@HiltViewModel
class LibraryViewModel @Inject constructor(
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
    private val downloadRepository: DownloadRepository,
    private val spotifyImportRepository: SpotifyImportRepository,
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

    val importStatus: StateFlow<ImportStatus?> = combine(
        spotifyImportRepository.observeImports(),
        downloadRepository.dismissedIds,
    ) { workInfos, dismissedIds -> workInfos.toImportStatus(dismissedIds) }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), null)

    private val _isReadingUpload = MutableStateFlow(false)
    val isReadingUpload: StateFlow<Boolean> = _isReadingUpload.asStateFlow()

    /** A problem with the picked file itself (unreadable, no songs in it). */
    private val _uploadError = MutableStateFlow<String?>(null)
    val uploadError: StateFlow<String?> = _uploadError.asStateFlow()

    fun importSpotifyFile(uri: Uri) {
        _uploadError.value = null
        _isReadingUpload.value = true
        viewModelScope.launch {
            val result = spotifyImportRepository.startImport(uri)
            _isReadingUpload.value = false
            if (result is ImportStartResult.Failed) _uploadError.value = result.message
        }
    }

    fun dismissUploadError() {
        _uploadError.value = null
    }

    // Import work IDs never collide with download IDs, so the same dismissed set serves both.
    fun dismissImport(status: ImportStatus) = downloadRepository.dismiss(status.id)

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
