package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.ChatFormat
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LlamaBackend
import com.crazyman28.musicapp.data.localai.LlamaSession
import com.crazyman28.musicapp.data.localai.LocalLlmException
import com.crazyman28.musicapp.util.OsFamily
import java.io.File
import java.nio.file.Files
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout

class DesktopOnDeviceAiEngineTest {
    private val dir: File = Files.createTempDirectory("engine").toFile()
    private val qwen = model("qwen", ChatFormat.CHATML)
    private val phi = model("phi", ChatFormat.PHI)
    private val active = MutableStateFlow<InstalledModel?>(qwen)
    private val backend = FakeBackend()

    private fun model(id: String, format: ChatFormat) = InstalledModel(
        id, "Model $id", File(dir, "$id.gguf").apply { writeText("gguf") }.absolutePath, format, 2048, custom = false,
    )

    private fun engine(idleUnloadMs: Long = 60_000, os: OsFamily = OsFamily.LINUX) =
        DesktopOnDeviceAiEngine(active, backend, idleUnloadMs = idleUnloadMs, os = os)

    @AfterTest
    fun tearDown() {
        dir.deleteRecursively()
    }

    @Test
    fun theActiveModelComesFromTheStore() {
        assertEquals(qwen, engine().activeModel.value)
    }

    @Test
    fun nothingIsLoadedUntilTheFirstQuestion() = runBlocking {
        val engine = engine()
        assertEquals(0, backend.loads.size)
        val answer = engine.generate(qwen, "sys", "hi")
        assertEquals("{\"title\":\"x\"}", answer)
        assertEquals(listOf(qwen.filePath to 2048), backend.loads)
    }

    @Test
    fun thePromptUsesTheModelsChatFormatAndStopsAtItsEndOfTurn() = runBlocking {
        engine().generate(phi, "sys", "hi")
        val call = backend.calls.single()
        assertEquals(ChatFormat.PHI.format("sys", "hi"), call.prompt)
        assertEquals(ChatFormat.PHI.stopStrings, call.stop)
        assertTrue(call.maxTokens in 256..2048)
    }

    @Test
    fun theLoadedModelIsReusedForTheNextQuestion() = runBlocking {
        val engine = engine()
        engine.generate(qwen, "s", "a")
        engine.generate(qwen, "s", "b")
        assertEquals(1, backend.loads.size)
    }

    @Test
    fun switchingModelsFreesTheOldOne() = runBlocking {
        val engine = engine()
        engine.generate(qwen, "s", "a")
        engine.generate(phi, "s", "b")
        assertEquals(listOf(qwen.filePath, phi.filePath), backend.loads.map { it.first })
        assertEquals(1, backend.closed.get())
    }

    @Test
    fun anIdleModelIsFreedAfterAWhile() = runBlocking {
        val engine = engine(idleUnloadMs = 50)
        engine.generate(qwen, "s", "a")
        withTimeout(5_000) { while (backend.closed.get() == 0) delay(10) }
        engine.generate(qwen, "s", "b")
        assertEquals(2, backend.loads.size, "loaded again on demand")
    }

    @Test
    fun closingTheEngineFreesTheModel() = runBlocking {
        val engine = engine()
        engine.generate(qwen, "s", "a")
        engine.close()
        assertEquals(1, backend.closed.get())
    }

    @Test
    fun aDeletedModelFileSaysSo() = runBlocking {
        File(qwen.filePath).delete()
        val e = assertFailsWith<LocalLlmException> { engine().generate(qwen, "s", "a") }
        assertEquals("Model qwen isn't downloaded any more. Download it again in On-device models.", e.message)
    }

    @Test
    fun aMissingNativeRuntimeOnWindowsPointsAtTheVisualCppRedistributable() = runBlocking {
        backend.loadError = UnsatisfiedLinkError("jllama.dll: Can't find dependent libraries")
        val e = assertFailsWith<LocalLlmException> { engine(os = OsFamily.WINDOWS).generate(qwen, "s", "a") }
        assertTrue("Visual C++" in e.message.orEmpty() && "aka.ms/vs/17/release/vc_redist.x64.exe" in e.message.orEmpty(), e.message)
    }

    @Test
    fun aMissingNativeRuntimeOnLinuxNamesTheLibrary() = runBlocking {
        backend.loadError = UnsatisfiedLinkError("libgomp.so.1: cannot open shared object file")
        val e = assertFailsWith<LocalLlmException> { engine(os = OsFamily.LINUX).generate(qwen, "s", "a") }
        assertTrue("libgomp" in e.message.orEmpty(), e.message)
    }

