package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.InMemorySecurePrefs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class AiEndpointsTest {

    @Test
    fun mistralUsesItsApiWithBearerKeyAndSavedModel() {
        val prefs = InMemorySecurePrefs().apply { mistralApiKey = "mk"; mistralModel = "mistral-large-latest" }
        val endpoint = AiEndpoints.resolve(AiProvider.MISTRAL, prefs)!!
        assertEquals("https://api.mistral.ai/v1/chat/completions", endpoint.url("chat/completions"))
        assertEquals(mapOf("Authorization" to "Bearer mk"), endpoint.headers())
        assertEquals("mistral-large-latest", endpoint.model)
    }

    @Test
    fun openRouterAddsAttributionHeaders() {
        val prefs = InMemorySecurePrefs().apply { openRouterApiKey = "ork"; openRouterModel = "meta-llama/llama-3.3-70b-instruct:free" }
        val endpoint = AiEndpoints.resolve(AiProvider.OPENROUTER, prefs)!!
        assertEquals("https://openrouter.ai/api/v1/chat/completions", endpoint.url("chat/completions"))
        assertEquals(
            mapOf(
                "Authorization" to "Bearer ork",
                "HTTP-Referer" to "https://github.com/CrazyMan28/music-app",
                "X-Title" to "MusicApp",
            ),
            endpoint.headers(),
        )
        assertEquals("meta-llama/llama-3.3-70b-instruct:free", endpoint.model)
    }

    @Test
    fun localServerSendsNoKey() {
        val prefs = InMemorySecurePrefs().apply { localServerUrl = "http://localhost:1234/v1/"; localServerModel = "qwen2.5-7b-instruct" }
        val endpoint = AiEndpoints.resolve(AiProvider.LOCAL_SERVER, prefs)!!
        assertEquals("http://localhost:1234/v1/chat/completions", endpoint.url("chat/completions"))
        assertTrue(endpoint.headers().isEmpty())
        assertNull(endpoint.apiKey)
        assertEquals("qwen2.5-7b-instruct", endpoint.model)
    }

    @Test
    fun unconfiguredProvidersResolveToNull() {
        val prefs = InMemorySecurePrefs()
        assertNull(AiEndpoints.resolve(AiProvider.MISTRAL, prefs))
        assertNull(AiEndpoints.resolve(AiProvider.OPENROUTER, prefs))
        assertNull(AiEndpoints.resolve(AiProvider.LOCAL_SERVER, prefs), "the default URL alone isn't enough without a model")
        prefs.openRouterApiKey = "ork"
        assertNull(AiEndpoints.resolve(AiProvider.OPENROUTER, prefs), "an OpenRouter key without a model can't send a request")
    }

    @Test
    fun connectionTestEndpointsUseTheTypedValue() {
        val local = AiEndpoints.forConnectionTest(AiProvider.LOCAL_SERVER, " localhost:11434 ")
        assertEquals("http://localhost:11434/v1/models", local.url("models"))
        val openRouter = AiEndpoints.forConnectionTest(AiProvider.OPENROUTER, " ork ")
        assertEquals("Bearer ork", openRouter.headers()["Authorization"])
        assertEquals("MusicApp", openRouter.headers()["X-Title"])
    }

    @Test
    fun baseUrlsAreNormalized() {
        assertEquals("http://localhost:11434/v1", AiEndpoints.normalizeBaseUrl("localhost:11434"))
        assertEquals("http://127.0.0.1:1234/v1", AiEndpoints.normalizeBaseUrl("http://127.0.0.1:1234/"))
        assertEquals("http://gaming-pc:11434/v1", AiEndpoints.normalizeBaseUrl("http://gaming-pc:11434/v1"))
        assertEquals("https://example.com/api/v1", AiEndpoints.normalizeBaseUrl("https://example.com/api/v1/"))
        assertEquals(AiEndpoints.OLLAMA_URL, AiEndpoints.normalizeBaseUrl("  "))
    }

    @Test
    fun localServerKindComesFromThePort() {
        assertEquals(LocalServerKind.OLLAMA, AiEndpoints.localServerKind(AiEndpoints.OLLAMA_URL))
        assertEquals(LocalServerKind.LM_STUDIO, AiEndpoints.localServerKind(AiEndpoints.LM_STUDIO_URL))
        assertEquals(LocalServerKind.OTHER, AiEndpoints.localServerKind("http://localhost:8080/v1"))
    }

    @Test
    fun toStringNeverShowsTheKey() {
        val endpoint = AiEndpoints.forConnectionTest(AiProvider.MISTRAL, "secret-key")
        assertFalse("secret-key" in endpoint.toString())
    }
}
