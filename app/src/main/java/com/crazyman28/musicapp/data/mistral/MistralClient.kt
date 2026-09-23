package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject

internal const val SONG_QUERY_SYSTEM_PROMPT = """
You are a music-identification assistant. The user will describe a song in free text -
it might be exact ("Blinding Lights by The Weeknd") or vague ("that 90s song about a
loveless marriage with the whistling"). Figure out the single most likely song they mean.

Respond with ONLY a JSON object (no prose, no markdown fences) with these keys:
- "title": your best-guess song title (required, never blank)
- "artist": your best-guess performing artist ("" if genuinely unknown)
- "alternates": an array of up to 3 other plausible {"title":..., "artist":...} guesses,
  for when your top guess is wrong
- "search_query": a short 2-6 word YouTube search string combining title and artist

If the user already gave an exact title/artist, alternates can be an empty array.
"""

internal const val DISCOVERY_SYSTEM_PROMPT = """
You are a music discovery assistant inside a music app. The user describes a mood, activity,
genre, era, or reference songs ("aggressive phonk for a car edit", "sad songs like Someone Like
You", "popular songs from 2025", "something energetic for the gym"). Recommend real, existing
songs that are easy to find on YouTube.

Respond with ONLY a JSON object (no prose, no markdown fences):
{
  "summary": one short sentence describing the vibe you went for,
  "songs": an array of 8 objects {"title": ..., "artist": ..., "reason": ...}
}
- "reason" is one concise sentence (max ~15 words) explaining why the song fits the request.
- Never invent songs. Prefer official releases over remixes unless the user asks for remixes.
- Don't repeat an artist more than twice unless the user asked for a specific artist.
"""

@Singleton
class MistralClient @Inject constructor(
    private val api: MistralApi,
    private val securePrefs: SecurePrefs,
) {
    suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> {
        val apiKey = securePrefs.mistralApiKey
            ?: return NetworkResult.Error("Set your Mistral API key in Settings first.")

        val request = ChatCompletionRequest(
            model = securePrefs.mistralModel,
            messages = listOf(
                ChatMessage(role = "system", content = SONG_QUERY_SYSTEM_PROMPT.trim()),
                ChatMessage(role = "user", content = userText),
            ),
        )

        return try {
            val response = api.chatCompletions(bearerToken = "Bearer $apiKey", request = request)
            if (!response.isSuccessful) {
                if (response.code() == 429) {
                    return NetworkResult.Error(
                        "Mistral is rate-limiting your API key right now. Wait a bit and try again, " +
                            "or use \"Just search directly instead\" below - it doesn't need Mistral at all.",
                    )
                }
                val body = response.errorBody()?.string()
                return NetworkResult.Error("Mistral request failed (HTTP ${response.code()}): ${body.orEmpty()}")
            }
            val content = response.body()?.choices?.firstOrNull()?.message?.content
                ?: return NetworkResult.Error("Mistral returned no content.")
            val parsed = MistralQueryParser.parse(content)
                ?: return NetworkResult.Error("Couldn't understand Mistral's response. Try rephrasing.")
            NetworkResult.Success(parsed)
        } catch (t: Throwable) {
            NetworkResult.Error("Network error talking to Mistral: ${t.message}", t)
        }
    }

    /** Discovery mode: turn a natural-language request into a list of suggested songs with reasons. */
    suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> {
        val apiKey = securePrefs.mistralApiKey
            ?: return NetworkResult.Error("Set your Mistral API key in Settings first.")

        val request = ChatCompletionRequest(
            model = securePrefs.mistralModel,
            messages = listOf(
                ChatMessage(role = "system", content = DISCOVERY_SYSTEM_PROMPT.trim()),
                ChatMessage(role = "user", content = userText),
            ),
            temperature = 0.7,
        )

        return try {
            val response = api.chatCompletions(bearerToken = "Bearer $apiKey", request = request)
            if (!response.isSuccessful) {
                return NetworkResult.Error(describeHttpError(response.code()))
            }
            val content = response.body()?.choices?.firstOrNull()?.message?.content
                ?: return NetworkResult.Error("Mistral returned no content.")
            val parsed = MistralRecommendationParser.parse(content)
                ?: return NetworkResult.Error("Couldn't understand Mistral's response. Try rephrasing.")
            NetworkResult.Success(parsed)
        } catch (t: Throwable) {
            NetworkResult.Error("Network error talking to Mistral: ${t.message}", t)
        }
    }

    /**
     * Verifies [apiKey] (which may be unsaved) by listing models. Returns the chat-capable model
     * ids on success so Settings can offer them in the model picker.
     */
    suspend fun testKey(apiKey: String): NetworkResult<List<String>> = try {
        val response = api.listModels(bearerToken = "Bearer ${apiKey.trim()}")
        if (!response.isSuccessful) {
            NetworkResult.Error(describeHttpError(response.code()))
        } else {
            val body = response.body()?.string().orEmpty()
            NetworkResult.Success(parseModelIds(body))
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
