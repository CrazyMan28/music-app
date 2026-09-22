package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import javax.inject.Inject
import javax.inject.Singleton

private const val SONG_QUERY_SYSTEM_PROMPT = """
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
}
