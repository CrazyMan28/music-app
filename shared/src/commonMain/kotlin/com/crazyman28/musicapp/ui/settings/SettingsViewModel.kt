package com.crazyman28.musicapp.ui.settings

import com.crazyman28.musicapp.data.ai.OnDeviceAiEngine
import com.crazyman28.musicapp.data.backup.BackupRepository
import com.crazyman28.musicapp.data.backup.BackupResult
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.mistral.AiEndpoints
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.data.settings.ThemeMode
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepository
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.util.NetworkResult
import com.crazyman28.musicapp.util.PlatformFileRef
import com.crazyman28.musicapp.util.appVersionName
import com.crazyman28.musicapp.util.downloadsStorageBytes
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
    // OpenRouter
    val openRouterApiKey: String = "",
    val savedOpenRouterKey: String = "",
    val openRouterModel: String = "",
    val openRouterTest: ConnectionTest = ConnectionTest.Idle,
    val openRouterModels: List<String> = emptyList(),
    // Local server (Ollama / LM Studio)
    val localServerUrl: String = "",
    val savedLocalServerUrl: String = "",
    val localServerModel: String = "",
    val localServerTest: ConnectionTest = ConnectionTest.Idle,
    val localServerModels: List<String> = emptyList(),
    val storageBytes: Long? = null,
    val appVersion: String = "",
) {
    val mistralDirty: Boolean get() = mistralApiKey.trim() != savedMistralKey
    val youtubeDirty: Boolean get() = youtubeApiKey.trim() != savedYoutubeKey
    val openRouterDirty: Boolean get() = openRouterApiKey.trim() != savedOpenRouterKey
    val localServerDirty: Boolean get() = localServerUrl.trim() != savedLocalServerUrl

    /** Models for the OpenRouter picker: the tested list, or at least the saved choice. */
    val openRouterModelOptions: List<String> get() = openRouterModels.ifEmpty { listOfNotNull(openRouterModel.ifBlank { null }) }
    val localServerModelOptions: List<String> get() = localServerModels.ifEmpty { listOfNotNull(localServerModel.ifBlank { null }) }

    companion object {
        val DEFAULT_MODELS = listOf("mistral-small-latest", "mistral-medium-latest", "mistral-large-latest")
    }
}

