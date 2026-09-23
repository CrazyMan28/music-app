package com.crazyman28.musicapp.ui.settings

import android.content.Context
import android.net.Uri
import com.crazyman28.musicapp.data.backup.BackupRepository
import com.crazyman28.musicapp.data.backup.BackupResult
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalModelRepository
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.util.NetworkResult
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import java.io.File
import javax.inject.Inject
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

sealed interface ConnectionTest {
    data object Idle : ConnectionTest
    data object Running : ConnectionTest
    data class Passed(val message: String) : ConnectionTest
    data class Failed(val message: String) : ConnectionTest
}

data class SettingsUiState(
    val mistralApiKey: String = "",
    val youtubeApiKey: String = "",
    val mistralModel: String = "",
    val saved: Boolean = false,
    // Persisted values, to show configured state and detect unsaved edits.
    val savedMistralKey: String = "",
    val savedYoutubeKey: String = "",
    val mistralTest: ConnectionTest = ConnectionTest.Idle,
    val youtubeTest: ConnectionTest = ConnectionTest.Idle,
    val availableModels: List<String> = DEFAULT_MODELS,
    val storageBytes: Long? = null,
    val appVersion: String = "",
) {
    val mistralDirty: Boolean get() = mistralApiKey.trim() != savedMistralKey
    val youtubeDirty: Boolean get() = youtubeApiKey.trim() != savedYoutubeKey

    companion object {
        val DEFAULT_MODELS = listOf("mistral-small-latest", "mistral-medium-latest", "mistral-large-latest")
    }
}

