package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.model.SongAlternate
import com.crazyman28.musicapp.data.model.SongQuery
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject

import kotlinx.serialization.json.jsonPrimitive

/**
 * Parses Mistral's JSON-mode response into a [SongQuery], mirroring EditPlanner::parsePlan's
 * robustness in the Laravel backend: try strict JSON first, then fall back to slicing out the
 * outermost {...} block if the model wrapped it in prose, and reject anything with a blank title.
 */
object MistralQueryParser {

    private val lenientJson = Json { ignoreUnknownKeys = true; isLenient = true }

    fun parse(raw: String): SongQuery? {
        val jsonText = raw.trim()
        val obj = runCatching { lenientJson.parseToJsonElement(jsonText).jsonObject }
            .getOrNull()
            ?: sliceOuterBraces(jsonText)?.let { sliced ->
                runCatching { lenientJson.parseToJsonElement(sliced).jsonObject }.getOrNull()
            }
            ?: return null

        val title = obj.stringOrNull("title")?.trim().orEmpty()
        if (title.isBlank()) return null

        val artist = obj.stringOrNull("artist")?.trim().orEmpty()
        val searchQuery = obj.stringOrNull("search_query")?.trim()
            ?.takeIf { it.isNotBlank() }
            ?: listOf(title, artist).filter { it.isNotBlank() }.joinToString(" ")

        val alternates = obj["alternates"]?.let { parseAlternates(it) }.orEmpty().take(3)

        return SongQuery(
            title = title,
            artist = artist,
            alternates = alternates,
            searchQuery = searchQuery,
        )
    }

    private fun parseAlternates(element: JsonElement): List<SongAlternate> {
        val array: JsonArray = when (element) {
            is JsonArray -> element
            is JsonPrimitive -> {
                // Model returned a bare string instead of an array - coerce into a single alternate.
                val text = element.contentOrNull?.trim().orEmpty()
                return if (text.isBlank()) emptyList() else listOf(SongAlternate(title = text, artist = ""))
            }
            else -> return emptyList()
        }
        return array.mapNotNull { entry ->
            val entryObj = entry as? JsonObject ?: return@mapNotNull null
            val t = entryObj.stringOrNull("title")?.trim().orEmpty()
            if (t.isBlank()) return@mapNotNull null
            SongAlternate(title = t, artist = entryObj.stringOrNull("artist")?.trim().orEmpty())
        }
    }

    private fun JsonObject.stringOrNull(key: String): String? =
        (this[key] as? JsonPrimitive)?.contentOrNull

    private fun sliceOuterBraces(text: String): String? {
        val start = text.indexOf('{')
        val end = text.lastIndexOf('}')
        if (start < 0 || end <= start) return null
        return text.substring(start, end + 1)
    }
}
