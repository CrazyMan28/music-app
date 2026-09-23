package com.crazyman28.musicapp.data.localai

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import androidx.work.Constraints
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.settings.AppPreferences
import dagger.hilt.android.qualifiers.ApplicationContext
import java.io.File
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/** A model file on disk that the on-device engine can load. */
data class InstalledModel(
    val id: String,
    val name: String,
    val file: File,
    val format: ChatFormat,
    val maxTokens: Int,
    /** Imported or downloaded from a custom URL rather than the catalog. */
    val custom: Boolean,
) {
    val sizeBytes: Long get() = file.length()
}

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

@Singleton
class LocalModelRepository @Inject constructor(
    @ApplicationContext private val context: Context,
    private val appPreferences: AppPreferences,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val workManager = WorkManager.getInstance(context)

    val modelsDir: File get() = File(context.filesDir, MODELS_DIR).apply { mkdirs() }

    private val _installed = MutableStateFlow<List<InstalledModel>>(emptyList())
    val installed: StateFlow<List<InstalledModel>> = _installed.asStateFlow()

    /** The model the AI screen will use; falls back to any installed model if the pick was deleted. */
    val activeModel: StateFlow<InstalledModel?> = combine(_installed, appPreferences.activeLocalModel) { models, id ->
        models.firstOrNull { it.id == id } ?: models.firstOrNull()
    }.stateIn(scope, SharingStarted.Eagerly, null)

    private val _import = MutableStateFlow<ModelImport?>(null)
    val import: StateFlow<ModelImport?> = _import.asStateFlow()

    private val dismissedFailures = MutableStateFlow<Set<String>>(emptySet())

    /** Running/queued/failed downloads by model id. Finished ones just show up in [installed]. */
    val downloads: Flow<Map<String, ModelDownload>> = combine(
        workManager.getWorkInfosByTagFlow(ModelDownloadWorker.TAG),
        dismissedFailures,
    ) { infos, dismissed ->
        buildMap {
            infos.forEach { info ->
                val id = info.tags.firstOrNull { it.startsWith(ID_TAG_PREFIX) }?.removePrefix(ID_TAG_PREFIX) ?: return@forEach
                when (info.state) {
                    WorkInfo.State.RUNNING -> put(
                        id,
                        ModelDownload.Running(
                            id,
                            info.progress.getLong(ModelDownloadWorker.KEY_BYTES, 0L),
                            info.progress.getLong(ModelDownloadWorker.KEY_TOTAL, 0L),
                        ),
                    )
                    WorkInfo.State.ENQUEUED, WorkInfo.State.BLOCKED -> put(id, ModelDownload.Queued(id))
                    WorkInfo.State.FAILED -> if (id !in dismissed && id !in this) {
                        put(id, ModelDownload.Failed(id, info.outputData.getString(ModelDownloadWorker.KEY_ERROR) ?: "Download failed"))
                    }
                    WorkInfo.State.SUCCEEDED, WorkInfo.State.CANCELLED -> Unit
                }
            }
        }
    }

    init {
        refresh()
    }

    fun refresh() {
        scope.launch { _installed.value = scan() }
    }

    private fun scan(): List<InstalledModel> {
        val dir = modelsDir
        val catalog = LocalModelCatalog.models.mapNotNull { spec ->
            val file = File(dir, spec.fileName)
            if (file.isFile) InstalledModel(spec.id, spec.name, file, spec.format, spec.maxTokens, custom = false) else null
        }
        val catalogFiles = LocalModelCatalog.models.map { it.fileName }.toSet()
        val custom = dir.listFiles().orEmpty()
            .filter { it.isFile && it.name !in catalogFiles && it.extension in MODEL_EXTENSIONS }
            .map { file ->
                val meta = File(dir, file.name + META_SUFFIX).takeIf { it.isFile }
                    ?.let { runCatching { json.decodeFromString<CustomModelMeta>(it.readText()) }.getOrNull() }
                InstalledModel(
                    id = file.name,
                    name = meta?.name ?: file.nameWithoutExtension,
                    file = file,
                    format = meta?.format?.let { f -> ChatFormat.entries.firstOrNull { it.name == f } }
                        ?: ChatFormat.guessFromFileName(file.name),
                    maxTokens = meta?.maxTokens ?: DEFAULT_MAX_TOKENS,
                    custom = true,
                )
            }
            .sortedBy { it.name.lowercase() }
        return catalog + custom
    }

    fun setActive(id: String) = appPreferences.setActiveLocalModel(id)

    fun download(spec: LocalModelSpec) = enqueue(spec.id, spec.url, spec.fileName, spec.name, meta = null, expectedBytes = spec.sizeBytes)

    /** Downloads any MediaPipe `.task` / `.litertlm` bundle from a direct link. */
    fun downloadFromUrl(url: String): String? {
        val clean = url.trim()
        val uri = runCatching { Uri.parse(clean) }.getOrNull()
        if (uri?.scheme !in setOf("http", "https") || uri?.host.isNullOrBlank()) return "That doesn't look like a web link."
        val fileName = uri!!.lastPathSegment?.substringAfterLast('/')?.let(::sanitizeFileName)
        if (fileName == null || File(fileName).extension !in MODEL_EXTENSIONS) {
            return "Link must point to a .task or .litertlm model file."
        }
        val meta = CustomModelMeta(name = File(fileName).nameWithoutExtension, format = ChatFormat.guessFromFileName(fileName).name)
        enqueue(fileName, clean, fileName, meta.name, meta, expectedBytes = 0L)
        return null
    }

    private fun enqueue(id: String, url: String, fileName: String, name: String, meta: CustomModelMeta?, expectedBytes: Long) {
        dismissedFailures.value = dismissedFailures.value - id
        val request = OneTimeWorkRequestBuilder<ModelDownloadWorker>()
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .setInputData(
                workDataOf(
                    ModelDownloadWorker.KEY_ID to id,
                    ModelDownloadWorker.KEY_URL to url,
                    ModelDownloadWorker.KEY_FILE_NAME to fileName,
                    ModelDownloadWorker.KEY_NAME to name,
                    ModelDownloadWorker.KEY_META to meta?.let { json.encodeToString(CustomModelMeta.serializer(), it) },
                    ModelDownloadWorker.KEY_EXPECTED_BYTES to expectedBytes,
                ),
            )
            .addTag(ModelDownloadWorker.TAG)
            .addTag(ID_TAG_PREFIX + id)
            .build()
        workManager.enqueueUniqueWork(uniqueName(id), ExistingWorkPolicy.KEEP, request)
    }

    /** Stops a download and throws away the partial file. */
    fun cancel(id: String) {
        workManager.cancelUniqueWork(uniqueName(id))
        val fileName = LocalModelCatalog.byId(id)?.fileName ?: id
        scope.launch {
            delay(1500) // let the worker notice the cancellation and close the file
            File(modelsDir, fileName + ModelDownloadWorker.PART_SUFFIX).delete()
        }
    }

    fun dismissFailure(id: String) {
        dismissedFailures.value = dismissedFailures.value + id
        workManager.pruneWork()
    }

    fun delete(model: InstalledModel) {
        scope.launch {
            model.file.delete()
            File(model.file.parentFile, model.file.name + META_SUFFIX).delete()
            if (appPreferences.activeLocalModel.value == model.id) appPreferences.setActiveLocalModel(null)
            _installed.value = scan()
        }
    }

    /** Copies a model file picked with the system file picker into app storage. */
    suspend fun importFile(uri: Uri): String? = withContext(Dispatchers.IO) {
        if (_import.value != null) return@withContext "Already importing a model."
        val resolver = context.contentResolver
        var displayName: String? = null
        var size = -1L
        runCatching {
            resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { c ->
                if (c.moveToFirst()) {
                    displayName = c.getString(0)
                    if (!c.isNull(1)) size = c.getLong(1)
                }
            }
        }
        val fileName = sanitizeFileName(displayName ?: "model.task")
        if (File(fileName).extension !in MODEL_EXTENSIONS) {
            return@withContext "Pick a MediaPipe model file (.task or .litertlm)."
        }
        if (size > 0 && size + FREE_SPACE_MARGIN > modelsDir.usableSpace) {
            return@withContext "Not enough free space - this model needs ${formatBytes(size)}."
        }
        val target = File(modelsDir, fileName)
        val temp = File(modelsDir, "$fileName.importing")
        val name = File(fileName).nameWithoutExtension
        try {
            _import.value = ModelImport(name, 0L, size)
            val input = resolver.openInputStream(uri) ?: return@withContext "Couldn't open that file."
            input.use { src ->
                temp.outputStream().use { out ->
                    val buffer = ByteArray(256 * 1024)
                    var copied = 0L
                    var lastReport = 0L
                    while (true) {
                        val read = src.read(buffer)
                        if (read == -1) break
                        out.write(buffer, 0, read)
                        copied += read
                        if (copied - lastReport > 8L * 1024 * 1024) {
                            lastReport = copied
                            _import.value = ModelImport(name, copied, size)
                        }
                    }
                }
            }
            target.delete()
            if (!temp.renameTo(target)) return@withContext "Couldn't save the model."
            File(modelsDir, fileName + META_SUFFIX).writeText(
                json.encodeToString(
                    CustomModelMeta.serializer(),
                    CustomModelMeta(name = name, format = ChatFormat.guessFromFileName(fileName).name),
                ),
            )
            _installed.value = scan()
            if (appPreferences.activeLocalModel.value == null) setActive(target.name)
            null
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            "Import failed: ${t.message ?: t.javaClass.simpleName}"
        } finally {
            temp.delete()
            _import.value = null
        }
    }

    fun storageUsed(): Long = modelsDir.listFiles().orEmpty().sumOf { it.length() }

    fun freeSpace(): Long = modelsDir.usableSpace

    companion object {
        const val MODELS_DIR = "models"
        const val META_SUFFIX = ".meta.json"
        const val ID_TAG_PREFIX = "model_id:"
        val MODEL_EXTENSIONS = setOf("task", "litertlm")

        /** Room left over after a model lands, so the phone isn't pushed to zero free space. */
        const val FREE_SPACE_MARGIN = 300L * 1024 * 1024

        internal val json = Json { ignoreUnknownKeys = true }

        fun uniqueName(id: String) = "model_$id"

        internal fun sanitizeFileName(name: String): String =
            name.replace(Regex("[^A-Za-z0-9._-]"), "_").trimStart('.').ifBlank { "model.task" }.take(120)
    }
}

fun formatBytes(bytes: Long): String = when {
    bytes >= 1_000_000_000L -> String.format(java.util.Locale.US, "%.1f GB", bytes / 1_000_000_000.0)
    bytes >= 1_000_000L -> "${bytes / 1_000_000L} MB"
    bytes >= 1_000L -> "${bytes / 1_000L} KB"
    else -> "$bytes B"
}
