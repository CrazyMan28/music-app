package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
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
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlin.test.Test
import kotlin.test.assertEquals

class SongAiReadinessTest {
    private val securePrefs = InMemorySecurePrefs()
    private val preferences = AppPreferences(InMemoryKeyValueStore())
    private val onDevice = object : OnDeviceAiEngine {
        override val activeModel: StateFlow<InstalledModel?> = MutableStateFlow(null)
        override suspend fun generate(model: InstalledModel, system: String, user: String): String = error("not used")
    }
    private val songAi = SongAi(UnusedClient, securePrefs, preferences, onDevice)

    @Test
    fun mistralIsReadyOnceItHasAKey() {
        preferences.setAiProvider(AiProvider.MISTRAL)
        assertEquals(AiReadiness.MissingKey(AiProvider.MISTRAL), songAi.readiness())
        securePrefs.mistralApiKey = "mk"
        assertEquals(AiReadiness.Ready(AiEngine.CLOUD, null, AiProvider.MISTRAL), songAi.readiness())
    }

    @Test
    fun openRouterNeedsAKeyAndAModel() {
        preferences.setAiProvider(AiProvider.OPENROUTER)
        securePrefs.mistralApiKey = "mk" // another provider's key doesn't count
        assertEquals(AiReadiness.MissingKey(AiProvider.OPENROUTER), songAi.readiness())
        securePrefs.openRouterApiKey = "ork"
        assertEquals(AiReadiness.MissingKey(AiProvider.OPENROUTER), songAi.readiness())
        securePrefs.openRouterModel = "google/gemma-3-27b-it:free"
        assertEquals(AiReadiness.Ready(AiEngine.CLOUD, null, AiProvider.OPENROUTER), songAi.readiness())
    }

    @Test
    fun localServerNeedsAModel() {
        preferences.setAiProvider(AiProvider.LOCAL_SERVER)
        assertEquals(AiReadiness.MissingKey(AiProvider.LOCAL_SERVER), songAi.readiness())
        securePrefs.localServerModel = "llama3.2:latest"
        assertEquals(AiReadiness.Ready(AiEngine.CLOUD, null, AiProvider.LOCAL_SERVER), songAi.readiness())
    }

    @Test
    fun onDeviceEngineIgnoresTheProvider() {
        securePrefs.mistralApiKey = "mk"
        preferences.setAiEngine(AiEngine.ON_DEVICE)
        assertEquals(AiReadiness.MissingModel, songAi.readiness())
    }

    @Test
    fun providerChoiceIsPersisted() {
        val store = InMemoryKeyValueStore()
        AppPreferences(store).setAiProvider(AiProvider.OPENROUTER)
        assertEquals(AiProvider.OPENROUTER, AppPreferences(store).aiProvider.value)
        assertEquals(AiProvider.MISTRAL, AppPreferences(InMemoryKeyValueStore()).aiProvider.value, "Mistral is the default")
    }
}

private object UnusedClient : MistralClient {
    override suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> = error("not used")
    override suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> = error("not used")
    override suspend fun chat(messages: List<ChatMessage>, tools: List<ChatTool>?): NetworkResult<ChatMessage> = error("not used")
    override suspend fun testConnection(provider: AiProvider, keyOrUrl: String): NetworkResult<AiConnectionInfo> = error("not used")
}
