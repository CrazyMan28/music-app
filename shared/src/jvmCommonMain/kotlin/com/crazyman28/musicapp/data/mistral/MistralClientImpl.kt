package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.network.AppKtorClient
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import io.ktor.client.call.body
import io.ktor.client.request.get
import io.ktor.client.request.header
import io.ktor.client.request.post
import io.ktor.client.request.setBody
import io.ktor.client.statement.bodyAsText
import io.ktor.http.ContentType
import io.ktor.http.contentType
import io.ktor.http.isSuccess
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject

private const val MISTRAL_BASE_URL = "https://api.mistral.ai/"

class MistralClientImpl(
    private val securePrefs: SecurePrefs,
) : MistralClient {
    private val client get() = AppKtorClient.instance

    override suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> {
        val apiKey = securePrefs.mistralApiKey
            ?: return NetworkResult.Error("Set your Mistral API key in Settings first.")

        val request = ChatCompletionRequest(
            model = securePrefs.mistralModel,
            messages = listOf(
                ChatMessage(role = "system", content = SONG_QUERY_SYSTEM_PROMPT.trim()),
                ChatMessage(role = "user", content = userText),
            ),
            responseFormat = ResponseFormat(type = "json_object"),
        )

        return try {
            val response = client.post("${MISTRAL_BASE_URL}v1/chat/completions") {
                header("Authorization", "Bearer $apiKey")
                contentType(ContentType.Application.Json)
                setBody(request)
            }
            if (!response.status.isSuccess()) {
                if (response.status.value == 429) {
                    return NetworkResult.Error(
                        "Mistral is rate-limiting your API key right now. Wait a bit and try again, " +
                            "or use \"Just search directly instead\" below - it doesn't need Mistral at all.",
                    )
                }
                val body = response.bodyAsText()
                return NetworkResult.Error("Mistral request failed (HTTP ${response.status.value}): $body")
            }
            val content = response.body<ChatCompletionResponse>().choices.firstOrNull()?.message?.content
                ?: return NetworkResult.Error("Mistral returned no content.")
            val parsed = MistralQueryParser.parse(content)
                ?: return NetworkResult.Error("Couldn't understand Mistral's response. Try rephrasing.")
            NetworkResult.Success(parsed)
        } catch (t: Throwable) {
            NetworkResult.Error("Network error talking to Mistral: ${t.message}", t)
        }
    }

    override suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> {
        val apiKey = securePrefs.mistralApiKey
            ?: return NetworkResult.Error("Set your Mistral API key in Settings first.")

        val request = ChatCompletionRequest(
            model = securePrefs.mistralModel,
            messages = listOf(
                ChatMessage(role = "system", content = DISCOVERY_SYSTEM_PROMPT.trim()),
                ChatMessage(role = "user", content = userText),
            ),
            temperature = 0.7,
            responseFormat = ResponseFormat(type = "json_object"),
        )

        return try {
            val response = client.post("${MISTRAL_BASE_URL}v1/chat/completions") {
                header("Authorization", "Bearer $apiKey")
                contentType(ContentType.Application.Json)
                setBody(request)
            }
            if (!response.status.isSuccess()) {
                return NetworkResult.Error(describeHttpError(response.status.value))
            }
            val content = response.body<ChatCompletionResponse>().choices.firstOrNull()?.message?.content
                ?: return NetworkResult.Error("Mistral returned no content.")
            val parsed = MistralRecommendationParser.parse(content)
                ?: return NetworkResult.Error("Couldn't understand Mistral's response. Try rephrasing.")
            NetworkResult.Success(parsed)
        } catch (t: Throwable) {
            NetworkResult.Error("Network error talking to Mistral: ${t.message}", t)
        }
    }

    override suspend fun chat(
        messages: List<ChatMessage>,
        tools: List<ChatTool>?,
    ): NetworkResult<ChatMessage> {
        val apiKey = securePrefs.mistralApiKey
            ?: return NetworkResult.Error("Set your Mistral API key in Settings first.")

        val request = ChatCompletionRequest(
            model = securePrefs.mistralModel,
            messages = messages,
            temperature = 0.4,
            responseFormat = null,
            tools = tools,
            toolChoice = if (tools.isNullOrEmpty()) null else "auto",
        )

        return try {
            val response = client.post("${MISTRAL_BASE_URL}v1/chat/completions") {
                header("Authorization", "Bearer $apiKey")
                contentType(ContentType.Application.Json)
                setBody(request)
            }
            if (!response.status.isSuccess()) {
                val body = response.bodyAsText()
                return NetworkResult.Error(
                    if (response.status.value == 429) {
                        describeHttpError(429)
                    } else {
                        "Mistral request failed (HTTP ${response.status.value}): $body"
                    },
                )
            }
            val message = response.body<ChatCompletionResponse>().choices.firstOrNull()?.message
                ?: return NetworkResult.Error("Mistral returned no content.")
            NetworkResult.Success(message)
        } catch (t: Throwable) {
            NetworkResult.Error("Network error talking to Mistral: ${t.message}", t)
        }
    }

    override suspend fun testKey(apiKey: String): NetworkResult<List<String>> = try {
        val response = client.get("${MISTRAL_BASE_URL}v1/models") {
            header("Authorization", "Bearer ${apiKey.trim()}")
        }
        if (!response.status.isSuccess()) {
            NetworkResult.Error(describeHttpError(response.status.value))
        } else {
            NetworkResult.Success(parseModelIds(response.bodyAsText()))
        }
    } catch (t: Throwable) {
        NetworkResult.Error("Couldn't reach Mistral: ${t.message}", t)
    }

    private fun describeHttpError(code: Int): String = when (code) {
        401, 403 -> "Mistral rejected the API key (HTTP $code)."
        429 -> "Mistral rate limit reached - wait a moment and try again."
        in 500..599 -> "Mistral is having trouble right now (HTTP $code)."
        else -> "Mistral request failed (HTTP $code)."
    }

    private fun parseModelIds(body: String): List<String> {
        val root = runCatching { modelsJson.parseToJsonElement(body).jsonObject }.getOrNull() ?: return emptyList()
        val data = root["data"] as? JsonArray ?: return emptyList()
        return data.mapNotNull { entry ->
            val obj = entry as? JsonObject ?: return@mapNotNull null
            val id = (obj["id"] as? JsonPrimitive)?.contentOrNull ?: return@mapNotNull null
            val chat = ((obj["capabilities"] as? JsonObject)?.get("completion_chat") as? JsonPrimitive)?.contentOrNull
            id.takeIf { chat == null || chat == "true" }
        }.filterNot { it.contains("embed") || it.contains("moderation") || it.contains("ocr") }.distinct().sorted()
    }

    private companion object {
        val modelsJson = Json { ignoreUnknownKeys = true; isLenient = true }
    }
}
