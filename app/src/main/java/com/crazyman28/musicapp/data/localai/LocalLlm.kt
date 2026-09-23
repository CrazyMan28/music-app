package com.crazyman28.musicapp.data.localai

import android.content.Context
import android.util.Log
import com.google.mediapipe.tasks.genai.llminference.LlmInference
import com.google.mediapipe.tasks.genai.llminference.LlmInferenceSession
import com.google.mediapipe.tasks.genai.llminference.PromptTemplates
import dagger.hilt.android.qualifiers.ApplicationContext
import java.io.File
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

/**
 * Runs a downloaded model on the phone with MediaPipe's LLM Inference API. The engine is loaded
 * lazily on first use, kept warm for a couple of minutes (loading takes a few seconds), then freed
 * so a gigabyte of weights doesn't sit in memory while music plays.
 */
@Singleton
class LocalLlm @Inject constructor(
    @ApplicationContext private val context: Context,
) {
    private val mutex = Mutex()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private var engine: LlmInference? = null
    private var loadedPath: String? = null
    private var idleJob: Job? = null

    /** Generates one reply. Throws [LocalLlmException] with a user-facing message on failure. */
    suspend fun generate(model: InstalledModel, system: String, user: String): String = withContext(Dispatchers.Default) {
        mutex.withLock {
            idleJob?.cancel()
            try {
                val llm = load(model)
                val options = LlmInferenceSession.LlmInferenceSessionOptions.builder()
                    .setTemperature(TEMPERATURE)
                    .setTopK(TOP_K)
                    // We wrap turns ourselves (see ChatFormat), so keep MediaPipe from adding its own.
                    .setPromptTemplates(
                        PromptTemplates.builder()
                            .setUserPrefix("").setUserSuffix("")
                            .setModelPrefix("").setModelSuffix("")
                            .setSystemPrefix("").setSystemSuffix("")
                            .build(),
                    )
                    .build()
                LlmInferenceSession.createFromOptions(llm, options).use { session ->
                    session.addQueryChunk(model.format.format(system, user))
                    session.generateResponse().orEmpty()
                }
            } catch (e: LocalLlmException) {
                throw e
            } catch (t: Throwable) {
                if (t is kotlinx.coroutines.CancellationException) throw t
                Log.e(TAG, "Local generation with ${model.id} failed", t)
                unloadLocked()
                throw LocalLlmException(describe(t))
            } finally {
                scheduleUnload()
            }
        }
    }

    private fun load(model: InstalledModel): LlmInference {
        val path = model.file.absolutePath
        engine?.takeIf { loadedPath == path }?.let { return it }
        unloadLocked()
        if (!File(path).isFile) throw LocalLlmException("${model.name} isn't downloaded any more.")
        val options = LlmInference.LlmInferenceOptions.builder()
            .setModelPath(path)
            .setMaxTokens(model.maxTokens)
            .setMaxTopK(TOP_K)
            .setPreferredBackend(LlmInference.Backend.CPU)
            .build()
        val started = System.currentTimeMillis()
        return try {
            LlmInference.createFromOptions(context, options).also {
                engine = it
                loadedPath = path
                Log.i(TAG, "Loaded ${model.id} in ${System.currentTimeMillis() - started} ms")
            }
        } catch (t: Throwable) {
            Log.e(TAG, "Couldn't load ${model.id}", t)
            throw LocalLlmException(
                "Couldn't load ${model.name}. The file may be damaged or not a MediaPipe model - " +
                    "try deleting and downloading it again.",
            )
        }
    }

    /** Frees the engine now (e.g. the model was deleted or switched). */
    fun unload() {
        scope.launch { mutex.withLock { unloadLocked() } }
    }

    private fun unloadLocked() {
        runCatching { engine?.close() }
        engine = null
        loadedPath = null
    }

    private fun scheduleUnload() {
        idleJob?.cancel()
        idleJob = scope.launch {
            delay(IDLE_UNLOAD_MS)
            mutex.withLock { unloadLocked() }
        }
    }

    private fun describe(t: Throwable): String {
        val msg = t.message.orEmpty()
        return when {
            "OUT_OF_RANGE" in msg || "too long" in msg.lowercase() || "max" in msg.lowercase() && "token" in msg.lowercase() ->
                "That request was too long for the on-device model. Try a shorter prompt."
            t is OutOfMemoryError -> "Your phone ran out of memory running the model. Try a smaller model."
            else -> "On-device model error: ${msg.ifBlank { t.javaClass.simpleName }}"
        }
    }

    private companion object {
        const val TAG = "LocalLlm"
        const val TEMPERATURE = 0.7f
        const val TOP_K = 40
        const val IDLE_UNLOAD_MS = 120_000L
    }
}

class LocalLlmException(message: String) : Exception(message)
