package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.ChatFormat
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LlamaCppBackend
import com.crazyman28.musicapp.data.mistral.MistralQueryParser
import com.crazyman28.musicapp.data.mistral.MistralRecommendationParser
import com.crazyman28.musicapp.data.mistral.SONG_QUERY_SYSTEM_PROMPT
import java.io.File
import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertNotNull
import kotlin.test.assertTrue
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.runBlocking

/**
 * Runs a real GGUF model through llama.cpp, end to end: native library, prompt format, stop strings,
 * and the same JSON parsers the AI screen uses. Needs a model file, so it only runs with
 * MUSICAPP_GGUF_MODEL=/path/to/qwen2.5-0.5b-instruct-q4_k_m.gguf (the smallest catalog model).
 */
class RealLlamaGenerationTest {

    @Test
    fun aRealModelAnswersBothAiScreenPromptsWithJsonTheAppCanRead() = runBlocking {
        val path = System.getenv("MUSICAPP_GGUF_MODEL")
        if (path.isNullOrBlank()) {
            println("Skipped: set MUSICAPP_GGUF_MODEL to a .gguf file to run a real generation.")
            return@runBlocking
        }
        val file = File(path)
        val model = InstalledModel("real", file.nameWithoutExtension, file.absolutePath, ChatFormat.guessFromFileName(file.name), 4096, custom = true)
        val nativeDir = Files.createTempDirectory("llama-natives").toFile()
        val engine = DesktopOnDeviceAiEngine(MutableStateFlow(model), LlamaCppBackend(nativeDir))
        try {
            var started = System.currentTimeMillis()
            val identify = engine.generate(model, SONG_QUERY_SYSTEM_PROMPT.trim(), "that 80s synth song by the weeknd, blinding something")
            println("IDENTIFY (${System.currentTimeMillis() - started} ms): $identify")
            val query = assertNotNull(MistralQueryParser.parse(identify), "identify answer must parse: $identify")
            println("PARSED: $query")
            assertTrue(query.title.isNotBlank())

            started = System.currentTimeMillis()
            val discover = engine.generate(model, SongAi.LOCAL_DISCOVERY_PROMPT, "energetic songs for the gym")
            println("DISCOVER (${System.currentTimeMillis() - started} ms): $discover")
            val recs = assertNotNull(MistralRecommendationParser.parse(discover), "discover answer must parse: $discover")
            println("PARSED: ${recs.songs.joinToString { "${it.title} - ${it.artist}" }}")
            assertTrue(recs.songs.isNotEmpty())
            assertTrue(nativeDir.listFiles().orEmpty().any { it.name.contains("jllama") }, "natives extracted to the app folder, not /tmp")
        } finally {
            engine.close()
            nativeDir.deleteRecursively()
        }
    }
}
