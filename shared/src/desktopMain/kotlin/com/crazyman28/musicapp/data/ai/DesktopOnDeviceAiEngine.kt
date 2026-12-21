package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LlamaBackend
import com.crazyman28.musicapp.data.localai.LlamaSession
import com.crazyman28.musicapp.data.localai.LocalLlmException
import com.crazyman28.musicapp.util.OsFamily
import java.io.File
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.job
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

/**
 * Runs GGUF models on Windows and Linux with llama.cpp ([backend]). The model is loaded on the
 * first question (a few seconds), kept warm for [idleUnloadMs] so follow-ups are quick, then freed
 * so its RAM isn't held while music plays. Generation runs on a background thread, one at a time,
 * and stops promptly when the asking coroutine is cancelled (the user left or asked again).
 */
class DesktopOnDeviceAiEngine(
    override val activeModel: StateFlow<InstalledModel?>,
    private val backend: LlamaBackend,
    private val idleUnloadMs: Long = IDLE_UNLOAD_MS,
    private val os: OsFamily = OsFamily.of(),
) : OnDeviceAiEngine, AutoCloseable {
    private val mutex = Mutex()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private var session: LlamaSession? = null
    private var loadedPath: String? = null
    private var idleJob: Job? = null

    override suspend fun generate(model: InstalledModel, system: String, user: String): String = withContext(Dispatchers.IO) {
        mutex.withLock {
            idleJob?.cancel()
            try {
                val llm = load(model)
                val job = currentCoroutineContext().job
                val answer = StringBuilder()
                llm.generate(
                    prompt = model.format.format(system, user),
                    maxTokens = answerTokens(model),
                    temperature = TEMPERATURE,
                    stop = model.format.stopStrings,
                    isCancelled = { !job.isActive },
                    onToken = { answer.append(it) },
                )
                currentCoroutineContext().ensureActive()
                answer.toString().trim()
            } catch (e: CancellationException) {
                throw e
            } catch (e: LocalLlmException) {
                throw e
            } catch (t: Throwable) {
                unloadLocked()
                throw LocalLlmException(describeGenerationFailure(model, t))
            } finally {
                scheduleUnload()
            }
        }
    }

    private fun load(model: InstalledModel): LlamaSession {
        session?.takeIf { loadedPath == model.filePath }?.let { return it }
        unloadLocked()
        if (!File(model.filePath).isFile) {
            throw LocalLlmException("${model.name} isn't downloaded any more. Download it again in On-device models.")
        }
        return try {
            backend.load(model.filePath, model.maxTokens).also {
                session = it
                loadedPath = model.filePath
            }
        } catch (t: Throwable) {
            throw LocalLlmException(describeLoadFailure(model, t))
        }
    }

    private fun describeLoadFailure(model: InstalledModel, t: Throwable): String = when (t) {
        is UnsatisfiedLinkError, is NoClassDefFoundError -> when (os) {
            OsFamily.WINDOWS ->
                "The on-device AI engine couldn't start on this PC. Install the Microsoft Visual C++ " +
                    "Redistributable (x64) from https://aka.ms/vs/17/release/vc_redist.x64.exe, then try again."
            else ->
                "The on-device AI engine couldn't start: ${t.message ?: "native library missing"}. " +
                    "It needs the libgomp1 package (sudo apt install libgomp1, or dnf install libgomp)."
        }
        is OutOfMemoryError -> "Not enough free memory to load ${model.name}. Close some apps or pick a smaller model."
        else -> "Couldn't load ${model.name}. The file may be damaged or not a GGUF model - try deleting and downloading it again."
    }

    private fun describeGenerationFailure(model: InstalledModel, t: Throwable): String = when (t) {
        is OutOfMemoryError -> "Your computer ran out of memory running ${model.name}. Try a smaller model."
        else -> "On-device model error: ${t.message ?: t.javaClass.simpleName}"
    }

    /** Leaves the prompt (system + request, a few hundred tokens) room inside the context. */
    private fun answerTokens(model: InstalledModel): Int = (model.maxTokens / 2).coerceIn(256, MAX_ANSWER_TOKENS)

    /** Frees the model now (it was deleted or another one was picked). */
    fun unload() {
        scope.launch { mutex.withLock { unloadLocked() } }
    }

    private fun unloadLocked() {
        runCatching { session?.close() }
        session = null
        loadedPath = null
    }

    private fun scheduleUnload() {
        idleJob?.cancel()
        idleJob = scope.launch {
            delay(idleUnloadMs)
            mutex.withLock { unloadLocked() }
        }
    }

    /** Frees the model and stops the idle timer; call when the app closes. */
    override fun close() {
        runBlocking { mutex.withLock { unloadLocked() } }
        scope.cancel()
    }

    private companion object {
        const val TEMPERATURE = 0.7f
        const val MAX_ANSWER_TOKENS = 1024
        const val IDLE_UNLOAD_MS = 120_000L
    }
}