class SettingsViewModel(
    private val securePrefs: SecurePrefs,
    private val appPreferences: AppPreferences,
    private val mistralClient: MistralClient,
    private val youTubeSearchRepository: YouTubeSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playbackManager: PlaybackManager,
    private val backupRepository: BackupRepository,
    onDeviceAi: OnDeviceAiEngine,
) : ViewModel() {

    private val _uiState = MutableStateFlow(
        SettingsUiState(
            mistralApiKey = securePrefs.mistralApiKey.orEmpty(),
            youtubeApiKey = securePrefs.youtubeApiKey.orEmpty(),
            mistralModel = securePrefs.mistralModel,
            savedMistralKey = securePrefs.mistralApiKey.orEmpty(),
            savedYoutubeKey = securePrefs.youtubeApiKey.orEmpty(),
            openRouterApiKey = securePrefs.openRouterApiKey.orEmpty(),
            savedOpenRouterKey = securePrefs.openRouterApiKey.orEmpty(),
            openRouterModel = securePrefs.openRouterModel.orEmpty(),
            localServerUrl = securePrefs.localServerUrl,
            savedLocalServerUrl = securePrefs.localServerUrl,
            localServerModel = securePrefs.localServerModel.orEmpty(),
            appVersion = appVersionName(),
        ),
    )
    val uiState: StateFlow<SettingsUiState> = _uiState.asStateFlow()

    val accent: StateFlow<String?> = appPreferences.accent
    val themeMode: StateFlow<ThemeMode> = appPreferences.themeMode
    val artworkBackdrop: StateFlow<Boolean> = appPreferences.artworkBackdrop
    val aiEngine: StateFlow<AiEngine> = appPreferences.aiEngine
    val activeLocalModel: StateFlow<InstalledModel?> = onDeviceAi.activeModel

    fun setAiEngine(engine: AiEngine) = appPreferences.setAiEngine(engine)

    val aiProvider: StateFlow<AiProvider> = appPreferences.aiProvider
    val availableProviders: List<AiProvider> = AiProvider.available()

    fun setAiProvider(provider: AiProvider) = appPreferences.setAiProvider(provider)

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
            when (val r = mistralClient.testConnection(AiProvider.MISTRAL, key)) {
                is NetworkResult.Success -> {
                    saveMistralKey()
                    val models = r.data.models.ifEmpty { SettingsUiState.DEFAULT_MODELS }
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

    // ---- OpenRouter ----------------------------------------------------------------------------

    fun onOpenRouterKeyChanged(value: String) {
        _uiState.update { it.copy(openRouterApiKey = value, saved = false, openRouterTest = ConnectionTest.Idle) }
    }

    /** Saves the key; with no model chosen yet it also runs the test, which picks a free model. */
    fun saveOpenRouterKey() {
        val key = _uiState.value.openRouterApiKey.trim()
        securePrefs.openRouterApiKey = key.ifBlank { null }
        _uiState.update { it.copy(openRouterApiKey = key, savedOpenRouterKey = key, saved = true) }
        if (key.isNotBlank() && _uiState.value.openRouterModel.isBlank()) testOpenRouter()
    }

    fun removeOpenRouterKey() {
        _uiState.update { it.copy(openRouterApiKey = "") }
        saveOpenRouterKey()
        _uiState.update { it.copy(openRouterTest = ConnectionTest.Idle) }
    }

    fun onOpenRouterModelChanged(value: String) {
        val model = value.trim()
        securePrefs.openRouterModel = model.ifBlank { null }
        _uiState.update { it.copy(openRouterModel = model, saved = false) }
    }

    /** Checks the key in the field, saves it when it works, and loads the models (free ones first). */
    fun testOpenRouter() {
        val key = _uiState.value.openRouterApiKey.trim()
        if (key.isBlank() || _uiState.value.openRouterTest is ConnectionTest.Running) return
        viewModelScope.launch {
            _uiState.update { it.copy(openRouterTest = ConnectionTest.Running) }
            when (val r = mistralClient.testConnection(AiProvider.OPENROUTER, key)) {
                is NetworkResult.Success -> {
                    securePrefs.openRouterApiKey = key
                    val models = r.data.models
                    val current = _uiState.value.openRouterModel
                    val free = r.data.freeModelCount ?: 0
                    // Free models come first; never auto-pick a paid one.
                    val chosen = current.ifBlank { if (free > 0) models.first() else "" }
                    if (chosen != current) onOpenRouterModelChanged(chosen)
                    val summary = buildString {
                        append("Connected · $free free model${if (free == 1) "" else "s"}")
                        when {
                            chosen != current -> append(" · picked $chosen")
                            chosen.isBlank() -> append(" · pick a model below")
                        }
                    }
                    _uiState.update {
                        it.copy(
                            openRouterApiKey = key,
                            savedOpenRouterKey = key,
                            openRouterTest = ConnectionTest.Passed(summary),
                            openRouterModels = (models + listOfNotNull(current.ifBlank { null })).distinct(),
                        )
                    }
                }
                is NetworkResult.Error -> _uiState.update { it.copy(openRouterTest = ConnectionTest.Failed(r.message)) }
                NetworkResult.Loading -> Unit
            }
        }
    }

    // ---- Local server (Ollama / LM Studio) -------------------------------------------------------

    fun onLocalServerUrlChanged(value: String) {
        _uiState.update { it.copy(localServerUrl = value, saved = false, localServerTest = ConnectionTest.Idle) }
    }

    fun saveLocalServerUrl() {
        val url = AiEndpoints.normalizeBaseUrl(_uiState.value.localServerUrl)
        securePrefs.localServerUrl = url
        _uiState.update { it.copy(localServerUrl = url, savedLocalServerUrl = url, saved = true) }
    }

    /** Fills in a well-known server's address and tests it straight away. */
    fun useLocalServerPreset(url: String) {
        _uiState.update { it.copy(localServerUrl = url, localServerTest = ConnectionTest.Idle) }
        testLocalServer()
    }

    fun onLocalServerModelChanged(value: String) {
        val model = value.trim()
        securePrefs.localServerModel = model.ifBlank { null }
        _uiState.update { it.copy(localServerModel = model, saved = false) }
    }

    /** Lists the server's models; on success saves the URL and picks the first model if none (or a missing one) is set. */
    fun testLocalServer() {
        val url = _uiState.value.localServerUrl.trim()
        if (url.isBlank() || _uiState.value.localServerTest is ConnectionTest.Running) return
        viewModelScope.launch {
            _uiState.update { it.copy(localServerTest = ConnectionTest.Running) }
            when (val r = mistralClient.testConnection(AiProvider.LOCAL_SERVER, url)) {
                is NetworkResult.Success -> {
                    saveLocalServerUrl()
                    val models = r.data.models
                    val current = _uiState.value.localServerModel
                    val chosen = current.takeIf { it in models } ?: models.first()
                    if (chosen != current) onLocalServerModelChanged(chosen)
                    val server = AiEndpoints.localServerKind(_uiState.value.localServerUrl).label
                    _uiState.update {
                        it.copy(
                            localServerTest = ConnectionTest.Passed(
                                "Connected to $server · ${models.size} model${if (models.size == 1) "" else "s"}" +
                                    if (chosen != current) " · using $chosen" else "",
                            ),
                            localServerModels = models,
                        )
                    }
                }
                is NetworkResult.Error -> _uiState.update { it.copy(localServerTest = ConnectionTest.Failed(r.message)) }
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
    fun setThemeMode(mode: ThemeMode) = appPreferences.setThemeMode(mode)
    fun setArtworkBackdrop(enabled: Boolean) = appPreferences.setArtworkBackdrop(enabled)

    fun clearFinishedDownloads() = downloadRepository.clearFinished()

    fun stopPlayback() = playbackManager.stop()

    // ---- Library backup ------------------------------------------------------------------------

    private val _backupBusy = MutableStateFlow(false)
    val backupBusy: StateFlow<Boolean> = _backupBusy.asStateFlow()

    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()

    fun exportLibrary(fileRef: PlatformFileRef) = runBackup {
        when (val r = backupRepository.export(fileRef)) {
            is BackupResult.Exported -> "Exported ${plural(r.songs, "song")} and ${plural(r.playlists, "playlist")}"
            is BackupResult.Failed -> r.message
            is BackupResult.Imported -> ""
        }
    }

    fun importLibrary(fileRef: PlatformFileRef) = runBackup {
        when (val r = backupRepository.import(fileRef)) {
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
            val bytes = withContext(Dispatchers.IO) { downloadsStorageBytes() }
            _uiState.update { it.copy(storageBytes = bytes) }
        }
    }
}
