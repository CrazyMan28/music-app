package com.crazyman28.musicapp.ui.models

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.ai.OnDeviceAiEngine
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalModelSpec
import com.crazyman28.musicapp.data.localai.LocalModelStore
import com.crazyman28.musicapp.data.localai.ModelDownload
import com.crazyman28.musicapp.data.localai.ModelImport
import com.crazyman28.musicapp.data.localai.ModelRuntime
import com.crazyman28.musicapp.data.localai.formatBytes
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.util.PlatformFileRef
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.IO
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class StorageInfo(val usedBytes: Long, val freeBytes: Long)

/** The Models screen on every platform: the platform's catalog and model store, and the engine pick. */
class ModelsViewModel(
    private val store: LocalModelStore,
    private val appPreferences: AppPreferences,
    private val engine: OnDeviceAiEngine,
    /** Total RAM in GB for "may be too big" warnings; 0 when unknown. */
    val deviceRamGb: Int,
) : ViewModel() {

    val catalog: List<LocalModelSpec> = store.catalog
    val runtime: ModelRuntime = store.runtime

    val installed: StateFlow<List<InstalledModel>> = store.installed
    val active: StateFlow<InstalledModel?> = store.activeModel
    val aiEngine: StateFlow<AiEngine> = appPreferences.aiEngine
    val import: StateFlow<ModelImport?> = store.import

    val downloads: StateFlow<Map<String, ModelDownload>> = store.downloads
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    private val _storage = MutableStateFlow(StorageInfo(0L, 0L))
    val storage: StateFlow<StorageInfo> = _storage.asStateFlow()

    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages: Flow<String> = _messages.receiveAsFlow()

    init {
        store.refresh()
        // Keep the storage figure in step with installs and removals.
        viewModelScope.launch {
            combine(store.installed, downloads) { _, _ -> Unit }.collect { refreshStorage() }
        }
    }

    private suspend fun refreshStorage() {
        _storage.value = withContext(Dispatchers.IO) { StorageInfo(store.storageUsed(), store.freeSpace()) }
    }

    fun setEngine(engine: AiEngine) = appPreferences.setAiEngine(engine)

    fun download(spec: LocalModelSpec) {
        if (spec.sizeBytes + store.freeSpaceMargin > store.freeSpace()) {
            send("Not enough free space for ${spec.name} - it needs ${formatBytes(spec.sizeBytes)}.")
            return
        }
        store.download(spec)
    }

    fun cancel(id: String) = store.cancel(id)

    fun dismissFailure(id: String) = store.dismissFailure(id)

    fun use(model: InstalledModel) {
        store.setActive(model.id)
        appPreferences.setAiEngine(AiEngine.ON_DEVICE)
        send("AI now uses ${model.name}")
    }

    /**
     * Frees the model in the engine first - whether or not it is the active one, since the engine
     * keeps the last-used model warm for a while after a switch - and only then deletes the file.
     */
    fun delete(model: InstalledModel) {
        viewModelScope.launch {
            engine.release(model.filePath)
            val deleted = store.delete(model)
            _messages.send(
                if (deleted) "Deleted ${model.name}"
                else "Couldn't delete ${model.name}. Close any app that is using the file and try again.",
            )
        }
    }

    fun sizeOf(model: InstalledModel): Long = store.sizeOf(model)

    fun importFile(file: PlatformFileRef) {
        viewModelScope.launch {
            val error = store.importFile(file)
            _messages.send(error ?: "Model imported")
        }
    }

    fun downloadFromUrl(url: String) {
        send(store.downloadFromUrl(url) ?: "Download started")
    }

    private fun send(message: String) {
        viewModelScope.launch { _messages.send(message) }
    }
}
