package com.crazyman28.musicapp.ui.candidates

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

data class CandidatePickerUiState(
    val query: SongQuery? = null,
    val isSearching: Boolean = false,
    val candidates: List<SongCandidate> = emptyList(),
    val errorMessage: String? = null,
    val enqueuedVideoId: String? = null,
    /** Set when the user taps Download - the screen shows a playlist-choice dialog for this candidate. */
    val pendingDownload: SongCandidate? = null,
)

@HiltViewModel
class CandidatePickerViewModel @Inject constructor(
    private val pendingSongQueryHolder: PendingSongQueryHolder,
    private val songSearchRepository: SongSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playlistRepository: PlaylistRepository,
    private val securePrefs: SecurePrefs,
) : ViewModel() {

    private val _uiState = MutableStateFlow(CandidatePickerUiState())
    val uiState: StateFlow<CandidatePickerUiState> = _uiState.asStateFlow()

    val playlists: StateFlow<List<PlaylistEntity>> = playlistRepository.allPlaylists()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val songsByVideo: StateFlow<Map<String, SongEntity>> = playlistRepository.allSongs()
        .map { list -> list.associateBy { it.sourceVideoId } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    val downloadsByVideo: StateFlow<Map<String, DownloadItem>> = downloadRepository.observeDownloads()
        .map { list -> list.associateBy { it.videoId } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    /** Playlist the last download went into, to mark it in the "Save to" sheet. */
    val lastUsedPlaylistId: Long? get() = securePrefs.defaultPlaylistId

    fun retry() {
        _uiState.value.query?.let(::search)
    }

    init {
        val query = pendingSongQueryHolder.take()
        if (query != null) {
            _uiState.value = _uiState.value.copy(query = query)
            search(query)
        }
    }

    private fun search(query: SongQuery) {
        viewModelScope.launch {
            _uiState.value = _uiState.value.copy(isSearching = true, errorMessage = null)
            when (val result = songSearchRepository.search(query)) {
                is NetworkResult.Success -> _uiState.value = _uiState.value.copy(
                    isSearching = false,
                    candidates = result.data,
                    errorMessage = if (result.data.isEmpty()) "No results found. Try rephrasing." else null,
                )
                is NetworkResult.Error -> _uiState.value = _uiState.value.copy(
                    isSearching = false,
                    errorMessage = result.message,
                )
                NetworkResult.Loading -> Unit
            }
        }
    }

    /** User tapped Download on a candidate - show the playlist-choice dialog for it. */
    fun requestDownload(candidate: SongCandidate) {
        _uiState.value = _uiState.value.copy(pendingDownload = candidate)
    }

    fun dismissDownloadDialog() {
        _uiState.value = _uiState.value.copy(pendingDownload = null)
    }

    /** [targetPlaylistId] null means "library only, no playlist" - an explicit choice, not a silent default. */
    fun confirmDownload(targetPlaylistId: Long?) {
        val candidate = _uiState.value.pendingDownload ?: return
        val artist = _uiState.value.query?.artist.orEmpty()
        targetPlaylistId?.let { securePrefs.defaultPlaylistId = it }
        downloadRepository.startDownload(candidate, artist, targetPlaylistId)
        _uiState.value = _uiState.value.copy(enqueuedVideoId = candidate.videoId, pendingDownload = null)
    }

    fun createPlaylist(name: String, onCreated: (Long) -> Unit) {
        viewModelScope.launch {
            val id = playlistRepository.createPlaylist(name)
            onCreated(id)
        }
    }
}
