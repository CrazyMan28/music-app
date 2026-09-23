package com.crazyman28.musicapp.ui.models

import android.app.ActivityManager
import android.content.Context
import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalLlm
import com.crazyman28.musicapp.data.localai.LocalModelCatalog
import com.crazyman28.musicapp.data.localai.LocalModelRepository
import com.crazyman28.musicapp.data.localai.LocalModelSpec
import com.crazyman28.musicapp.data.localai.ModelDownload
import com.crazyman28.musicapp.data.localai.ModelImport
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AppPreferences
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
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

@HiltViewModel
class ModelsViewModel @Inject constructor(
    @ApplicationContext context: Context,
    private val repository: LocalModelRepository,
    private val appPreferences: AppPreferences,
    private val localLlm: LocalLlm,
) : ViewModel() {

    val catalog: List<LocalModelSpec> = LocalModelCatalog.models

    val installed: StateFlow<List<InstalledModel>> = repository.installed
    val active: StateFlow<InstalledModel?> = repository.activeModel
    val engine: StateFlow<AiEngine> = appPreferences.aiEngine
    val import: StateFlow<ModelImport?> = repository.import

    val downloads: StateFlow<Map<String, ModelDownload>> = repository.downloads
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyMap())

    private val _storage = MutableStateFlow(StorageInfo(0L, 0L))
    val storage: StateFlow<StorageInfo> = _storage.asStateFlow()

    /** Total RAM in whole GB, for "needs 6 GB RAM" warnings. */
    val deviceRamGb: Int = runCatching {
        val info = ActivityManager.MemoryInfo()
        context.getSystemService(ActivityManager::class.java).getMemoryInfo(info)
        // totalMem excludes kernel-reserved memory, so an "8 GB" phone reports ~7.4 GB; round up.
        Math.ceil(info.totalMem / 1_000_000_000.0).toInt()
    }.getOrDefault(0)

    private val _messages = Channel<String>(Channel.BUFFERED)
    val messages = _messages.receiveAsFlow()

    init {
        repository.refresh()
        // Keep the storage figure in step with installs and removals.
        viewModelScope.launch {
            combine(repository.installed, downloads) { _, _ -> Unit }.collect { refreshStorage() }
        }
    }

    private suspend fun refreshStorage() {
        _storage.value = withContext(Dispatchers.IO) { StorageInfo(repository.storageUsed(), repository.freeSpace()) }
    }

    fun setEngine(engine: AiEngine) = appPreferences.setAiEngine(engine)

    fun download(spec: LocalModelSpec) {
        if (spec.sizeBytes + LocalModelRepository.FREE_SPACE_MARGIN > repository.freeSpace()) {
            viewModelScope.launch { _messages.send("Not enough free space for ${spec.name}.") }
            return
        }
        repository.download(spec)
    }

    fun cancel(id: String) = repository.cancel(id)

    fun dismissFailure(id: String) = repository.dismissFailure(id)

    fun use(model: InstalledModel) {
        repository.setActive(model.id)
        appPreferences.setAiEngine(AiEngine.ON_DEVICE)
        viewModelScope.launch { _messages.send("AI tab now uses ${model.name}") }
    }

    fun delete(model: InstalledModel) {
        if (active.value?.id == model.id) localLlm.unload()
        repository.delete(model)
        viewModelScope.launch { _messages.send("Deleted ${model.name}") }
    }

    fun importFile(uri: Uri) {
        viewModelScope.launch {
            val error = repository.importFile(uri)
            _messages.send(error ?: "Model imported")
        }
    }

    fun downloadFromUrl(url: String) {
        val error = repository.downloadFromUrl(url)
        viewModelScope.launch { _messages.send(error ?: "Download started") }
    }
}
