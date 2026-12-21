package com.crazyman28.musicapp.desktop

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.ImageComposeScene
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.Density
import com.crazyman28.musicapp.data.ai.OnDeviceAiEngine
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalModelCatalog
import com.crazyman28.musicapp.data.localai.LocalModelSpec
import com.crazyman28.musicapp.data.localai.LocalModelStore
import com.crazyman28.musicapp.data.localai.ModelDownload
import com.crazyman28.musicapp.data.localai.ModelImport
import com.crazyman28.musicapp.data.localai.ModelRuntime
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.ui.models.ModelsScreen
import com.crazyman28.musicapp.ui.models.ModelsViewModel
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.util.PlatformFileRef
import java.io.File
import kotlin.test.Test
import kotlin.test.assertTrue
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.jetbrains.skia.EncodedImageFormat

private class RenderStore(
    installedModels: List<InstalledModel> = emptyList(),
    downloadStates: Map<String, ModelDownload> = emptyMap(),
) : LocalModelStore {
    override val runtime = ModelRuntime.LLAMA_CPP
    override val catalog: List<LocalModelSpec> = LocalModelCatalog.gguf
    override val installed = MutableStateFlow(installedModels)
    override val activeModel = MutableStateFlow(installedModels.firstOrNull())
    override val downloads = MutableStateFlow(downloadStates)
    override val import = MutableStateFlow<ModelImport?>(null)
    override val freeSpaceMargin = 0L
    override fun refresh() {}
    override fun setActive(id: String) {}
    override fun download(spec: LocalModelSpec) {}
    override fun downloadFromUrl(url: String): String? = null
    override fun cancel(id: String) {}
    override fun dismissFailure(id: String) {}
    override suspend fun delete(model: InstalledModel): Boolean = true
    override suspend fun importFile(file: PlatformFileRef): String? = null
    override fun storageUsed(): Long = 491_400_032
    override fun freeSpace(): Long = 120_000_000_000
    override fun sizeOf(model: InstalledModel): Long = 491_400_032
}

private class RenderPrefs : KeyValueStore {
    private val values = HashMap<String, Any?>()
    override fun getString(key: String, default: String?) = values[key] as String? ?: default
    override fun putString(key: String, value: String?) { values[key] = value }
    override fun getBoolean(key: String, default: Boolean) = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long) = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}

/**
 * Renders the shared Models screen with the computer (GGUF) catalog in each download state, so a
 * screen that crashes while composing on desktop fails here. With `MODELS_RENDER_OUT=<dir>` it
 * writes PNGs to look at.
 */
@OptIn(ExperimentalComposeUiApi::class)
class ModelsScreenRenderTest {
    private val outDir: File? = System.getenv("MODELS_RENDER_OUT")?.let(::File)?.also { it.mkdirs() }

    private fun render(name: String, store: RenderStore, engine: AiEngine = AiEngine.CLOUD) {
        val prefs = AppPreferences(RenderPrefs()).apply { setAiEngine(engine) }
        val ai = object : OnDeviceAiEngine {
            override val activeModel: StateFlow<InstalledModel?> = store.activeModel
            override suspend fun generate(model: InstalledModel, system: String, user: String) = ""
        }
        val content: @Composable () -> Unit = {
            ModelsScreen(onBack = {}, viewModel = ModelsViewModel(store, prefs, ai, deviceRamGb = 8))
        }
        val scene = ImageComposeScene(width = 480, height = 1500, density = Density(1f)) {
            MusicAppTheme(accent = AccentOption.fromName(null)) {
                Box(Modifier.fillMaxSize().background(MusicTheme.colors.background)) { content() }
            }
        }
        try {
            val image = scene.render()
            outDir?.let { File(it, "$name.png").writeBytes(image.encodeToData(EncodedImageFormat.PNG)!!.bytes) }
            assertTrue(image.width == 480)
        } finally {
            scene.close()
        }
    }

    @Test
    fun nothingDownloadedYet() = render("models-empty", RenderStore())

    @Test
    fun downloadingAndAFailedDownload() = render(
        "models-downloading",
        RenderStore(
            downloadStates = mapOf(
                "qwen2.5-0.5b-gguf" to ModelDownload.Running("qwen2.5-0.5b-gguf", 180_000_000, 491_400_032),
                "phi-4-mini-gguf" to ModelDownload.Failed("phi-4-mini-gguf", "No internet connection (couldn't reach huggingface.co). Connect and try again."),
            ),
        ),
    )

    @Test
    fun aModelInUse() {
        val spec = LocalModelCatalog.gguf.first()
        val model = InstalledModel(spec.id, spec.name, "/models/${spec.fileName}", spec.format, spec.maxTokens, custom = false)
        render("models-in-use", RenderStore(installedModels = listOf(model)), engine = AiEngine.ON_DEVICE)
    }
}
