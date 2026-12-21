package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.network.AppKtorClient
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import io.ktor.client.HttpClient
import io.ktor.client.request.HttpRequestBuilder
import io.ktor.client.request.get
import io.ktor.client.request.header
import io.ktor.client.request.post
import io.ktor.client.request.setBody
import io.ktor.client.statement.bodyAsText
import io.ktor.http.ContentType
import io.ktor.http.content.TextContent
import io.ktor.http.isSuccess
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.serialization.json.Json

/**
 * OpenAI-compatible chat client. Each call resolves the endpoint (base URL, key, model, extra
 * headers) from the provider selected in Settings, so switching providers needs no restart.
 * [httpClientFor] is swappable for tests; the clients it returns need no content negotiation -
 * bodies are encoded and decoded here.
 */
class MistralClientImpl(
    private val securePrefs: SecurePrefs,
    private val appPreferences: AppPreferences,
    private val httpClientFor: (AiProvider) -> HttpClient = ::defaultHttpClient,
) : MistralClient {

    override suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> {
        val endpoint = currentEndpoint() ?: return notConfigured()
        val request = ChatCompletionRequest(
            model = endpoint.model,
            messages = listOf(
                ChatMessage(role = "system", content = SONG_QUERY_SYSTEM_PROMPT.trim()),
                ChatMessage(role = "user", content = userText),
            ),
            responseFormat = ResponseFormat(type = "json_object"),
        )
        return when (val r = complete(endpoint, request)) {
            is Completion.Failed -> NetworkResult.Error(
                if (r.status == 429) rateLimitedWithSearchHint(endpoint) else r.message,
                r.cause,
            )
            is Completion.Answered -> {
                val content = r.message.content ?: return NetworkResult.Error(AiProviderMessages.noContent(endpoint.provider))
                MistralQueryParser.parse(content)?.let { NetworkResult.Success(it) }
                    ?: NetworkResult.Error(AiProviderMessages.unreadable(endpoint.provider))
            }
        }
    }

    override suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> {
        val endpoint = currentEndpoint() ?: return notConfigured()
        val request = ChatCompletionRequest(
            model = endpoint.model,
            messages = listOf(
                ChatMessage(role = "system", content = DISCOVERY_SYSTEM_PROMPT.trim()),
                ChatMessage(role = "user", content = userText),
            ),
            temperature = 0.7,
            responseFormat = ResponseFormat(type = "json_object"),
        )
        return when (val r = complete(endpoint, request)) {
            is Completion.Failed -> NetworkResult.Error(r.message, r.cause)
            is Completion.Answered -> {
                val content = r.message.content ?: return NetworkResult.Error(AiProviderMessages.noContent(endpoint.provider))
                MistralRecommendationParser.parse(content)?.let { NetworkResult.Success(it) }
                    ?: NetworkResult.Error(AiProviderMessages.unreadable(endpoint.provider))
            }
        }
    }

    override suspend fun chat(
        messages: List<ChatMessage>,
        tools: List<ChatTool>?,
    ): NetworkResult<ChatMessage> {
        val endpoint = currentEndpoint() ?: return notConfigured()
        val request = ChatCompletionRequest(
            model = endpoint.model,
            messages = messages,
            temperature = 0.4,
            responseFormat = null,
            tools = tools,
            toolChoice = if (tools.isNullOrEmpty()) null else "auto",
        )
        return when (val r = complete(endpoint, request)) {
            is Completion.Failed -> NetworkResult.Error(r.message, r.cause)
            is Completion.Answered -> NetworkResult.Success(r.message)
        }
    }

    override suspend fun testConnection(provider: AiProvider, keyOrUrl: String): NetworkResult<AiConnectionInfo> {
        val endpoint = AiEndpoints.forConnectionTest(provider, keyOrUrl)
        val client = httpClientFor(provider)
        return try {
            when (provider) {
                AiProvider.MISTRAL -> {
                    val response = client.get(endpoint.url("models")) { sign(endpoint) }
                    if (!response.status.isSuccess()) {
                        NetworkResult.Error(AiProviderMessages.httpError(endpoint, response.status.value, response.bodyAsText()))
                    } else {
                        NetworkResult.Success(AiConnectionInfo(AiModelLists.parseMistral(response.bodyAsText())))
                    }
                }
                AiProvider.OPENROUTER -> testOpenRouter(client, endpoint)
                AiProvider.LOCAL_SERVER -> testLocalServer(client, endpoint)
            }
        } catch (e: CancellationException) {
            throw e
        } catch (t: Throwable) {
            NetworkResult.Error(AiProviderMessages.networkError(endpoint, t), t)
        }
    }

    /** `/models` is public on OpenRouter, so the key is checked against `/key` first. */
    private suspend fun testOpenRouter(client: HttpClient, endpoint: AiEndpoint): NetworkResult<AiConnectionInfo> {
        val keyCheck = client.get(endpoint.url("key")) { sign(endpoint) }
        if (!keyCheck.status.isSuccess()) {
            return NetworkResult.Error(AiProviderMessages.httpError(endpoint, keyCheck.status.value, keyCheck.bodyAsText()))
        }
        val response = client.get(endpoint.url("models")) { sign(endpoint) }
        if (!response.status.isSuccess()) {
            return NetworkResult.Error("Your OpenRouter key works, but its model list didn't load (HTTP ${response.status.value}). Try again.")
        }
        val models = AiModelLists.parseOpenRouter(response.bodyAsText())
        if (models.isEmpty()) return NetworkResult.Error("Your OpenRouter key works, but OpenRouter listed no models. Try again later.")
        return NetworkResult.Success(AiConnectionInfo(models.map { it.id }, freeModelCount = models.count { it.free }))
    }

    private suspend fun testLocalServer(client: HttpClient, endpoint: AiEndpoint): NetworkResult<AiConnectionInfo> {
        val response = client.get(endpoint.url("models")) { sign(endpoint) }
        if (!response.status.isSuccess()) {
            return NetworkResult.Error(AiProviderMessages.httpError(endpoint, response.status.value, response.bodyAsText()))
        }
        val models = AiModelLists.parseLocalServer(response.bodyAsText())
        if (models.isEmpty()) {
            return NetworkResult.Error(
                when (AiEndpoints.localServerKind(endpoint.baseUrl)) {
                    LocalServerKind.OLLAMA -> "Ollama is running but has no models yet. Open a terminal and run `ollama pull llama3.2`, then test again."
                    LocalServerKind.LM_STUDIO -> "LM Studio's server is running but no model is downloaded. Download one in LM Studio, then test again."
                    LocalServerKind.OTHER -> "The local AI server is running but lists no models. Add one, then test again."
                },
            )
        }
        return NetworkResult.Success(AiConnectionInfo(models))
    }

    private fun currentEndpoint(): AiEndpoint? = AiEndpoints.resolve(appPreferences.aiProvider.value, securePrefs)

    private fun <T> notConfigured(): NetworkResult<T> =
        NetworkResult.Error(AiProviderMessages.notConfigured(appPreferences.aiProvider.value))

    private fun rateLimitedWithSearchHint(endpoint: AiEndpoint): String = when (endpoint.provider) {
        AiProvider.MISTRAL ->
            "Mistral is rate-limiting your API key right now. Wait a bit and try again, " +
                "or use \"Just search directly instead\" below - it doesn't need Mistral at all."
        else -> AiProviderMessages.httpError(endpoint, 429) +
            " Or use \"Just search directly instead\" below - it doesn't need AI at all."
    }

    private sealed interface Completion {
        data class Answered(val message: ChatMessage) : Completion
        data class Failed(val message: String, val status: Int? = null, val cause: Throwable? = null) : Completion
    }

    /**
     * Posts a chat completion. Some OpenAI-compatible servers (LM Studio among them) reject
     * `response_format: json_object`; the prompts already ask for bare JSON, so such a 400 is
     * retried once without it.
     */
    private suspend fun complete(endpoint: AiEndpoint, request: ChatCompletionRequest): Completion = try {
        var (status, body) = post(endpoint, request)
        if (status == 400 && request.responseFormat != null && body.contains("response_format")) {
            val retried = post(endpoint, request.copy(responseFormat = null))
            status = retried.first
            body = retried.second
        }
        if (status !in 200..299) {
            Completion.Failed(AiProviderMessages.httpError(endpoint, status, body), status)
        } else {
            runCatching { json.decodeFromString<ChatCompletionResponse>(body) }.getOrNull()
                ?.choices?.firstOrNull()?.message
                ?.let { Completion.Answered(it) }
                ?: Completion.Failed(AiProviderMessages.noContent(endpoint.provider))
        }
    } catch (e: CancellationException) {
        throw e
    } catch (t: Throwable) {
        Completion.Failed(AiProviderMessages.networkError(endpoint, t), cause = t)
    }

    private suspend fun post(endpoint: AiEndpoint, request: ChatCompletionRequest): Pair<Int, String> {
        val response = httpClientFor(endpoint.provider).post(endpoint.url("chat/completions")) {
            sign(endpoint)
            setBody(TextContent(json.encodeToString(ChatCompletionRequest.serializer(), request), ContentType.Application.Json))
        }
        return response.status.value to response.bodyAsText()
    }

    private fun HttpRequestBuilder.sign(endpoint: AiEndpoint) {
        endpoint.headers().forEach { (name, value) -> header(name, value) }
    }

    internal companion object {
        /** Same settings as the app's shared Ktor client: defaults and nulls are left out of requests. */
        val json = Json { ignoreUnknownKeys = true; isLenient = true; explicitNulls = false }

        fun defaultHttpClient(provider: AiProvider): HttpClient =
            if (provider == AiProvider.LOCAL_SERVER) AppKtorClient.localAiInstance else AppKtorClient.instance
    }
}