@HiltViewModel
class SettingsViewModel @Inject constructor(
    @ApplicationContext private val context: Context,
    private val securePrefs: SecurePrefs,
    private val appPreferences: AppPreferences,
    private val mistralClient: MistralClient,
    private val youTubeSearchRepository: YouTubeSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playbackManager: PlaybackManager,
    private val backupRepository: BackupRepository,
    localModels: LocalModelRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(
        SettingsUiState(
            mistralApiKey = securePrefs.mistralApiKey.orEmpty(),
            youtubeApiKey = securePrefs.youtubeApiKey.orEmpty(),
            mistralModel = securePrefs.mistralModel,
            savedMistralKey = securePrefs.mistralApiKey.orEmpty(),
            savedYoutubeKey = securePrefs.youtubeApiKey.orEmpty(),
            appVersion = runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull().orEmpty(),
        ),
    )
    val uiState: StateFlow<SettingsUiState> = _uiState.asStateFlow()

    val accent: StateFlow<String?> = appPreferences.accent
    val artworkBackdrop: StateFlow<Boolean> = appPreferences.artworkBackdrop
    val aiEngine: StateFlow<AiEngine> = appPreferences.aiEngine
    val activeLocalModel: StateFlow<InstalledModel?> = localModels.activeModel

    fun setAiEngine(engine: AiEngine) = appPreferences.setAiEngine(engine)

    init {
        refreshStorage()
    }

    fun onMistralKeyChanged(value: String) {
        _uiState.update { it.copy(mistralApiKey = value, saved = false, mistralTest = ConnectionTest.Idle) }
    }

    fun onYoutubeKeyChanged(value: String) {
        _uiState.update { it.copy(youtubeApiKey = value, saved = false, youtubeTest = ConnectionTest.Idle) }
    }

    /** Model changes apply immediately - there's nothing to "confirm". */
    fun onMistralModelChanged(value: String) {
        val model = value.trim().ifBlank { SettingsUiState.DEFAULT_MODELS.first() }
        securePrefs.mistralModel = model
        _uiState.update { it.copy(mistralModel = model, saved = false) }
    }

    /** Persists everything (kept for completeness; the UI saves per-field). */
    fun save() {
        saveMistralKey()
        saveYoutubeKey()
        onMistralModelChanged(_uiState.value.mistralModel)
        _uiState.update { it.copy(saved = true) }
    }

    fun saveMistralKey() {
        val key = _uiState.value.mistralApiKey.trim()
        securePrefs.mistralApiKey = key.ifBlank { null }
        _uiState.update { it.copy(mistralApiKey = key, savedMistralKey = key, saved = true) }
    }

    fun saveYoutubeKey() {
        val key = _uiState.value.youtubeApiKey.trim()
        securePrefs.youtubeApiKey = key.ifBlank { null }
        _uiState.update { it.copy(youtubeApiKey = key, savedYoutubeKey = key, saved = true) }
    }

    fun removeMistralKey() {
        _uiState.update { it.copy(mistralApiKey = "") }
        saveMistralKey()
        _uiState.update { it.copy(mistralTest = ConnectionTest.Idle) }
    }

    fun removeYoutubeKey() {
        _uiState.update { it.copy(youtubeApiKey = "") }
        saveYoutubeKey()
        _uiState.update { it.copy(youtubeTest = ConnectionTest.Idle) }
    }

    /** Tests the key currently in the field; saves it automatically when it works. */
    fun testMistral() {
        val key = _uiState.value.mistralApiKey.trim()
        if (key.isBlank()) return
        viewModelScope.launch {
            _uiState.update { it.copy(mistralTest = ConnectionTest.Running) }
            when (val r = mistralClient.testKey(key)) {
                is NetworkResult.Success -> {
                    saveMistralKey()
                    val models = r.data.ifEmpty { SettingsUiState.DEFAULT_MODELS }
                    _uiState.update {
                        it.copy(
                            mistralTest = ConnectionTest.Passed("Connected · ${models.size} models available"),
                            availableModels = (SettingsUiState.DEFAULT_MODELS + models).distinct(),
                        )
                    }
                }
                is NetworkResult.Error -> _uiState.update { it.copy(mistralTest = ConnectionTest.Failed(r.message)) }
                NetworkResult.Loading -> Unit
            }
        }
    }

    fun testYoutube() {
        val key = _uiState.value.youtubeApiKey.trim()
        if (key.isBlank()) return
        viewModelScope.launch {
            _uiState.update { it.copy(youtubeTest = ConnectionTest.Running) }
            val error = youTubeSearchRepository.testKey(key)
            if (error == null) {
                saveYoutubeKey()
                _uiState.update { it.copy(youtubeTest = ConnectionTest.Passed("Connected to YouTube Data API")) }
            } else {
                _uiState.update { it.copy(youtubeTest = ConnectionTest.Failed(error)) }
            }
        }
    }

    fun setAccent(name: String) = appPreferences.setAccent(name)
    fun setArtworkBackdrop(enabled: Boolean) = appPreferences.setArtworkBackdrop(enabled)

    fun clearFinishedDownloads() = downloadRepository.clearFinished()

    fun stopPlayback() = playbackManager.stop()

    // ---- Library backup ------------------------------------------------------------------------

    private val _backupBusy = MutableStateFlow(false)
    val backupBusy: StateFlow<Boolean> = _backupBusy.asStateFlow()

    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()

    fun exportLibrary(uri: Uri) = runBackup {
        when (val r = backupRepository.export(uri)) {
            is BackupResult.Exported -> "Exported ${plural(r.songs, "song")} and ${plural(r.playlists, "playlist")}"
            is BackupResult.Failed -> r.message
            is BackupResult.Imported -> ""
        }
    }

    fun importLibrary(uri: Uri) = runBackup {
        when (val r = backupRepository.import(uri)) {
            is BackupResult.Imported -> buildString {
                append("Restored ${plural(r.playlists, "playlist")}")
                if (r.downloading > 0) append(" · downloading ${plural(r.downloading, "song")}")
                if (r.alreadyHere > 0) append(" · ${r.alreadyHere} already here")
            }
            is BackupResult.Failed -> r.message
            is BackupResult.Exported -> ""
        }
    }

    private fun runBackup(block: suspend () -> String) {
        if (_backupBusy.value) return
        viewModelScope.launch {
            _backupBusy.value = true
            val message = block()
            _backupBusy.value = false
            if (message.isNotBlank()) _messages.send(message)
        }
    }

    private fun plural(n: Int, word: String) = if (n == 1) "1 $word" else "$n ${word}s"

    fun refreshStorage() {
        viewModelScope.launch {
            val bytes = withContext(Dispatchers.IO) {
                File(context.getExternalFilesDir(null), "music").listFiles()?.sumOf { it.length() } ?: 0L
            }
            _uiState.update { it.copy(storageBytes = bytes) }
        }
    }
}
