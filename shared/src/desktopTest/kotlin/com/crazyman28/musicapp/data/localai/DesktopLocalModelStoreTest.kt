package com.crazyman28.musicapp.data.localai

import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.InMemoryKeyValueStore
import com.crazyman28.musicapp.util.DesktopFileRef
import com.sun.net.httpserver.HttpServer
import java.io.File
import java.net.InetSocketAddress
import java.nio.file.Files
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout

class DesktopLocalModelStoreTest {
    private val body = ByteArray(1_500_000) { (it % 17).toByte() }
    private val dir: File = Files.createTempDirectory("models").toFile()
    private val prefs = AppPreferences(InMemoryKeyValueStore())
    private var stall: CountDownLatch? = null

    private val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0).apply {
        createContext("/") { ex ->
            if (ex.requestURI.path.endsWith("missing.gguf")) {
                ex.sendResponseHeaders(404, -1); ex.close(); return@createContext
            }
            ex.sendResponseHeaders(200, body.size.toLong())
            ex.responseBody.use { out ->
                out.write(body, 0, 500_000)
                stall?.await(10, TimeUnit.SECONDS)
                out.write(body, 500_000, body.size - 500_000)
            }
        }
        start()
    }
    private val base = "http://127.0.0.1:${server.address.port}"
    private val tiny = spec("tiny", "tiny.gguf", "$base/tiny.gguf")
    private val missing = spec("missing", "missing.gguf", "$base/missing.gguf")
    private val store = DesktopLocalModelStore(dir, prefs, catalog = listOf(tiny, missing))

    private fun spec(id: String, file: String, url: String) = LocalModelSpec(
        id = id, name = "Model $id", tagline = "", sizeBytes = body.size.toLong(), minRamGb = 1,
        url = url, fileName = file, format = ChatFormat.CHATML, license = "MIT", maxTokens = 2048,
    )

    @AfterTest
    fun tearDown() {
        stall?.countDown()
        server.stop(0)
        dir.deleteRecursively()
    }

    private fun <T> waitFor(block: suspend () -> T): T = runBlocking { withTimeout(10_000) { block() } }

    @Test
    fun findsCatalogAndImportedGgufFilesButNotPartialOrPhoneFiles() {
        File(dir, "tiny.gguf").writeBytes(body)
        File(dir, "my-llama.gguf").writeBytes(ByteArray(10))
        File(dir, "half.gguf.part").writeBytes(ByteArray(10))
        File(dir, "phone.task").writeBytes(ByteArray(10))
        store.refresh()
        val models = waitFor { store.installed.first { it.isNotEmpty() } }
        assertEquals(listOf("tiny", "my-llama.gguf"), models.map { it.id })
        assertEquals(listOf(false, true), models.map { it.custom })
        assertEquals("Model tiny", models.first().name)
    }

    @Test
    fun aDownloadInstallsTheModelAndMakesTheFirstOneActive() {
        store.download(tiny)
        val active = waitFor { store.activeModel.first { it != null } }!!
        assertEquals("tiny", active.id)
        assertEquals(body.size.toLong(), File(active.filePath).length())
        assertEquals("tiny", prefs.activeLocalModel.value)
        assertEquals(emptyMap(), waitFor { store.downloads.first { it.isEmpty() } })
    }

    @Test
    fun downloadProgressIsReported() {
        stall = CountDownLatch(1)
        store.download(tiny)
        val running = waitFor { store.downloads.first { it["tiny"] is ModelDownload.Running }["tiny"] }
        assertIs<ModelDownload.Running>(running)
        assertTrue(running.bytes > 0)
        assertEquals(body.size.toLong(), running.total)
        stall!!.countDown()
        waitFor { store.installed.first { it.isNotEmpty() } }
    }

    @Test
    fun aFailedDownloadShowsWhyUntilDismissed() {
        store.download(missing)
        val failed = waitFor { store.downloads.first { it["missing"] is ModelDownload.Failed }["missing"] }
        assertEquals("Model file not found (HTTP 404).", assertIs<ModelDownload.Failed>(failed).message)
        store.dismissFailure("missing")
        assertEquals(emptyMap(), waitFor { store.downloads.first() })
    }

    @Test
    fun cancellingADownloadThrowsThePartialFileAway() {
        stall = CountDownLatch(1)
        store.download(tiny)
        waitFor { store.downloads.first { it["tiny"] is ModelDownload.Running } }
        store.cancel("tiny")
        assertEquals(emptyMap(), waitFor { store.downloads.first { it.isEmpty() } })
        stall!!.countDown()
        waitFor { store.awaitIdle() }
        assertFalse(File(dir, "tiny.gguf.part").exists())
        assertFalse(File(dir, "tiny.gguf").exists())
        assertNull(store.activeModel.value)
    }

    @Test
    fun deletingTheActiveModelClearsThePick() {
        File(dir, "tiny.gguf").writeBytes(body)
        store.refresh()
        val model = waitFor { store.installed.first { it.isNotEmpty() } }.single()
        store.setActive(model.id)
        runBlocking { store.delete(model) }
        waitFor { store.installed.first { it.isEmpty() } }
        assertFalse(File(dir, "tiny.gguf").exists())
        assertNull(prefs.activeLocalModel.value)
    }

    @Test
    fun aModelFileThatCantBeDeletedIsReported() {
        // A file Windows won't let go of (llama.cpp or an antivirus has it open) behaves like this.
        val stuck = File(dir, "stuck.gguf").apply { mkdirs(); File(this, "inside").writeText("x") }
        val model = InstalledModel("stuck.gguf", "stuck", stuck.absolutePath, ChatFormat.CHATML, 2048, custom = true)
        assertFalse(runBlocking { store.delete(model) })
        assertTrue(stuck.exists())
    }

    @Test
    fun deletingAModelReportsSuccessOnceTheFileIsGone() {
        File(dir, "tiny.gguf").writeBytes(body)
        store.refresh()
        val model = waitFor { store.installed.first { it.isNotEmpty() } }.single()
        assertTrue(runBlocking { store.delete(model) })
        assertFalse(File(dir, "tiny.gguf").exists(), "gone by the time delete() returns")
        assertTrue(store.installed.value.isEmpty())
    }

    @Test
    fun cancellingAndRestartingRightAwayNeverCorruptsThePartialFile() {
        val downloader = object : ModelFileDownloader() {
            var calls = 0
            override suspend fun download(url: String, target: File, expectedBytes: Long, onProgress: suspend (Long, Long) -> Unit) {
                val part = File(target.path + PART_SUFFIX)
                if (++calls == 1) {
                    part.writeBytes(body.copyOfRange(0, 100))
                    onProgress(100, body.size.toLong())
                    // Closing the socket after a cancel takes a moment before the job really ends.
                    try { awaitCancellation() } finally { withContext(NonCancellable) { delay(300) } }
                } else {
                    val resumeFrom = part.length().toInt() // what a Range request would ask for
                    delay(600)
                    part.appendBytes(body.copyOfRange(resumeFrom, body.size))
                    check(part.renameTo(target))
                }
            }
        }
        val store = DesktopLocalModelStore(dir, prefs, catalog = listOf(tiny), downloader = downloader)
        store.download(tiny)
        waitFor { store.downloads.first { it["tiny"] is ModelDownload.Running } }
        store.cancel("tiny")
        store.download(tiny) // the user changed their mind straight away
        waitFor { store.installed.first { it.isNotEmpty() } }
        waitFor { store.awaitIdle() }
        assertContentEquals(body, File(dir, "tiny.gguf").readBytes())
    }

    @Test
    fun importingAGgufFileCopiesItInAndUsesIt() {
        val picked = File(Files.createTempDirectory("picked").toFile(), "Llama 3.2 3B.gguf").apply { writeBytes(ByteArray(2048)) }
        val error = runBlocking { store.importFile(DesktopFileRef(picked)) }
        assertNull(error)
        val model = store.installed.value.single()
        assertEquals("Llama_3.2_3B", model.name)
        assertTrue(model.custom)
        assertEquals(model.id, prefs.activeLocalModel.value)
        assertTrue(picked.exists(), "the user's own file is left where it was")
    }

    @Test
    fun importingAPhoneModelExplainsWhatToPickInstead() {
        val picked = File(Files.createTempDirectory("picked").toFile(), "Qwen.task").apply { writeBytes(ByteArray(10)) }
        val error = runBlocking { store.importFile(DesktopFileRef(picked)) }
        assertEquals(ModelFiles.fileProblem("Qwen.task", ModelRuntime.LLAMA_CPP), error)
        assertTrue(store.installed.value.isEmpty())
    }

    @Test
    fun downloadLinksAreChecked() {
        assertEquals("That doesn't look like a web link.", store.downloadFromUrl("not a link"))
        assertEquals(ModelFiles.fileProblem("model.task", ModelRuntime.LLAMA_CPP), store.downloadFromUrl("$base/model.task"))
        assertNull(store.downloadFromUrl("$base/files/custom-model.gguf?download=true"))
        val model = waitFor { store.installed.first { it.isNotEmpty() } }.single()
        assertEquals("custom-model.gguf", model.id)
        assertTrue(model.custom)
    }

    @Test
    fun aPhoneModelPickDoesNotCountAsAnActiveModel() {
        File(dir, "tiny.gguf").writeBytes(body)
        prefs.setActiveLocalModel("qwen2.5-1.5b") // a phone catalog id
        store.refresh()
        assertEquals("tiny", waitFor { store.activeModel.first { it != null } }!!.id, "falls back to an installed computer model")
    }
}
