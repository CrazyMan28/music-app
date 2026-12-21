package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.aichat.LibraryChatTools
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.InMemoryKeyValueStore
import com.crazyman28.musicapp.data.settings.InMemorySecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import io.ktor.client.HttpClient
import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.MockRequestHandleScope
import io.ktor.client.engine.mock.respond
import io.ktor.client.request.HttpRequestData
import io.ktor.client.request.HttpResponseData
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpMethod
import io.ktor.http.HttpStatusCode
import io.ktor.http.content.TextContent
import io.ktor.http.headersOf
import java.net.ConnectException
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** What each provider's requests look like on the wire, against a fake server. */
class MistralClientImplTest {
    private val securePrefs = InMemorySecurePrefs()
    private val preferences = AppPreferences(InMemoryKeyValueStore())
    private val requests = mutableListOf<HttpRequestData>()
    private var handler: MockRequestHandleScope.(HttpRequestData) -> HttpResponseData = { answer(SONG_ANSWER) }

    private val client = MistralClientImpl(securePrefs, preferences) {
        HttpClient(
            MockEngine { request ->
                requests += request
                handler(request)
            },
        )
    }

    @Test
    fun mistralRequestGoesToMistralWithItsKeyAndModel() = runBlocking {
        securePrefs.mistralApiKey = "mk"
        securePrefs.mistralModel = "mistral-medium-latest"

        val result = client.resolveSongQuery("blinding lights")

        assertIs<NetworkResult.Success<*>>(result)
        val request = requests.single()
        assertEquals("https://api.mistral.ai/v1/chat/completions", request.url.toString())
        assertEquals(HttpMethod.Post, request.method)
        assertEquals("Bearer mk", request.headers[HttpHeaders.Authorization])
        assertNull(request.headers["X-Title"])
        val body = request.jsonBody()
        assertEquals("mistral-medium-latest", body["model"]!!.jsonPrimitive.content)
        assertEquals("json_object", body["response_format"]!!.jsonObject["type"]!!.jsonPrimitive.content)
    }

    @Test
    fun openRouterRequestCarriesAttributionHeaders() = runBlocking {
        preferences.setAiProvider(AiProvider.OPENROUTER)
        securePrefs.mistralApiKey = "mk"
        securePrefs.openRouterApiKey = "ork"
        securePrefs.openRouterModel = "meta-llama/llama-3.3-70b-instruct:free"
        handler = { answer(RECOMMENDATIONS_ANSWER) }

        val result = client.recommendSongs("gym music")

        assertIs<NetworkResult.Success<*>>(result)
        val request = requests.single()
        assertEquals("https://openrouter.ai/api/v1/chat/completions", request.url.toString())
        assertEquals("Bearer ork", request.headers[HttpHeaders.Authorization])
        assertEquals("MusicApp", request.headers["X-Title"])
        assertEquals("https://github.com/CrazyMan28/music-app", request.headers["HTTP-Referer"])
        assertEquals("meta-llama/llama-3.3-70b-instruct:free", request.jsonBody()["model"]!!.jsonPrimitive.content)
    }

    @Test
    fun localServerRequestHasNoKey() = runBlocking {
        preferences.setAiProvider(AiProvider.LOCAL_SERVER)
        securePrefs.localServerUrl = "http://localhost:11434/v1"
        securePrefs.localServerModel = "llama3.2:latest"

        val result = client.chat(listOf(ChatMessage(role = "user", content = "hi")), LibraryChatTools.DEFINITIONS.take(1))

        assertIs<NetworkResult.Success<*>>(result)
        val request = requests.single()
        assertEquals("http://localhost:11434/v1/chat/completions", request.url.toString())
        assertNull(request.headers[HttpHeaders.Authorization])
        val body = request.jsonBody()
        assertEquals("llama3.2:latest", body["model"]!!.jsonPrimitive.content)
        assertEquals("auto", body["tool_choice"]!!.jsonPrimitive.content)
        assertFalse("response_format" in body)
    }

    @Test
    fun unconfiguredProviderNeverCallsTheNetwork() = runBlocking {
        preferences.setAiProvider(AiProvider.OPENROUTER)
        val result = client.resolveSongQuery("anything")
        assertEquals(AiProviderMessages.notConfigured(AiProvider.OPENROUTER), (result as NetworkResult.Error).message)
        assertTrue(requests.isEmpty())
    }

    @Test
    fun serverThatRejectsJsonModeIsRetriedWithoutIt() = runBlocking {
        preferences.setAiProvider(AiProvider.LOCAL_SERVER)
        securePrefs.localServerUrl = AiEndpoints.LM_STUDIO_URL
        securePrefs.localServerModel = "qwen2.5-7b-instruct"
        handler = { request ->
            if ("response_format" in request.jsonBody()) {
                respond("""{"error":"'response_format.type' must be 'json_schema' or 'text'"}""", HttpStatusCode.BadRequest)
            } else {
                answer(SONG_ANSWER)
            }
        }

        val result = client.resolveSongQuery("blinding lights")

        assertIs<NetworkResult.Success<*>>(result)
        assertEquals(2, requests.size)
    }

