package com.crazyman28.musicapp.data.spotify

import java.io.ByteArrayInputStream
import java.net.URLDecoder
import java.util.zip.ZipInputStream
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull

@Serializable
data class ImportedTrack(
    val title: String,
    val artist: String,
    val album: String = "",
)

@Serializable
data class ImportedPlaylist(
    val name: String,
    val tracks: List<ImportedTrack>,
)

/**
 * Turns whatever the user uploads into playlists of (title, artist) pairs. Accepted:
 * - the ZIP from Spotify's "Download your data" (account data), or the files inside it:
 *   `Playlist1.json` ({"playlists": [...]}) and `YourLibrary.json` (Liked Songs)
 * - a playlist CSV from Exportify or TuneMyMusic
 *
 * Files are recognized by their content rather than their name, and anything unrecognized
 * (streaming history, account info, ...) is skipped.
 */
object SpotifyImportParser {

    const val LIKED_SONGS_PLAYLIST_NAME = "Liked Songs (Spotify)"

    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    fun parse(fileName: String, bytes: ByteArray): List<ImportedPlaylist> {
        val playlists = if (isZip(bytes)) parseZip(bytes) else parseFile(fileName, bytes)
        return mergeByName(playlists)
    }

    private fun isZip(bytes: ByteArray): Boolean =
        bytes.size >= 4 && bytes[0] == 'P'.code.toByte() && bytes[1] == 'K'.code.toByte() &&
            bytes[2].toInt() == 3 && bytes[3].toInt() == 4

    private fun parseZip(bytes: ByteArray): List<ImportedPlaylist> {
        val result = mutableListOf<ImportedPlaylist>()
        ZipInputStream(ByteArrayInputStream(bytes)).use { zip ->
            while (true) {
                val entry = zip.nextEntry ?: break
                val name = entry.name.substringAfterLast('/')
                val lower = name.lowercase()
                // macOS adds "__MACOSX/._Playlist1.json" resource forks - skip those.
                if (!entry.isDirectory && !name.startsWith("._") && (lower.endsWith(".json") || lower.endsWith(".csv"))) {
                    result += parseFile(name, zip.readBytes())
                }
            }
        }
        return result
    }

    private fun parseFile(fileName: String, bytes: ByteArray): List<ImportedPlaylist> {
        // Strip a UTF-8 BOM; some CSV exporters add one.
        val text = bytes.toString(Charsets.UTF_8).removePrefix("\uFEFF")
        val trimmed = text.trimStart()
        return if (trimmed.startsWith("{") || trimmed.startsWith("[")) {
            parseJson(trimmed)
        } else {
            parseCsv(fileName, text)
        }
    }

    // --- JSON (Spotify "Download your data") ---

    private fun parseJson(text: String): List<ImportedPlaylist> {
        val root = runCatching { json.parseToJsonElement(text) }.getOrNull() as? JsonObject
            ?: return emptyList()

        // Playlist1.json: {"playlists": [{"name": ..., "items": [{"track": {...}}]}]}
        (root["playlists"] as? JsonArray)?.let { array ->
            return array.mapNotNull { (it as? JsonObject)?.let(::parseDataExportPlaylist) }
        }
        // A single playlist object.
        if (root["name"] is JsonPrimitive && root["items"] is JsonArray) {
            return listOfNotNull(parseDataExportPlaylist(root))
        }
        // YourLibrary.json: {"tracks": [{"artist": ..., "album": ..., "track": ..., "uri": ...}]}
        (root["tracks"] as? JsonArray)?.let { array ->
            val tracks = array.mapNotNull { element ->
                val obj = element as? JsonObject ?: return@mapNotNull null
                track(title = obj.string("track"), artist = obj.string("artist"), album = obj.string("album"))
            }
            if (tracks.isNotEmpty()) return listOf(ImportedPlaylist(LIKED_SONGS_PLAYLIST_NAME, tracks))
        }
        return emptyList()
    }

    private fun parseDataExportPlaylist(obj: JsonObject): ImportedPlaylist? {
        val name = obj.string("name").ifBlank { "Spotify playlist" }
        val items = obj["items"] as? JsonArray ?: return null
        val tracks = items.mapNotNull { element ->
            val item = element as? JsonObject ?: return@mapNotNull null
            (item["track"] as? JsonObject)?.let { t ->
                track(title = t.string("trackName"), artist = t.string("artistName"), album = t.string("albumName"))
            } ?: (item["localTrack"] as? JsonObject)?.let { parseLocalTrackUri(it.string("uri")) }
        }
        return ImportedPlaylist(name, tracks)
    }

