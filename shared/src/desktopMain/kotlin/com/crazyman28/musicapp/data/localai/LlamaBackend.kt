package com.crazyman28.musicapp.data.localai

import de.kherud.llama.InferenceParameters
import de.kherud.llama.LlamaModel
import de.kherud.llama.LogLevel
import de.kherud.llama.ModelParameters
import de.kherud.llama.args.LogFormat
import java.io.File

/** Loads GGUF models into a native inference engine. Swappable so the engine logic is testable without one. */
fun interface LlamaBackend {
    /** Loads [path] with room for [contextTokens] (prompt + answer). Slow (seconds) and memory hungry. */
    fun load(path: String, contextTokens: Int): LlamaSession
}

/** One loaded model. Not thread-safe: one generation at a time. */
interface LlamaSession : AutoCloseable {
    /**
     * Writes an answer to [prompt] (already in the model's chat format), passing each piece of text
     * to [onToken], until [maxTokens], a [stop] string, the end of the turn, or [isCancelled] says so.
     * Blocks the calling thread.
     */
    fun generate(
        prompt: String,
        maxTokens: Int,
        temperature: Float,
        stop: List<String>,
        isCancelled: () -> Boolean,
        onToken: (String) -> Unit,
    )
}

/**
 * llama.cpp through java-llama.cpp (de.kherud:llama), whose jar carries the native library for
 * Windows x64 and Linux x64 (CPU). The library is extracted to [nativeDir] - the app data folder,
 * not the system temp folder, which is mounted noexec on some Linux systems.
 */
class LlamaCppBackend(
    private val nativeDir: File? = null,
    private val threads: Int = (Runtime.getRuntime().availableProcessors() - 1).coerceIn(1, 8),
) : LlamaBackend {

    override fun load(path: String, contextTokens: Int): LlamaSession {
        prepareNatives()
        val model = LlamaModel(
            ModelParameters()
                .setModel(path)
                .setCtxSize(contextTokens)
                .setThreads(threads)
                .setGpuLayers(0) // the bundled build is CPU-only; don't promise a GPU
                .disableLog(),
        )
        return LlamaCppSession(model)
    }

    private fun prepareNatives() = synchronized(LlamaCppBackend::class.java) {
        if (prepared) return
        WindowsRuntimeDlls.preload()
        nativeDir?.let {
            it.mkdirs()
            System.setProperty("de.kherud.llama.tmpdir", it.absolutePath)
        }
        // Keep llama.cpp's own chatter out of the app's console; real failures still throw.
        LlamaModel.setLogger(LogFormat.TEXT) { level, message ->
            if (level == LogLevel.ERROR) System.err.println("llama.cpp: ${message.trim()}")
        }
        prepared = true
    }

    private class LlamaCppSession(private val model: LlamaModel) : LlamaSession {
        override fun generate(
            prompt: String,
            maxTokens: Int,
            temperature: Float,
            stop: List<String>,
            isCancelled: () -> Boolean,
            onToken: (String) -> Unit,
        ) {
            val params = InferenceParameters(prompt)
                .setNPredict(maxTokens)
                .setTemperature(temperature)
                .setTopK(TOP_K)
                .setCachePrompt(false)
                .setStopStrings(*stop.toTypedArray())
            val iterator = model.generate(params).iterator()
            while (iterator.hasNext()) {
                if (isCancelled()) {
                    iterator.cancel()
                    return
                }
                onToken(iterator.next().text)
            }
        }

        override fun close() = model.close()
    }

    private companion object {
        @Volatile var prepared = false
        const val TOP_K = 40
    }
}
