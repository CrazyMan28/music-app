package com.crazyman28.musicapp.ui.ask

import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.ai.AiReadiness
import com.crazyman28.musicapp.data.ai.SongAi
import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.data.model.SongAlternate
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.model.SongRecommendation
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
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit

enum class AskMode { DISCOVER, IDENTIFY }

/** Result of looking an AI suggestion up on YouTube/NewPipe. */
sealed interface MatchState {
    data object Resolving : MatchState
    data class Found(val candidate: SongCandidate) : MatchState
    data object NotFound : MatchState
}

data class AskUiState(
    val inputText: String = "",
    val mode: AskMode = AskMode.DISCOVER,
    val isLoading: Boolean = false,
    val errorMessage: String? = null,
    val readiness: AiReadiness = AiReadiness.Ready(com.crazyman28.musicapp.data.settings.AiEngine.CLOUD, null),
    val readyQuery: SongQuery? = null,
    val lastPrompt: String? = null,
    val recommendations: AiRecommendations? = null,
) {
    val canAsk: Boolean get() = readiness is AiReadiness.Ready
    val onDevice: Boolean get() = (readiness as? AiReadiness.Ready)?.engine == com.crazyman28.musicapp.data.settings.AiEngine.ON_DEVICE
}

@HiltViewModel
class AskViewModel @Inject constructor(
    savedStateHandle: SavedStateHandle,
    private val songAi: SongAi,
    private val pendingSongQueryHolder: PendingSongQueryHolder,
    private val songSearchRepository: SongSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playlistRepository: PlaylistRepository,
    private val playbackManager: PlaybackManager,
    private val appPreferences: AppPreferences,
) : ViewModel() {

    private val _uiState = MutableStateFlow(AskUiState(readiness = songAi.readiness()))
    val uiState: StateFlow<AskUiState> = _uiState.asStateFlow()

    /** Per-recommendation lookup state, keyed by [SongRecommendation.key]. */
    private val _matches = MutableStateFlow<Map<String, MatchState>>(emptyMap())
    val matches: StateFlow<Map<String, MatchState>> = _matches.asStateFlow()

    val recentPrompts: StateFlow<List<String>> = appPreferences.recentPrompts

    val playlists: StateFlow<List<PlaylistSummary>> = playlistRepository.playlistSummaries()
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val songsByVideo: StateFlow<Map<String, SongEntity>> = playlistRepository.allSongs()
        .map { list -> list.associateBy { it.sourceVideoId } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    val downloadsByVideo: StateFlow<Map<String, DownloadItem>> = downloadRepository.observeDownloads()
        .map { list -> list.associateBy { it.videoId } }
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    private var requestJob: Job? = null
    private val lookupPermits = Semaphore(LOOKUP_CONCURRENCY)

    init {
        viewModelScope.launch {
            songAi.readinessUpdates().collect { r -> _uiState.update { it.copy(readiness = r) } }
        }
        savedStateHandle.get<String>(Destination.Ask.ARG_PROMPT)?.takeIf { it.isNotBlank() }?.let { prompt ->
            _uiState.update { it.copy(inputText = prompt) }
            if (songAi.readiness() is AiReadiness.Ready) discover()
        }
    }

    fun onInputChanged(text: String) {
        _uiState.update { it.copy(inputText = text, errorMessage = null) }
    }

    fun setMode(mode: AskMode) {
        _uiState.update { it.copy(mode = mode, errorMessage = null) }
    }

    fun refreshKeyState() {
        _uiState.update { it.copy(readiness = songAi.readiness()) }
    }

    fun submitCurrent(onIdentifyReady: () -> Unit) {
        when (_uiState.value.mode) {
            AskMode.DISCOVER -> discover()
            AskMode.IDENTIFY -> submit(onIdentifyReady)
        }
    }

    /** Ask the AI to resolve the free-text request into a structured song query. */
    fun submit(onReady: () -> Unit) {
        val text = _uiState.value.inputText.trim()
        if (text.isBlank()) return

        viewModelScope.launch {
            _uiState.value = _uiState.value.copy(isLoading = true, errorMessage = null)
            when (val result = songAi.resolveSongQuery(text)) {
                is NetworkResult.Success -> {
                    pendingSongQueryHolder.pending = result.data
                    _uiState.value = _uiState.value.copy(isLoading = false, readyQuery = result.data)
                    onReady()
                }
                is NetworkResult.Error -> {
                    _uiState.value = _uiState.value.copy(isLoading = false, errorMessage = result.message)
                }
                NetworkResult.Loading -> Unit
            }
        }
    }

    /** Bypass path for when Mistral is unavailable/rate-limited: user types title/artist directly. */
    fun submitManual(title: String, artist: String, onReady: () -> Unit) {
        if (title.isBlank()) return
        val query = SongQuery(
            title = title.trim(),
            artist = artist.trim(),
            alternates = emptyList<SongAlternate>(),
            searchQuery = listOf(title, artist).filter { it.isNotBlank() }.joinToString(" "),
        )
        pendingSongQueryHolder.pending = query
        onReady()
    }

    /** Discovery mode: natural-language request -> list of suggested songs with reasons. */
    fun discover(prompt: String = _uiState.value.inputText) {
        val text = prompt.trim()
        if (text.isBlank()) return
        appPreferences.addRecentPrompt(text)
        requestJob?.cancel()
        requestJob = viewModelScope.launch {
            _uiState.update { it.copy(inputText = text, isLoading = true, errorMessage = null, lastPrompt = text, recommendations = null) }
            _matches.value = emptyMap()
            when (val result = songAi.recommendSongs(text)) {
                is NetworkResult.Success -> {
                    _uiState.update { it.copy(isLoading = false, recommendations = result.data) }
                    resolveMatches(result.data.songs)
                }
                is NetworkResult.Error -> _uiState.update { it.copy(isLoading = false, errorMessage = result.message) }
                NetworkResult.Loading -> Unit
            }
        }
    }

    fun retry() {
        _uiState.value.lastPrompt?.let(::discover) ?: discover()
    }

    fun clearResults() {
        requestJob?.cancel()
        _uiState.update { it.copy(recommendations = null, lastPrompt = null, errorMessage = null, isLoading = false) }
        _matches.value = emptyMap()
    }

    fun clearRecentPrompts() = appPreferences.clearRecentPrompts()

    /** Looks each suggestion up (a few at a time) so cards can show real artwork + a download button. */
    private fun resolveMatches(songs: List<SongRecommendation>) {
        _matches.value = songs.associate { it.key to MatchState.Resolving }
        songs.forEach { rec ->
            viewModelScope.launch {
                val state = lookupPermits.withPermit {
                    when (val r = songSearchRepository.search(rec.toSongQuery(), maxResults = 1)) {
                        is NetworkResult.Success -> r.data.firstOrNull()?.let { MatchState.Found(it) } ?: MatchState.NotFound
                        else -> MatchState.NotFound
                    }
                }
                _matches.update { it + (rec.key to state) }
            }
        }
    }

    fun download(rec: SongRecommendation, playlistId: Long? = null) {
        val candidate = (_matches.value[rec.key] as? MatchState.Found)?.candidate ?: return
        downloadRepository.startDownload(candidate.copy(title = rec.title), rec.artist, playlistId)
    }

    fun downloadToNewPlaylist(rec: SongRecommendation, name: String) = viewModelScope.launch {
        download(rec, playlistRepository.createPlaylist(name))
    }

    /** Downloads every found suggestion that isn't already in the library or downloading. */
    fun downloadAll(): Int {
        val recs = _uiState.value.recommendations?.songs.orEmpty()
        var count = 0
        recs.forEach { rec ->
            val candidate = (_matches.value[rec.key] as? MatchState.Found)?.candidate ?: return@forEach
            val inLibrary = songsByVideo.value.containsKey(candidate.videoId)
            val downloading = downloadsByVideo.value[candidate.videoId]?.isActive == true
            if (!inLibrary && !downloading) {
                downloadRepository.startDownload(candidate.copy(title = rec.title), rec.artist, null)
                count++
            }
        }
        return count
    }

    /** Saves all AI picks into a new playlist named after the prompt (downloading as needed). */
    fun saveAllAsPlaylist(name: String) = viewModelScope.launch {
        val id = playlistRepository.createPlaylist(name)
        _uiState.value.recommendations?.songs.orEmpty().forEach { rec ->
            val candidate = (_matches.value[rec.key] as? MatchState.Found)?.candidate ?: return@forEach
            val existing = songsByVideo.value[candidate.videoId]
            if (existing != null) playlistRepository.addSongToPlaylist(id, existing.id)
            else downloadRepository.startDownload(candidate.copy(title = rec.title), rec.artist, id)
        }
    }

    fun cancel(item: DownloadItem) = downloadRepository.cancel(item.videoId)

    fun play(song: SongEntity) = playbackManager.playSong(listOf(song), 0)

    /** Sends one suggestion to the classic "pick the right version" screen. */
    fun pickVersion(rec: SongRecommendation) {
        pendingSongQueryHolder.pending = rec.toSongQuery()
    }

    private companion object {
        const val LOOKUP_CONCURRENCY = 3
    }
}

val SongRecommendation.key: String get() = "${title.lowercase()}|${artist.lowercase()}"
