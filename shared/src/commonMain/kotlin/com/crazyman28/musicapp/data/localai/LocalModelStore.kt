package com.crazyman28.musicapp.data.localai

import com.crazyman28.musicapp.util.PlatformFileRef
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.serialization.Serializable

sealed interface ModelDownload {
    val id: String
    data class Running(override val id: String, val bytes: Long, val total: Long) : ModelDownload {
        val fraction: Float? get() = if (total > 0) (bytes.toFloat() / total).coerceIn(0f, 1f) else null
    }
    data class Queued(override val id: String) : ModelDownload
    data class Failed(override val id: String, val message: String) : ModelDownload
}

/** Progress of copying a model file the user picked into app storage. */
data class ModelImport(val name: String, val bytes: Long, val total: Long)

/** Sidecar stored next to custom models, since their file names say nothing reliable. */
@Serializable
internal data class CustomModelMeta(val name: String, val format: String, val maxTokens: Int = DEFAULT_MAX_TOKENS)

internal const val DEFAULT_MAX_TOKENS = 1280

/**
 * The on-device models on this device: the platform's catalog, what is installed, downloads in
 * flight and imports. Android keeps them with WorkManager (LocalModelRepository), Windows and
 * Linux in the app data folder (DesktopLocalModelStore). The Models screen only talks to this.
 */
interface LocalModelStore {
    val runtime: ModelRuntime
    val catalog: List<LocalModelSpec>
    val installed: StateFlow<List<InstalledModel>>

    /** The model the AI screen will use; falls back to any installed model if the pick was deleted. */
    val activeModel: StateFlow<InstalledModel?>

    /** Running/queued/failed downloads by model id. Finished ones just show up in [installed]. */
    val downloads: Flow<Map<String, ModelDownload>>
    val import: StateFlow<ModelImport?>

    /** Room to leave free after a model lands. */
    val freeSpaceMargin: Long

    fun refresh()
    fun setActive(id: String)
    fun download(spec: LocalModelSpec)

    /** Starts a download from a direct link; returns why not, or null when it started. */
    fun downloadFromUrl(url: String): String?

    /** Stops a download and throws away the partial file. */
    fun cancel(id: String)
    fun dismissFailure(id: String)
    /** Deletes the model's file; false when it couldn't be deleted (Windows: something still has it open). */
    suspend fun delete(model: InstalledModel): Boolean

    /** Copies a model file the user picked into app storage; returns an error message or null. */
    suspend fun importFile(file: PlatformFileRef): String?
    fun storageUsed(): Long
    fun freeSpace(): Long
    fun sizeOf(model: InstalledModel): Long
}
