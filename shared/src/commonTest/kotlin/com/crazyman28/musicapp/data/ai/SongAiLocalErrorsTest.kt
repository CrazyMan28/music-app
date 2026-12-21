package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.ChatFormat
import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalLlmException
import com.crazyman28.musicapp.data.mistral.AiConnectionInfo
import com.crazyman28.musicapp.data.mistral.ChatMessage
import com.crazyman28.musicapp.data.mistral.ChatTool
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.InMemoryKeyValueStore
import com.crazyman28.musicapp.data.settings.InMemorySecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import kotlin.coroutines.cancellation.CancellationException
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertIs
import kotlin.test.assertTrue
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.runBlocking

/** The on-device route must always end in a message the AI screen can show, never a crash or silence. */
class SongAiLocalErrorsTest {
    private val model = InstalledModel("m", "Tiny Model", "/models/tiny.gguf", ChatFormat.CHATML, 2048, custom = false)

    private fun songAi(generate: suspend () -> String): SongAi {
        val prefs = AppPreferences(InMemoryKeyValueStore()).apply { setAiEngine(AiEngine.ON_DEVICE) }
        val engine = object : OnDeviceAiEngine {
            override val activeModel: StateFlow<InstalledModel?> = MutableStateFlow(model)
            override suspend fun generate(model: InstalledModel, system: String, user: String): String = generate()
        }
        return SongAi(NoCloud, InMemorySecurePrefs(), prefs, engine)
    }

    @Test
    fun anUnexpectedEngineFailureBecomesAReadableError() = runBlocking {
        val result = songAi { throw IllegalStateException("native backend exploded") }.recommendSongs("gym songs")
        val error = assertIs<NetworkResult.Error>(result)
        assertTrue("Tiny Model" in error.message, error.message)
        assertTrue("native backend exploded" in error.message, error.message)
    }

    @Test
    fun aMissingNativeLibraryBecomesAReadableError() = runBlocking {
        val result = songAi { throw UnsatisfiedLinkError("no jllama in java.library.path") }.resolveSongQuery("blinding lights")
        val error = assertIs<NetworkResult.Error>(result)
        assertTrue("Tiny Model" in error.message, error.message)
    }

    @Test
    fun engineMessagesArePassedThroughUnchanged() = runBlocking {
        val result = songAi { throw LocalLlmException("Your computer ran out of memory.") }.recommendSongs("x")
        assertEquals("Your computer ran out of memory.", assertIs<NetworkResult.Error>(result).message)
    }

    @Test
    fun aBlankAnswerSaysTheModelReturnedNothing() = runBlocking {
        val result = songAi { "   " }.recommendSongs("x")
        val error = assertIs<NetworkResult.Error>(result)
        assertTrue("no answer" in error.message, error.message)
    }

    @Test
    fun cancellationIsNotTurnedIntoAnError(): Unit = runBlocking {
        assertFailsWith<CancellationException> {
            songAi { throw CancellationException("user left the screen") }.recommendSongs("x")
        }
    }
}

private object NoCloud : MistralClient {
    override suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> = error("cloud not used")
    override suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> = error("cloud not used")
    override suspend fun chat(messages: List<ChatMessage>, tools: List<ChatTool>?): NetworkResult<ChatMessage> = error("cloud not used")
    override suspend fun testConnection(provider: AiProvider, keyOrUrl: String): NetworkResult<AiConnectionInfo> = error("cloud not used")
}
