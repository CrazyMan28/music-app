package com.crazyman28.musicapp.ui.library

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.DownloadState
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.LibrarySort
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.PlaybackUiState
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

data class ArtistSummary(
    val name: String,
    val songCount: Int,
    val artworkUrl: String?,
)

enum class LibraryView(val label: String) { ALL("All"), PLAYLISTS("Playlists"), ARTISTS("Artists") }

@HiltViewModel
class LibraryViewModel @Inject constructor(
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
    private val downloadRepository: DownloadRepository,
    private val appPreferences: AppPreferences,
) : ViewModel() {

    val playlists: StateFlow<List<PlaylistSummary>> = playlistRepository.playlistSummaries()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val allSongs: StateFlow<List<SongEntity>> = playlistRepository.allSongs()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val sort: StateFlow<LibrarySort> = appPreferences.librarySort

    /** Null until Room delivers the first emission, so the UI can show skeletons instead of an empty state. */
    val sortedSongs: StateFlow<List<SongEntity>?> = combine(playlistRepository.allSongs(), appPreferences.librarySort) { songs, sort ->
        when (sort) {
            LibrarySort.RECENT -> songs.sortedByDescending { it.addedAt }
            LibrarySort.TITLE -> songs.sortedBy { it.title.lowercase() }
            LibrarySort.ARTIST -> songs.sortedWith(compareBy({ it.artist.ifBlank { "￿" }.lowercase() }, { it.title.lowercase() }))
        }
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), null)

    val artists: StateFlow<List<ArtistSummary>> = playlistRepository.allSongs().map { songs ->
        songs.groupBy { it.artist.trim() }
            .filterKeys { it.isNotBlank() }
            .map { (name, list) -> ArtistSummary(name, list.size, list.firstNotNullOfOrNull { it.thumbnailUrl }) }
            .sortedBy { it.name.lowercase() }
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val playback: StateFlow<PlaybackUiState> = playbackManager.state

    private val _view = MutableStateFlow(LibraryView.ALL)
    val view: StateFlow<LibraryView> = _view

    // ---- Downloads -----------------------------------------------------------------------------
    // Finished downloads linger briefly as "Added to library" before sliding out; failures stay
    // until dismissed.
    private val seenActive = mutableSetOf<String>()
    private val justCompleted = MutableStateFlow<Set<String>>(emptySet())

    val downloads: StateFlow<List<DownloadItem>> = combine(
        downloadRepository.observeDownloads(),
        appPreferences.dismissedDownloads,
        justCompleted,
    ) { items, dismissed, completed ->
        items.filter { item ->
            when (item.state) {
                DownloadState.QUEUED, DownloadState.PREPARING, DownloadState.DOWNLOADING -> true
                DownloadState.DONE -> item.workId in completed
                DownloadState.FAILED -> item.workId !in dismissed
                DownloadState.CANCELLED -> false
            }
        }.sortedBy { item ->
            when (item.state) {
                DownloadState.DOWNLOADING -> 0
                DownloadState.PREPARING -> 1
                DownloadState.QUEUED -> 2
                DownloadState.FAILED -> 3
                else -> 4
            }
        }
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    init {
        viewModelScope.launch {
            downloadRepository.observeDownloads().collect { items ->
                items.forEach { item ->
                    if (item.isActive) seenActive += item.workId
                    if (item.state == DownloadState.DONE && item.workId in seenActive && item.workId !in justCompleted.value) {
                        seenActive -= item.workId
                        justCompleted.value = justCompleted.value + item.workId
                        launch {
                            delay(COMPLETED_LINGER_MS)
                            justCompleted.value = justCompleted.value - item.workId
                        }
                    }
                }
            }
        }
    }

    fun setView(view: LibraryView) {
        _view.value = view
    }

    fun setSort(sort: LibrarySort) = appPreferences.setLibrarySort(sort)

    fun createPlaylist(name: String, onCreated: (Long) -> Unit = {}) {
        if (name.isBlank()) return
        viewModelScope.launch { onCreated(playlistRepository.createPlaylist(name.trim())) }
    }

    fun playSong(song: SongEntity) {
        val songs = sortedSongs.value.orEmpty()
        val index = songs.indexOfFirst { it.id == song.id }.coerceAtLeast(0)
        playbackManager.playSong(songs, index)
    }

    fun playAll() {
        playbackManager.playSong(sortedSongs.value.orEmpty(), 0)
    }

    fun shuffleAll() = playbackManager.playShuffled(sortedSongs.value.orEmpty())

    fun cancelDownload(item: DownloadItem) = downloadRepository.cancel(item.videoId)

    fun retryDownload(item: DownloadItem) {
        appPreferences.dismissDownload(item.workId)
        downloadRepository.retry(item)
    }

    fun dismissDownload(item: DownloadItem) = appPreferences.dismissDownload(item.workId)

    fun playDownloaded(item: DownloadItem) {
        val songs = sortedSongs.value.orEmpty()
        val index = songs.indexOfFirst { it.id == item.songId || it.sourceVideoId == item.videoId }
        if (index >= 0) playbackManager.playSong(songs, index)
    }

    private companion object {
        const val COMPLETED_LINGER_MS = 3500L
    }
}