    @Test
    fun aFileTheEngineCantReadIsCalledDamaged() = runBlocking {
        backend.loadError = IllegalStateException("could not load model from given file path")
        val e = assertFailsWith<LocalLlmException> { engine().generate(qwen, "s", "a") }
        assertTrue("Couldn't load Model qwen" in e.message.orEmpty() && "GGUF" in e.message.orEmpty(), e.message)
    }

    @Test
    fun runningOutOfMemorySuggestsASmallerModel() = runBlocking {
        backend.generateError = OutOfMemoryError("Java heap space")
        val e = assertFailsWith<LocalLlmException> { engine().generate(qwen, "s", "a") }
        assertTrue("memory" in e.message.orEmpty() && "smaller model" in e.message.orEmpty(), e.message)
    }

    @Test
    fun cancellingTheQuestionStopsGeneratingAndTheModelStaysUsable() = runBlocking {
        val engine = engine()
        backend.block = CountDownLatch(1)
        val job = async(Dispatchers.Default) { engine.generate(qwen, "s", "long answer") }
        withContext(Dispatchers.IO) { assertTrue(backend.started.await(5, TimeUnit.SECONDS)) }
        job.cancel()
        assertFailsWith<CancellationException> { job.await() }
        assertTrue(backend.sawCancel, "the native loop was told to stop")
        backend.block = null
        assertEquals("{\"title\":\"x\"}", engine.generate(qwen, "s", "next"))
        assertEquals(1, backend.loads.size)
    }

    @Test
    fun closingDuringAnAnswerDoesNotFreezeTheQuitAndStillFreesTheModel() = runBlocking {
        val engine = engine()
        backend.block = CountDownLatch(1)
        val answer = async(Dispatchers.Default) { runCatching { engine.generate(qwen, "s", "long answer") } }
        withContext(Dispatchers.IO) { assertTrue(backend.started.await(5, TimeUnit.SECONDS)) }
        // close() runs on the Swing EDT when the user quits; it must come back quickly.
        val closer = Thread { engine.close() }.apply { start() }
        closer.join(1_000)
        val returned = !closer.isAlive
        answer.cancel() // let a stuck close() finish so the test can end
        closer.join(5_000)
        assertTrue(returned, "close() was still blocked on the running generation after 1 s")
        assertTrue(backend.sawCancel, "the native loop was told to stop")
        withTimeout(5_000) { while (backend.closed.get() == 0) delay(10) }
    }

    @Test
    fun releasingTheLoadedModelsFileFreesItBeforeReturning() = runBlocking {
        val engine = engine()
        engine.generate(qwen, "s", "a")
        engine.release(phi.filePath)
        assertEquals(0, backend.closed.get(), "another model's file leaves the loaded one alone")
        engine.release(qwen.filePath)
        assertEquals(1, backend.closed.get(), "freed by the time release() returns, so the file can be deleted")
    }

    private class Call(val prompt: String, val maxTokens: Int, val stop: List<String>)

    private class FakeBackend : LlamaBackend {
        val loads = CopyOnWriteArrayList<Pair<String, Int>>()
        val calls = CopyOnWriteArrayList<Call>()
        val closed = java.util.concurrent.atomic.AtomicInteger()
        var loadError: Throwable? = null
        var generateError: Throwable? = null
        @Volatile var block: CountDownLatch? = null
        val started = CountDownLatch(1)
        @Volatile var sawCancel = false

        override fun load(path: String, contextTokens: Int): LlamaSession {
            loadError?.let { throw it }
            loads += path to contextTokens
            return object : LlamaSession {
                override fun generate(
                    prompt: String,
                    maxTokens: Int,
                    temperature: Float,
                    stop: List<String>,
                    isCancelled: () -> Boolean,
                    onToken: (String) -> Unit,
                ) {
                    generateError?.let { throw it }
                    calls += Call(prompt, maxTokens, stop)
                    block?.let {
                        started.countDown()
                        while (!isCancelled()) Thread.sleep(5)
                        sawCancel = true
                        return
                    }
                    listOf("{\"title\"", ":\"x\"}").forEach(onToken)
                }

                override fun close() {
                    closed.incrementAndGet()
                }
            }
        }
    }
}
