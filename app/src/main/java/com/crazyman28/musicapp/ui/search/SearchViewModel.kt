package com.crazyman28.musicapp.ui.search

import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.data.model.SearchCursor
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.ui.candidates.PendingSongQueryHolder
import com.crazyman28.musicapp.ui.navigation.Destination
import com.crazyman28.musicapp.util.NetworkResult
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

sealed interface SearchResultsState {
    data object Idle : SearchResultsState
    data object Loading : SearchResultsState
    data class Results(
        val query: String,
        val candidates: List<SongCandidate>,
        val canLoadMore: Boolean = false,
        val loadingMore: Boolean = false,
        val loadMoreError: Boolean = false,
    ) : SearchResultsState
    data class Empty(val query: String) : SearchResultsState
    data class Error(val query: String, val message: String, val offline: Boolean) : SearchResultsState
}

@HiltViewModel
class SearchViewModel @Inject constructor(
    savedStateHandle: SavedStateHandle,
    private val songSearchRepository: SongSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
    private val appPreferences: AppPreferences,
    private val pendingSongQueryHolder: PendingSongQueryHolder,
) : ViewModel() {

    private val _query = MutableStateFlow("")
    val query: StateFlow<String> = _query.asStateFlow()

    private val _results = MutableStateFlow<SearchResultsState>(SearchResultsState.Idle)
    val results: StateFlow<SearchResultsState> = _results.asStateFlow()

    val recentSearches: StateFlow<List<String>> = appPreferences.recentSearches

    val playlists: StateFlow<List<PlaylistSummary>> = playlistRepository.playlistSummaries()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    private val allSongs = playlistRepository.allSongs()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val songsByVideo: StateFlow<Map<String, SongEntity>> = allSongs.map { list -> list.associateBy { it.sourceVideoId } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    val downloadsByVideo: StateFlow<Map<String, DownloadItem>> = downloadRepository.observeDownloads()
        .map { list -> list.associateBy { it.videoId } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    /** Instant, offline matches from the user's own library while they type. */
    val libraryMatches: StateFlow<List<SongEntity>> = combine(allSongs, _query) { songs, q ->
        val needle = q.trim()
        if (needle.length < 2) emptyList()
        else songs.filter { it.title.contains(needle, ignoreCase = true) || it.artist.contains(needle, ignoreCase = true) }.take(4)
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    private var searchJob: Job? = null

    init {
        savedStateHandle.get<String>(Destination.Search.ARG_QUERY)?.takeIf { it.isNotBlank() }?.let { initial ->
            _query.value = initial
            search()
        }
    }

    fun onQueryChange(value: String) {
        _query.value = value
        if (value.isBlank()) {
            searchJob?.cancel()
            _results.value = SearchResultsState.Idle
        }
    }

    private var nextCursor: SearchCursor? = null

    fun search(text: String = _query.value) {
        val q = text.trim()
        if (q.isBlank()) return
        _query.value = q
        appPreferences.addRecentSearch(q)
        searchJob?.cancel()
        nextCursor = null
        searchJob = viewModelScope.launch {
            _results.value = SearchResultsState.Loading
            _results.value = when (val result = songSearchRepository.searchPage(q)) {
                is NetworkResult.Success -> {
                    nextCursor = result.data.next
                    if (result.data.candidates.isEmpty()) SearchResultsState.Empty(q)
                    else SearchResultsState.Results(q, result.data.candidates, canLoadMore = nextCursor != null)
                }
                is NetworkResult.Error -> SearchResultsState.Error(q, result.message, offline = result.message.looksOffline())
                NetworkResult.Loading -> SearchResultsState.Loading
            }
        }
    }

    /** Appends the next page when the user scrolls near the end (no-op while one is loading). */
    fun loadMore() {
        val current = _results.value as? SearchResultsState.Results ?: return
        val cursor = nextCursor ?: return
        if (current.loadingMore) return
        _results.value = current.copy(loadingMore = true, loadMoreError = false)
        searchJob = viewModelScope.launch {
            when (val result = songSearchRepository.searchPage(current.query, cursor)) {
                is NetworkResult.Success -> {
                    nextCursor = result.data.next
                    val seen = current.candidates.mapTo(HashSet()) { it.videoId }
                    val merged = current.candidates + result.data.candidates.filter { seen.add(it.videoId) }
                    _results.value = current.copy(candidates = merged, loadingMore = false, canLoadMore = nextCursor != null)
                }
                is NetworkResult.Error -> _results.value = current.copy(loadingMore = false, loadMoreError = true)
                NetworkResult.Loading -> Unit
            }
        }
    }

    fun retry() {
        val state = _results.value
        search(if (state is SearchResultsState.Error) state.query else _query.value)
    }

    fun removeRecent(query: String) = appPreferences.removeRecentSearch(query)
    fun clearRecents() = appPreferences.clearRecentSearches()

    fun download(candidate: SongCandidate, playlistId: Long? = null) {
        downloadRepository.startDownload(candidate, cleanArtist(candidate.channelName), playlistId)
    }

    fun downloadToNewPlaylist(candidate: SongCandidate, name: String) = viewModelScope.launch {
        val id = playlistRepository.createPlaylist(name)
        download(candidate, id)
    }

    fun cancel(item: DownloadItem) = downloadRepository.cancel(item.videoId)

    fun play(song: SongEntity) = playbackManager.playSong(listOf(song), 0)

    /** Hands a result to the classic ranked "pick the right version" screen. */
    fun compareVersions(candidate: SongCandidate) {
        pendingSongQueryHolder.pending = SongQuery(
            title = candidate.title,
            artist = cleanArtist(candidate.channelName),
            alternates = emptyList(),
            searchQuery = "${candidate.title} ${cleanArtist(candidate.channelName)}".trim(),
        )
    }

    companion object {

        /** "Artist - Topic" / "ArtistVEVO" channels -> "Artist". */
        fun cleanArtist(channel: String): String = channel
            .removeSuffix(" - Topic")
            .replace(Regex("VEVO$", RegexOption.IGNORE_CASE), "")
            .replace(Regex("\\s*Official( Channel)?$", RegexOption.IGNORE_CASE), "")
            .trim()

        private fun String.looksOffline(): Boolean =
            contains("Unable to resolve host", ignoreCase = true) ||
                contains("failed to connect", ignoreCase = true) ||
                contains("timeout", ignoreCase = true) ||
                contains("Network", ignoreCase = true)
    }
}