    /** Local files are only exported as "spotify:local:Artist:Album:Title:seconds" (URL-encoded, '+' for spaces). */
    internal fun parseLocalTrackUri(uri: String): ImportedTrack? {
        val parts = uri.split(':')
        if (parts.size < 5 || parts[0] != "spotify" || parts[1] != "local") return null
        fun decode(s: String) = runCatching { URLDecoder.decode(s, "UTF-8") }.getOrDefault(s)
        return track(title = decode(parts[4]), artist = decode(parts[2]), album = decode(parts[3]))
    }

    // --- CSV (Exportify / TuneMyMusic) ---

    private fun parseCsv(fileName: String, text: String): List<ImportedPlaylist> {
        val rows = CsvReader.read(text).filter { row -> row.any { it.isNotBlank() } }
        if (rows.size < 2) return emptyList()
        val header = rows.first().map { it.trim().lowercase() }

        val titleCol = header.indexOfFirst { it == "track name" || it == "track" || it == "title" || it == "song" || it == "name" }
            .takeIf { it >= 0 }
            ?: header.indexOfFirst { ("track" in it || "song" in it || "title" in it) && "uri" !in it && "id" !in it }
        val artistCol = header.indexOfFirst { "artist" in it && "uri" !in it && "id" !in it }
        if (titleCol < 0) return emptyList()
        val albumCol = header.indexOfFirst { "album" in it && "uri" !in it && "id" !in it && "artist" !in it && "date" !in it }
        val playlistCol = header.indexOfFirst { it == "playlist name" || it == "playlist" }

        val defaultName = fileName.substringAfterLast('/').substringBeforeLast('.')
            .replace('_', ' ').trim().ifBlank { "Spotify playlist" }

        val grouped = LinkedHashMap<String, MutableList<ImportedTrack>>()
        for (row in rows.drop(1)) {
            val artist = row.getOrNull(artistCol).orEmpty()
                // Exportify joins several artists with commas; the first one searches best.
                .split(',').first()
            val t = track(title = row.getOrNull(titleCol).orEmpty(), artist = artist, album = row.getOrNull(albumCol).orEmpty())
                ?: continue
            val playlistName = row.getOrNull(playlistCol)?.trim()?.takeIf { it.isNotBlank() } ?: defaultName
            grouped.getOrPut(playlistName) { mutableListOf() } += t
        }
        return grouped.map { (name, tracks) -> ImportedPlaylist(name, tracks) }
    }

    // --- helpers ---

    private fun track(title: String, artist: String, album: String): ImportedTrack? {
        val cleanTitle = title.trim()
        if (cleanTitle.isBlank()) return null
        return ImportedTrack(title = cleanTitle, artist = artist.trim(), album = album.trim())
    }

    private fun JsonObject.string(key: String): String =
        (this[key] as? JsonPrimitive)?.contentOrNull.orEmpty()

    /** Same-named playlists (e.g. split across Playlist1.json / Playlist2.json) are merged; duplicate tracks and empty playlists dropped. */
    private fun mergeByName(playlists: List<ImportedPlaylist>): List<ImportedPlaylist> {
        val merged = LinkedHashMap<String, LinkedHashMap<String, ImportedTrack>>()
        for (playlist in playlists) {
            val tracks = merged.getOrPut(playlist.name) { LinkedHashMap() }
            for (t in playlist.tracks) {
                tracks.putIfAbsent("${t.title.lowercase()}|${t.artist.lowercase()}", t)
            }
        }
        return merged.filterValues { it.isNotEmpty() }.map { (name, tracks) -> ImportedPlaylist(name, tracks.values.toList()) }
    }
}

/** Minimal RFC 4180 CSV reader: quoted fields, doubled quotes, commas and newlines inside quotes. */
internal object CsvReader {
    fun read(text: String): List<List<String>> {
        val rows = mutableListOf<List<String>>()
        var row = mutableListOf<String>()
        val field = StringBuilder()
        var inQuotes = false
        var i = 0
        while (i < text.length) {
            val c = text[i]
            if (inQuotes) {
                if (c == '"') {
                    if (i + 1 < text.length && text[i + 1] == '"') {
                        field.append('"')
                        i++
                    } else {
                        inQuotes = false
                    }
                } else {
                    field.append(c)
                }
            } else {
                when (c) {
                    '"' -> inQuotes = true
                    ',' -> { row += field.toString(); field.clear() }
                    '\r' -> Unit
                    '\n' -> { row += field.toString(); field.clear(); rows += row; row = mutableListOf() }
                    else -> field.append(c)
                }
            }
            i++
        }
        if (field.isNotEmpty() || row.isNotEmpty()) {
            row += field.toString()
            rows += row
        }
        return rows
    }
}