    @Test
    fun rateLimitKeepsTheSearchDirectlyHint() = runBlocking {
        securePrefs.mistralApiKey = "mk"
        handler = { respond("{}", HttpStatusCode.TooManyRequests) }
        val mistral = (client.resolveSongQuery("x") as NetworkResult.Error).message
        assertTrue("rate-limiting" in mistral && "Just search directly instead" in mistral, mistral)

        preferences.setAiProvider(AiProvider.OPENROUTER)
        securePrefs.openRouterApiKey = "ork"
        securePrefs.openRouterModel = "google/gemma-3-27b-it:free"
        val openRouter = (client.resolveSongQuery("x") as NetworkResult.Error).message
        assertTrue("free models have a daily cap" in openRouter && "Just search directly instead" in openRouter, openRouter)
        val recommend = (client.recommendSongs("x") as NetworkResult.Error).message
        assertFalse("Just search directly instead" in recommend, recommend)
    }

    @Test
    fun ollamaNotRunningGetsAFriendlyMessage() = runBlocking {
        handler = { throw ConnectException("Connection refused") }
        val result = client.testConnection(AiProvider.LOCAL_SERVER, AiEndpoints.OLLAMA_URL)
        assertEquals(
            "Ollama isn't running - start it, or install it from ollama.com/download.",
            (result as NetworkResult.Error).message,
        )
    }

    @Test
    fun localServerTestListsModels() = runBlocking {
        handler = { answer("""{"object":"list","data":[{"id":"qwen2.5:3b"},{"id":"llama3.2:latest"}]}""") }
        val result = client.testConnection(AiProvider.LOCAL_SERVER, "localhost:11434")
        assertEquals(listOf("qwen2.5:3b", "llama3.2:latest"), (result as NetworkResult.Success).data.models)
        assertEquals("http://localhost:11434/v1/models", requests.single().url.toString())
    }

    @Test
    fun localServerWithoutModelsSaysHowToPullOne() = runBlocking {
        handler = { answer("""{"object":"list","data":[]}""") }
        val message = (client.testConnection(AiProvider.LOCAL_SERVER, AiEndpoints.OLLAMA_URL) as NetworkResult.Error).message
        assertTrue("ollama pull llama3.2" in message, message)
    }

    @Test
    fun openRouterTestChecksTheKeyThenListsFreeModelsFirst() = runBlocking {
        handler = { request ->
            when (request.url.encodedPath) {
                "/api/v1/key" -> answer("""{"data":{"label":"sk-or-v1-abc","usage":0,"is_free_tier":true}}""")
                "/api/v1/models" -> answer(
                    """{"data":[
                        {"id":"openai/gpt-4o","pricing":{"prompt":"0.0000025","completion":"0.00001"}},
                        {"id":"google/gemma-3-27b-it:free","pricing":{"prompt":"0","completion":"0"}}
                    ]}""",
                )
                else -> respond("", HttpStatusCode.NotFound)
            }
        }

        val result = client.testConnection(AiProvider.OPENROUTER, "ork")

        val info = (result as NetworkResult.Success).data
        assertEquals(listOf("google/gemma-3-27b-it:free", "openai/gpt-4o"), info.models)
        assertEquals(1, info.freeModelCount)
        assertEquals(listOf("/api/v1/key", "/api/v1/models"), requests.map { it.url.encodedPath })
        assertEquals("Bearer ork", requests.first().headers[HttpHeaders.Authorization])
    }

    @Test
    fun openRouterTestReportsABadKey() = runBlocking {
        handler = { respond("""{"error":{"message":"No auth credentials found","code":401}}""", HttpStatusCode.Unauthorized) }
        val message = (client.testConnection(AiProvider.OPENROUTER, "bad") as NetworkResult.Error).message
        assertTrue(message.startsWith("OpenRouter rejected the API key"), message)
        assertEquals(1, requests.size, "the model list isn't fetched for a rejected key")
    }

    private fun HttpRequestData.jsonBody() =
        Json.parseToJsonElement((body as TextContent).text).jsonObject

    private fun MockRequestHandleScope.answer(json: String): HttpResponseData =
        respond(json, HttpStatusCode.OK, headersOf(HttpHeaders.ContentType, "application/json"))

    private companion object {
        val SONG_ANSWER = completion("""{\"title\":\"Blinding Lights\",\"artist\":\"The Weeknd\",\"alternates\":[],\"search_query\":\"blinding lights the weeknd\"}""")
        val RECOMMENDATIONS_ANSWER = completion("""{\"summary\":\"Energy\",\"songs\":[{\"title\":\"Stronger\",\"artist\":\"Kanye West\",\"reason\":\"Hype\"}]}""")

        fun completion(content: String) =
            """{"choices":[{"message":{"role":"assistant","content":"$content"},"finish_reason":"stop"}]}"""
    }
}
