package com.crazyman28.musicapp.ui.settings

import androidx.lifecycle.ViewModel
import com.crazyman28.musicapp.data.settings.SecurePrefs
import dagger.hilt.android.lifecycle.HiltViewModel
import javax.inject.Inject
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

data class SettingsUiState(
    val mistralApiKey: String = "",
    val youtubeApiKey: String = "",
    val mistralModel: String = "",
    val saved: Boolean = false,
)

@HiltViewModel
class SettingsViewModel @Inject constructor(
    private val securePrefs: SecurePrefs,
) : ViewModel() {

    private val _uiState = MutableStateFlow(
        SettingsUiState(
            mistralApiKey = securePrefs.mistralApiKey.orEmpty(),
            youtubeApiKey = securePrefs.youtubeApiKey.orEmpty(),
            mistralModel = securePrefs.mistralModel,
        ),
    )
    val uiState: StateFlow<SettingsUiState> = _uiState.asStateFlow()

    fun onMistralKeyChanged(value: String) {
        _uiState.value = _uiState.value.copy(mistralApiKey = value, saved = false)
    }

    fun onYoutubeKeyChanged(value: String) {
        _uiState.value = _uiState.value.copy(youtubeApiKey = value, saved = false)
    }

    fun onMistralModelChanged(value: String) {
        _uiState.value = _uiState.value.copy(mistralModel = value, saved = false)
    }

    fun save() {
        val state = _uiState.value
        securePrefs.mistralApiKey = state.mistralApiKey.trim().ifBlank { null }
        securePrefs.youtubeApiKey = state.youtubeApiKey.trim().ifBlank { null }
        securePrefs.mistralModel = state.mistralModel.trim().ifBlank { "mistral-small-latest" }
        _uiState.value = _uiState.value.copy(saved = true)
    }
}
