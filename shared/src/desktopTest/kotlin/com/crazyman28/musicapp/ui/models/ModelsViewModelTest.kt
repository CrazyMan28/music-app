package com.crazyman28.musicapp.ui.models

import com.crazyman28.musicapp.data.ai.OnDeviceAiEngine
import com.crazyman28.musicapp.data.localai.ChatFormat
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalModelCatalog
import com.crazyman28.musicapp.data.localai.LocalModelSpec
import com.crazyman28.musicapp.data.localai.LocalModelStore
import com.crazyman28.musicapp.data.localai.ModelDownload
import com.crazyman28.musicapp.data.localai.ModelImport
import com.crazyman28.musicapp.data.localai.ModelRuntime
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.sync.MemoryKeyValueStore
import com.crazyman28.musicapp.util.DesktopFileRef
import com.crazyman28.musicapp.util.PlatformFileRef
import java.io.File
import kotlin.test.AfterTest
import kotlin.test.BeforeTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout

internal class FakeModelStore(
    override val catalog: List<LocalModelSpec> = LocalModelCatalog.gguf,
    var free: Long = 100_000_000_000L,
) : LocalModelStore {
    override val runtime = ModelRuntime.LLAMA_CPP
    override val installed = MutableStateFlow<List<InstalledModel>>(emptyList())
    override val activeModel = MutableStateFlow<InstalledModel?>(null)
    override val downloads = MutableStateFlow<Map<String, ModelDownload>>(emptyMap())
    override val import = MutableStateFlow<ModelImport?>(null)
    override val freeSpaceMargin = 500L * 1024 * 1024
    val downloaded = mutableListOf<String>()
    val deleted = mutableListOf<String>()
    var deleteSucceeds = true
    val events = mutableListOf<String>()
    var picked: String? = null
    var importResult: String? = null
    var linkResult: String? = null

    override fun refresh() {}
    override fun setActive(id: String) { picked = id }
    override fun download(spec: LocalModelSpec) { downloaded += spec.id }
    override fun downloadFromUrl(url: String): String? = linkResult
    override fun cancel(id: String) {}
    override fun dismissFailure(id: String) {}
    override suspend fun delete(model: InstalledModel): Boolean {
        deleted += model.id
        events += "delete:${model.id}"
        return deleteSucceeds
    }
    override suspend fun importFile(file: PlatformFileRef): String? = importResult
    override fun storageUsed(): Long = 0
    override fun freeSpace(): Long = free
    override fun sizeOf(model: InstalledModel): Long = 0
}

@OptIn(ExperimentalCoroutinesApi::class)
class ModelsViewModelTest {
    private val store = FakeModelStore()
    private val prefs = AppPreferences(MemoryKeyValueStore())
    private var unloads = 0
    private val engine = object : OnDeviceAiEngine {
        override val activeModel: StateFlow<InstalledModel?> = store.activeModel
        override suspend fun generate(model: InstalledModel, system: String, user: String) = ""
        override fun unload() { unloads++ }
        override suspend fun release(filePath: String) {
            // Freeing a model llama.cpp has memory-mapped takes a moment; delete must wait for it.
            withContext(Dispatchers.Default) { delay(50) } // real time: Main is a test dispatcher here
            store.events += "released:$filePath"
        }
    }
    private val qwen = InstalledModel("qwen2.5-0.5b-gguf", "Qwen 2.5 · 0.5B", "/m/q.gguf", ChatFormat.CHATML, 4096, custom = false)

    @BeforeTest
    fun setUp() = Dispatchers.setMain(UnconfinedTestDispatcher())

    @AfterTest
    fun tearDown() = Dispatchers.resetMain()

    private fun viewModel() = ModelsViewModel(store, prefs, engine, deviceRamGb = 16)

    private fun ModelsViewModel.nextMessage(): String = runBlocking { withTimeout(5_000) { messages.first() } }

    @Test
    fun theCatalogIsThePlatformsOwn() {
        assertEquals(LocalModelCatalog.gguf, viewModel().catalog)
        assertEquals(ModelRuntime.LLAMA_CPP, viewModel().runtime)
    }

    @Test
    fun aModelThatWontFitOnTheDiskIsNotDownloaded() {
        store.free = 1_000_000
        val vm = viewModel()
        vm.download(LocalModelCatalog.gguf.first())
        assertEquals("Not enough free space for Qwen 2.5 · 0.5B - it needs 491 MB.", vm.nextMessage())
        assertTrue(store.downloaded.isEmpty())
    }

    @Test
    fun aModelThatFitsIsDownloaded() {
        viewModel().download(LocalModelCatalog.gguf.first())
        assertEquals(listOf("qwen2.5-0.5b-gguf"), store.downloaded)
    }

    @Test
    fun usingAModelSwitchesTheAiToOnDevice() {
        val vm = viewModel()
        vm.use(qwen)
        assertEquals("qwen2.5-0.5b-gguf", store.picked)
        assertEquals(AiEngine.ON_DEVICE, prefs.aiEngine.value)
        assertEquals("AI now uses Qwen 2.5 · 0.5B", vm.nextMessage())
    }

    @Test
    fun deletingTheActiveModelFreesItFirst() {
        store.activeModel.value = qwen
        val vm = viewModel()
        vm.delete(qwen)
        assertEquals("Deleted Qwen 2.5 · 0.5B", vm.nextMessage())
        assertEquals(listOf("released:/m/q.gguf", "delete:${qwen.id}"), store.events, "the file is only deleted once the engine let go of it")
    }

    @Test
    fun deletingAModelTheEngineMayStillHoldAfterASwitchFreesItToo() {
        store.activeModel.value = qwen.copy(id = "other", filePath = "/m/other.gguf")
        val vm = viewModel()
        vm.delete(qwen)
        assertEquals("Deleted Qwen 2.5 · 0.5B", vm.nextMessage())
        assertEquals(listOf("released:/m/q.gguf", "delete:${qwen.id}"), store.events)
    }

    @Test
    fun aModelThatCouldNotBeDeletedSaysSo() {
        store.deleteSucceeds = false
        val vm = viewModel()
        vm.delete(qwen)
        assertEquals("Couldn't delete Qwen 2.5 · 0.5B. Close any app that is using the file and try again.", vm.nextMessage())
    }

    @Test
    fun importAndLinkProblemsAreShown() {
        val vm = viewModel()
        store.importResult = "That's a MediaPipe model for phones."
        vm.importFile(DesktopFileRef(File("x.task")))
        assertEquals("That's a MediaPipe model for phones.", vm.nextMessage())
        store.importResult = null
        vm.importFile(DesktopFileRef(File("x.gguf")))
        assertEquals("Model imported", vm.nextMessage())
        store.linkResult = "That doesn't look like a web link."
        vm.downloadFromUrl("nope")
        assertEquals("That doesn't look like a web link.", vm.nextMessage())
    }
}
