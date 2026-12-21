package com.crazyman28.musicapp.data.localai

import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.util.DesktopFileRef
import com.crazyman28.musicapp.util.PlatformFileRef
import java.io.File
import java.net.URI
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.job
import kotlinx.coroutines.joinAll
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json

/**
 * GGUF models for the built-in llama.cpp engine on Windows and Linux, kept in [modelsDir] (the app
 * data folder's `models`). Downloads run in this process with [ModelFileDownloader]: they resume
 * after a dropped connection or an app restart (the `.part` file stays), and [cancel] throws the
 * partial file away. Custom models (imported or from a link) get a `.meta.json` sidecar, as on Android.
 */
class DesktopLocalModelStore(
    private val modelsDir: File,
    private val appPreferences: AppPreferences,
    override val catalog: List<LocalModelSpec> = LocalModelCatalog.gguf,
    private val downloader: ModelFileDownloader = ModelFileDownloader(),
) : LocalModelStore {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    override val runtime: ModelRuntime = ModelRuntime.LLAMA_CPP
    override val freeSpaceMargin: Long = FREE_SPACE_MARGIN

    private val _installed = MutableStateFlow(scan())
    override val installed: StateFlow<List<InstalledModel>> = _installed.asStateFlow()

    override val activeModel: StateFlow<InstalledModel?> = combine(_installed, appPreferences.activeLocalModel) { models, id ->
        models.firstOrNull { it.id == id } ?: models.firstOrNull()
    }.stateIn(scope, SharingStarted.Eagerly, _installed.value.firstOrNull { it.id == appPreferences.activeLocalModel.value } ?: _installed.value.firstOrNull())

    private val _downloads = MutableStateFlow<Map<String, ModelDownload>>(emptyMap())
    override val downloads: Flow<Map<String, ModelDownload>> = _downloads.asStateFlow()

    private val _import = MutableStateFlow<ModelImport?>(null)
    override val import: StateFlow<ModelImport?> = _import.asStateFlow()

    private val jobs = mutableMapOf<String, Job>()

    override fun refresh() {
        scope.launch { _installed.value = scan() }
    }

    private fun scan(): List<InstalledModel> {
        val files = modelsDir.listFiles().orEmpty()
        val catalogModels = catalog.mapNotNull { spec ->
            val file = File(modelsDir, spec.fileName)
            if (file.isFile) InstalledModel(spec.id, spec.name, file.absolutePath, spec.format, spec.maxTokens, custom = false) else null
        }
        val catalogFiles = catalog.map { it.fileName }.toSet()
        val custom = files
            .filter { it.isFile && it.name !in catalogFiles && ModelFiles.fileProblem(it.name, runtime) == null }
            .map { file ->
                val meta = File(modelsDir, file.name + META_SUFFIX).takeIf { it.isFile }
                    ?.let { runCatching { json.decodeFromString<CustomModelMeta>(it.readText()) }.getOrNull() }
                InstalledModel(
                    id = file.name,
                    name = meta?.name ?: file.nameWithoutExtension,
                    filePath = file.absolutePath,
                    format = meta?.format?.let { f -> ChatFormat.entries.firstOrNull { it.name == f } }
                        ?: ChatFormat.guessFromFileName(file.name),
                    maxTokens = meta?.maxTokens ?: CUSTOM_MAX_TOKENS,
                    custom = true,
                )
            }
            .sortedBy { it.name.lowercase() }
        return catalogModels + custom
    }

    override fun setActive(id: String) = appPreferences.setActiveLocalModel(id)

    override fun download(spec: LocalModelSpec) = start(spec.id, spec.url, spec.fileName, meta = null, expectedBytes = spec.sizeBytes)

    override fun downloadFromUrl(url: String): String? {
        val clean = url.trim()
        val uri = runCatching { URI(clean) }.getOrNull()
        if (uri?.scheme?.lowercase() !in setOf("http", "https") || uri?.host.isNullOrBlank()) return "That doesn't look like a web link."
        val fileName = uri!!.path.orEmpty().substringAfterLast('/').takeIf { it.isNotBlank() }?.let(ModelFiles::sanitizeFileName)
            ?: return "Link must point to a .gguf model file."
        ModelFiles.fileProblem(fileName, runtime)?.let { return it }
        val meta = CustomModelMeta(File(fileName).nameWithoutExtension, ChatFormat.guessFromFileName(fileName).name, CUSTOM_MAX_TOKENS)
        start(fileName, clean, fileName, meta, expectedBytes = 0L)
        return null
    }

    /**
     * Starts (or resumes) the download of [id]. A cancelled job for the same id may still be winding
     * down - closing its connection, then deleting the `.part` file - so the new job first waits for
     * it ([cancelAndJoin]) before it reads how much of the `.part` it can resume from; and an old job
     * only cleans up after itself while it is still the current one for [id] ([isCurrent]). Without
     * both, a quick cancel-and-retry made the old job delete the `.part` under the new one, which then
     * resumed with a Range request into an empty file and installed a truncated model.
     */
    private fun start(id: String, url: String, fileName: String, meta: CustomModelMeta?, expectedBytes: Long) {
        synchronized(jobs) {
            val previous = jobs[id]
            if (previous?.isActive == true) return
            _downloads.update { it + (id to ModelDownload.Queued(id)) }
            jobs[id] = scope.launch {
                previous?.cancelAndJoin()
                val target = File(modelsDir, fileName)
                try {
                    modelsDir.mkdirs()
                    val partBytes = File(target.path + ModelFileDownloader.PART_SUFFIX).length()
                    if (expectedBytes > 0 && expectedBytes - partBytes + FREE_SPACE_MARGIN > modelsDir.usableSpace) {
                        throw ModelDownloadException("Not enough free space - this model needs ${formatBytes(expectedBytes)}.")
                    }
                    downloader.download(url, target, expectedBytes) { bytes, total ->
                        _downloads.update { it + (id to ModelDownload.Running(id, bytes, total)) }
                    }
                    meta?.let { File(modelsDir, fileName + META_SUFFIX).writeText(json.encodeToString(CustomModelMeta.serializer(), it)) }
                    // First model in: make it the one the AI screen uses. The pick is saved before the
                    // model shows up as installed, so nobody can see it active but not yet saved.
                    if (activeModel.value == null || appPreferences.activeLocalModel.value == null) appPreferences.setActiveLocalModel(id)
                    _installed.value = scan()
                    if (isCurrent(id)) _downloads.update { it - id }
                } catch (e: CancellationException) {
                    // A newer download of the same model owns the state and the .part file now.
                    if (isCurrent(id)) {
                        _downloads.update { it - id }
                        File(target.path + ModelFileDownloader.PART_SUFFIX).delete()
                    }
                    throw e
                } catch (t: Throwable) {
                    if (isCurrent(id)) _downloads.update { it + (id to ModelDownload.Failed(id, ModelFileDownloader.describe(t))) }
                }
            }
        }
    }

    /** Whether the calling coroutine is still the registered download job for [id]. */
    private suspend fun isCurrent(id: String): Boolean {
        val self = currentCoroutineContext().job
        return synchronized(jobs) { jobs[id] === self }
    }

    override fun cancel(id: String) {
        synchronized(jobs) { jobs[id] }?.cancel()
        _downloads.update { it - id }
    }

    override fun dismissFailure(id: String) {
        _downloads.update { current -> if (current[id] is ModelDownload.Failed) current - id else current }
    }

    override suspend fun delete(model: InstalledModel): Boolean = withContext(Dispatchers.IO) {
        val file = File(model.filePath)
        if (!file.delete() && file.exists()) return@withContext false
        File(model.filePath + META_SUFFIX).delete()
        if (appPreferences.activeLocalModel.value == model.id) appPreferences.setActiveLocalModel(null)
        _installed.value = scan()
        true
    }

    override suspend fun importFile(file: PlatformFileRef): String? = withContext(Dispatchers.IO) {
        val source = (file as DesktopFileRef).file
        if (_import.value != null) return@withContext "Already importing a model."
        ModelFiles.fileProblem(source.name, runtime)?.let { return@withContext it }
        val size = source.length()
        if (size + FREE_SPACE_MARGIN > modelsDir.apply { mkdirs() }.usableSpace) {
            return@withContext "Not enough free space - this model needs ${formatBytes(size)}."
        }
        val fileName = ModelFiles.sanitizeFileName(source.name)
        val name = File(fileName).nameWithoutExtension
        val target = File(modelsDir, fileName)
        val temp = File(modelsDir, "$fileName.importing")
        try {
            _import.value = ModelImport(name, 0L, size)
            source.inputStream().use { input ->
                temp.outputStream().use { out ->
                    val buffer = ByteArray(1024 * 1024)
                    var copied = 0L
                    while (true) {
                        val read = input.read(buffer)
                        if (read == -1) break
                        out.write(buffer, 0, read)
                        copied += read
                        _import.value = ModelImport(name, copied, size)
                    }
                }
            }
            target.delete()
            if (!temp.renameTo(target)) return@withContext "Couldn't save the model."
            File(modelsDir, fileName + META_SUFFIX).writeText(
                json.encodeToString(CustomModelMeta.serializer(), CustomModelMeta(name, ChatFormat.guessFromFileName(fileName).name, CUSTOM_MAX_TOKENS)),
            )
            _installed.value = scan()
            setActive(target.name)
            null
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            "Import failed: ${t.message ?: t.javaClass.simpleName}"
        } finally {
            temp.delete()
            _import.value = null
        }
    }

    override fun storageUsed(): Long = modelsDir.listFiles().orEmpty().sumOf { it.length() }

    override fun freeSpace(): Long = modelsDir.apply { mkdirs() }.usableSpace

    override fun sizeOf(model: InstalledModel): Long = File(model.filePath).length()

    /** Waits for every download started so far to finish or stop (tests, and a clean shutdown). */
    suspend fun awaitIdle() {
        synchronized(jobs) { jobs.values.toList() }.joinAll()
    }

    companion object {
        const val META_SUFFIX = ".meta.json"

        /** Context for imported GGUF models: enough for the prompts, small enough for any computer's RAM. */
        const val CUSTOM_MAX_TOKENS = 4096

        /** Room left over after a model lands, so the disk isn't pushed to zero free space. */
        const val FREE_SPACE_MARGIN = 500L * 1024 * 1024

        private val json = Json { ignoreUnknownKeys = true }
    }
}
