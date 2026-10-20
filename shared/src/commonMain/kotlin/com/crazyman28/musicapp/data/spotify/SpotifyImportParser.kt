package com.crazyman28.musicapp.data.spotify

import java.io.ByteArrayInputStream
import java.io.File
import java.net.URLDecoder
import java.util.zip.ZipFile
import java.util.zip.ZipInputStream
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.longOrNull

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
 * - listening history (`StreamingHistory_music_*.json`, or the "Extended streaming history"
 *   export's `Streaming_History_Audio_*.json`) - only used when the upload has no playlists or
 *   Liked Songs, since the extended-history ZIP is also called `my_spotify_data.zip`
 *
 * Files are recognized by their content rather than their name, and anything unrecognized
 * (account info, ...) is skipped.
 */
object SpotifyImportParser {

    const val LIKED_SONGS_PLAYLIST_NAME = "Liked Songs (Spotify)"
    const val MOST_PLAYED_PLAYLIST_NAME = "Most played (Spotify)"

    /** Plays shorter than this are skips, not listens. */
    private const val MIN_PLAY_MS = 30_000L
    private const val MAX_HISTORY_TRACKS = 500
    private const val MAX_NESTED_ZIP_DEPTH = 2

    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    fun parse(fileName: String, bytes: ByteArray): List<ImportedPlaylist> {
        val history = mutableListOf<HistoryPlay>()
        val playlists = parseAny(fileName, bytes, history, depth = 0)
        val merged = mergeByName(playlists)
        if (merged.isNotEmpty()) return merged
        return mergeByName(listOfNotNull(mostPlayed(history)))
    }

    private fun parseAny(fileName: String, bytes: ByteArray, history: MutableList<HistoryPlay>, depth: Int): List<ImportedPlaylist> =
        if (isZip(bytes)) {
            if (depth > MAX_NESTED_ZIP_DEPTH) emptyList() else parseZip(bytes, history, depth)
        } else {
            parseFile(fileName, bytes, history)
        }

    private fun isZip(bytes: ByteArray): Boolean =
        bytes.size >= 4 && bytes[0] == 'P'.code.toByte() && bytes[1] == 'K'.code.toByte() &&
            bytes[2].toInt() == 3 && bytes[3].toInt() == 4

    private fun parseZip(bytes: ByteArray, history: MutableList<HistoryPlay>, depth: Int): List<ImportedPlaylist> {
        // ZipInputStream can't read some ZIPs (e.g. stored entries with data descriptors, as some
        // phone file managers and browsers write them); ZipFile reads the central directory instead.
        val entries = runCatching { readZipStreaming(bytes) }.getOrNull()
            ?.takeIf { it.isNotEmpty() }
            ?: runCatching { readZipFile(bytes) }.getOrDefault(emptyList())
        return entries.flatMap { (name, content) ->
            runCatching { parseAny(name, content, history, depth + 1) }.getOrDefault(emptyList())
        }
    }

    private fun isWanted(path: String, isDirectory: Boolean): Boolean {
        val name = path.substringAfterLast('/')
        val lower = name.lowercase()
        // macOS adds "__MACOSX/._Playlist1.json" resource forks - skip those.
        return !isDirectory && !name.startsWith("._") &&
            (lower.endsWith(".json") || lower.endsWith(".csv") || lower.endsWith(".zip"))
    }

    private fun readZipStreaming(bytes: ByteArray): List<Pair<String, ByteArray>> {
        val result = mutableListOf<Pair<String, ByteArray>>()
        ZipInputStream(ByteArrayInputStream(bytes)).use { zip ->
            while (true) {
                val entry = zip.nextEntry ?: break
                if (isWanted(entry.name, entry.isDirectory)) {
                    result += entry.name.substringAfterLast('/') to zip.readBytes()
                }
            }
        }
        return result
    }

    private fun readZipFile(bytes: ByteArray): List<Pair<String, ByteArray>> {
        val temp = File.createTempFile("spotify_import", ".zip")
        try {
            temp.writeBytes(bytes)
            ZipFile(temp).use { zip ->
                return zip.entries().toList()
                    .filter { isWanted(it.name, it.isDirectory) }
                    .map { entry -> entry.name.substringAfterLast('/') to zip.getInputStream(entry).use { it.readBytes() } }
            }
        } finally {
            temp.delete()
        }
    }

    private fun parseFile(fileName: String, bytes: ByteArray, history: MutableList<HistoryPlay>): List<ImportedPlaylist> {
        // Strip a UTF-8 BOM; some CSV exporters add one.
        val text = bytes.toString(Charsets.UTF_8).removePrefix("\uFEFF")
        val trimmed = text.trimStart()
        return if (trimmed.startsWith("{") || trimmed.startsWith("[")) {
            parseJson(trimmed, history)
        } else {
            parseCsv(fileName, text)
        }
    }

    // --- JSON (Spotify "Download your data") ---

    private fun parseJson(text: String, history: MutableList<HistoryPlay>): List<ImportedPlaylist> {
        val element = runCatching { json.parseToJsonElement(text) }.getOrNull() ?: return emptyList()
        if (element is JsonArray) {
            history += element.mapNotNull { (it as? JsonObject)?.let(::parseHistoryPlay) }
            return emptyList()
        }
        val root = element as? JsonObject ?: return emptyList()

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

    private data class HistoryPlay(val track: ImportedTrack, val msPlayed: Long)

    /**
     * One listen from streaming history. Account data: {"trackName", "artistName", "msPlayed"};
     * extended history: {"master_metadata_track_name", "master_metadata_album_artist_name",
     * "master_metadata_album_album_name", "ms_played"} (null names for podcasts).
     */
    private fun parseHistoryPlay(obj: JsonObject): HistoryPlay? {
        val t = if ("master_metadata_track_name" in obj) {
            track(
                title = obj.string("master_metadata_track_name"),
                artist = obj.string("master_metadata_album_artist_name"),
                album = obj.string("master_metadata_album_album_name"),
            )
        } else {
            track(title = obj.string("trackName"), artist = obj.string("artistName"), album = "")
        } ?: return null
        val ms = (obj["ms_played"] as? JsonPrimitive)?.longOrNull
            ?: (obj["msPlayed"] as? JsonPrimitive)?.longOrNull
            ?: 0L
        return HistoryPlay(t, ms)
    }

    /** The most-listened songs in the history, most played first. */
    private fun mostPlayed(history: List<HistoryPlay>): ImportedPlaylist? {
        val counts = LinkedHashMap<String, Pair<ImportedTrack, Int>>()
        for (play in history) {
            if (play.msPlayed in 1 until MIN_PLAY_MS) continue
            val key = "${play.track.title.lowercase()}|${play.track.artist.lowercase()}"
            val (t, n) = counts[key] ?: (play.track to 0)
            counts[key] = t to n + 1
        }
        if (counts.isEmpty()) return null
        val tracks = counts.values.sortedByDescending { it.second }.take(MAX_HISTORY_TRACKS).map { it.first }
        return ImportedPlaylist(MOST_PLAYED_PLAYLIST_NAME, tracks)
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
