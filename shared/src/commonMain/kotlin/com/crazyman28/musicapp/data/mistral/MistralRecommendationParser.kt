package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongRecommendation
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject

/**
 * Parses the discovery-mode JSON (`{"summary": ..., "songs": [{title, artist, reason}]}`) with
 * the same leniency as [MistralQueryParser]: strict parse first, then the outermost {...} slice.
 * Entries without a title are dropped and duplicates collapsed.
 */
object MistralRecommendationParser {

    private val lenientJson = Json { ignoreUnknownKeys = true; isLenient = true }

    const val MAX_SONGS = 10

    fun parse(raw: String): AiRecommendations? {
        val text = raw.trim()
        val obj = runCatching { lenientJson.parseToJsonElement(text).jsonObject }.getOrNull()
            ?: slice(text)?.let { runCatching { lenientJson.parseToJsonElement(it).jsonObject }.getOrNull() }
            ?: return salvage(text)

        val songsElement = obj["songs"] ?: obj["recommendations"] ?: obj["tracks"]
        return build(obj.string("summary"), (songsElement as? JsonArray).orEmpty())
    }

    /**
     * Last resort for answers cut off mid-JSON (small on-device models hit their token limit):
     * keep every complete `{"title": ...}` object that made it out.
     */
    private fun salvage(text: String): AiRecommendations? {
        val entries = songObject.findAll(text).mapNotNull { m ->
            runCatching { lenientJson.parseToJsonElement(m.value).jsonObject }.getOrNull()
        }.toList()
        val summary = summaryField.find(text)?.groupValues?.get(1)
            ?.let { runCatching { lenientJson.decodeFromString<String>("\"$it\"") }.getOrDefault(it) }
        return build(summary, entries)
    }

    private fun build(summary: String?, entries: List<kotlinx.serialization.json.JsonElement>): AiRecommendations? {
        val songs = entries.mapNotNull { entry ->
            val e = entry as? JsonObject ?: return@mapNotNull null
            val title = e.string("title")?.trim().orEmpty()
            if (title.isBlank()) return@mapNotNull null
            SongRecommendation(
                title = title,
                artist = e.string("artist")?.trim().orEmpty(),
                reason = (e.string("reason") ?: e.string("why"))?.trim().orEmpty(),
            )
        }
            .distinctBy { "${it.title.lowercase()}|${it.artist.lowercase()}" }
            .take(MAX_SONGS)

        if (songs.isEmpty()) return null
        return AiRecommendations(summary = summary?.trim().orEmpty(), songs = songs)
    }

    private val songObject = Regex("""\{[^{}]*"title"[^{}]*\}""")
    private val summaryField = Regex(""""summary"\s*:\s*"((?:[^"\\]|\\.)*)"""")

    private fun JsonObject.string(key: String): String? = (this[key] as? JsonPrimitive)?.contentOrNull

    private fun slice(text: String): String? {
        val start = text.indexOf('{')
        val end = text.lastIndexOf('}')
        return if (start in 0 until end) text.substring(start, end + 1) else null
    }
}
