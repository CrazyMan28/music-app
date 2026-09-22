package com.crazyman28.musicapp.ui.ask

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.model.SongAlternate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.ui.candidates.PendingSongQueryHolder
import com.crazyman28.musicapp.util.NetworkResult
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

data class AskUiState(
    val inputText: String = "",
    val isLoading: Boolean = false,
    val errorMessage: String? = null,
    val missingMistralKey: Boolean = false,
    val readyQuery: SongQuery? = null,
)

@HiltViewModel
class AskViewModel @Inject constructor(
    private val mistralClient: MistralClient,
    private val securePrefs: SecurePrefs,
    private val pendingSongQueryHolder: PendingSongQueryHolder,
) : ViewModel() {

    private val _uiState = MutableStateFlow(AskUiState(missingMistralKey = securePrefs.mistralApiKey == null))
    val uiState: StateFlow<AskUiState> = _uiState.asStateFlow()

    fun onInputChanged(text: String) {
        _uiState.value = _uiState.value.copy(inputText = text, errorMessage = null)
    }

    fun refreshKeyState() {
        _uiState.value = _uiState.value.copy(missingMistralKey = securePrefs.mistralApiKey == null)
    }

    /** Ask Mistral to resolve the free-text request into a structured song query. */
    fun submit(onReady: () -> Unit) {
        val text = _uiState.value.inputText.trim()
        if (text.isBlank()) return

        viewModelScope.launch {
            _uiState.value = _uiState.value.copy(isLoading = true, errorMessage = null)
            when (val result = mistralClient.resolveSongQuery(text)) {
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
}
