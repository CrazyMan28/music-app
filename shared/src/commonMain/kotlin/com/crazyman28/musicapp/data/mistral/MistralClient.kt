package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.util.NetworkResult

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

/**
 * Talks to an OpenAI-compatible chat-completions API: Mistral, OpenRouter or a local server
 * (Ollama / LM Studio), whichever Settings > AI provider selects (see [AiEndpoints]). The name is
 * historical - Mistral was the only provider at first. The implementation lives in jvmCommonMain
 * (it uses Ktor's OkHttp engine, shared with NewPipeExtractor/the raw download client).
 */
interface MistralClient {
    suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery>

    /** Discovery mode: turn a natural-language request into a list of suggested songs with reasons. */
    suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations>

    /**
     * Multi-turn chat with optional tools. Returns the assistant message (may include tool_calls).
     * [responseFormat] is omitted so the model can return plain text or tool calls.
     */
    suspend fun chat(
        messages: List<ChatMessage>,
        tools: List<ChatTool>? = null,
    ): NetworkResult<ChatMessage>

    /**
     * Verifies a value the user typed (which may be unsaved) for [provider]: an API key for Mistral
     * and OpenRouter, a server URL for the local server. On success returns the models it can use,
     * best choice first for OpenRouter (free models) and the local server, so Settings can offer them
     * in the model picker.
     */
    suspend fun testConnection(provider: AiProvider, keyOrUrl: String): NetworkResult<AiConnectionInfo>
}

/** What a successful connection test found. */
data class AiConnectionInfo(
    /** Usable model ids, in the order the picker should show them. */
    val models: List<String>,
    /** How many of [models] cost nothing (OpenRouter only; they come first). */
    val freeModelCount: Int? = null,
)
