package com.crazyman28.musicapp.data.spotify

import java.io.BufferedInputStream
import java.io.ByteArrayInputStream
import java.io.EOFException
import java.io.File
import java.io.FilterInputStream
import java.io.InputStream
import java.io.InputStreamReader
import java.io.Reader
import java.net.URLDecoder
import java.util.zip.ZipException
import java.util.zip.ZipFile
import java.util.zip.ZipInputStream
import kotlinx.serialization.SerialName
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

/** What [SpotifyImportParser.parseWithReport] found, plus what it looked at - shown to the user when nothing imports. */
data class SpotifyParseReport(
    val playlists: List<ImportedPlaylist>,
    val filesSeen: List<String>,
    val problems: List<String>,
) {
    /** One line for the "no songs found" error, so a failed upload says what was actually in it. */
    fun describe(): String = buildString {
        if (filesSeen.isEmpty()) {
            append("The file had no .json or .csv files in it.")
        } else {
            append("Looked at: ")
            append(filesSeen.take(MAX_LISTED).joinToString(", "))
            if (filesSeen.size > MAX_LISTED) append(" (+${filesSeen.size - MAX_LISTED} more)")
            append('.')
        }
        if (problems.isNotEmpty()) {
            append(" Problems: ")
            append(problems.take(MAX_LISTED).joinToString("; "))
            append('.')
        }
    }

    private companion object {
        const val MAX_LISTED = 6
    }
}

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
 * (account info, ...) is skipped. ZIP entries are read one at a time and history arrays are
 * read one play at a time, so a multi-hundred-MB history export doesn't run a phone out of memory.
 */
object SpotifyImportParser {

    const val LIKED_SONGS_PLAYLIST_NAME = "Liked Songs (Spotify)"
    const val MOST_PLAYED_PLAYLIST_NAME = "Most played (Spotify)"

    /** Plays shorter than this are skips, not listens. */
    private const val MIN_PLAY_MS = 30_000L
    private const val MAX_HISTORY_TRACKS = 500
    private const val MAX_NESTED_ZIP_DEPTH = 2

    private val json = Json { ignoreUnknownKeys = true; isLenient = true; coerceInputValues = true }

    fun parse(fileName: String, bytes: ByteArray): List<ImportedPlaylist> = parseWithReport(fileName, bytes).playlists

    fun parseWithReport(fileName: String, bytes: ByteArray): SpotifyParseReport {
        val collector = Collector()
        try {
            collector.readEntry(fileName, ByteArrayInputStream(bytes), depth = 0)
        } catch (t: Throwable) {
            collector.problems += "$fileName: ${t.label()}"
        }
        val merged = mergeByName(collector.playlists)
        val playlists = if (merged.isNotEmpty()) merged else mergeByName(listOfNotNull(collector.mostPlayed()))
        return SpotifyParseReport(playlists, collector.filesSeen, collector.problems)
    }

    private fun Throwable.label(): String = when (this) {
        is OutOfMemoryError -> "too big to read"
        else -> this::class.simpleName + (message?.let { ": " + it.take(80) } ?: "")
    }

    private class Collector {
        val playlists = mutableListOf<ImportedPlaylist>()
        val filesSeen = mutableListOf<String>()
        val problems = mutableListOf<String>()

        /** "title|artist" -> track and number of real listens. */
        private val historyCounts = LinkedHashMap<String, Pair<ImportedTrack, Int>>()

        fun addAll(other: Collector) {
            playlists += other.playlists
            filesSeen += other.filesSeen
            problems += other.problems
            for ((key, value) in other.historyCounts) {
                val (t, n) = historyCounts[key] ?: (value.first to 0)
                historyCounts[key] = t to n + value.second
            }
        }

        fun addPlay(track: ImportedTrack, msPlayed: Long) {
            if (msPlayed in 1 until MIN_PLAY_MS) return
            val key = "${track.title.lowercase()}|${track.artist.lowercase()}"
            val (t, n) = historyCounts[key] ?: (track to 0)
            historyCounts[key] = t to n + 1
        }

        /** The most-listened songs in the history, most played first. */
        fun mostPlayed(): ImportedPlaylist? {
            if (historyCounts.isEmpty()) return null
            val tracks = historyCounts.values.sortedByDescending { it.second }.take(MAX_HISTORY_TRACKS).map { it.first }
            return ImportedPlaylist(MOST_PLAYED_PLAYLIST_NAME, tracks)
        }

        /** Reads one file (or ZIP) from [input], recognizing it by content. */
        fun readEntry(fileName: String, input: InputStream, depth: Int) {
            val buffered = BufferedInputStream(input, 64 * 1024)
            when (peekKind(buffered)) {
                Kind.ZIP -> if (depth <= MAX_NESTED_ZIP_DEPTH) readZip(buffered.readBytes(), depth)
                Kind.JSON_ARRAY -> { filesSeen += fileName; readHistoryArray(fileName, buffered) }
                Kind.JSON_OBJECT -> {
                    filesSeen += fileName
                    playlists += parseJsonObject(buffered.readBytes().toString(Charsets.UTF_8).removePrefix("﻿"))
                }
                Kind.TEXT -> {
                    filesSeen += fileName
                    playlists += parseCsv(fileName, buffered.readBytes().toString(Charsets.UTF_8).removePrefix("﻿"))
                }
                Kind.EMPTY -> Unit
            }
        }

        private fun readZip(bytes: ByteArray, depth: Int) {
            // ZipInputStream can't read some ZIPs (e.g. stored entries with data descriptors, as some
            // phone file managers and browsers write them); ZipFile reads the central directory instead.
            val streamed = Collector()
            val ok = try {
                ZipInputStream(ByteArrayInputStream(bytes)).use { zip ->
                    while (true) {
                        val entry = zip.nextEntry ?: break
                        if (isWanted(entry.name, entry.isDirectory)) streamed.readZipEntry(entry.name, NonClosing(zip), depth)
                    }
                }
                streamed.filesSeen.isNotEmpty()
            } catch (e: ZipException) {
                false
            } catch (e: EOFException) {
                false
            }
            if (ok) {
                addAll(streamed)
                return
            }
            val fromFile = Collector()
            val temp = File.createTempFile("spotify_import", ".zip")
            try {
                temp.writeBytes(bytes)
                ZipFile(temp).use { zip ->
                    for (entry in zip.entries().toList()) {
                        if (isWanted(entry.name, entry.isDirectory)) {
                            zip.getInputStream(entry).use { fromFile.readZipEntry(entry.name, it, depth) }
                        }
                    }
                }
            } catch (t: Throwable) {
                // Neither reader could open it; keep whatever the streaming pass found.
                addAll(streamed)
                problems += "couldn't read the ZIP (${t.label()})"
                return
            } finally {
                temp.delete()
            }
            addAll(fromFile)
        }

        /** One bad file inside the ZIP shouldn't sink the rest; ZIP structure errors go up so the other reader can try. */
        private fun readZipEntry(path: String, input: InputStream, depth: Int) {
            val name = path.substringAfterLast('/')
            try {
                readEntry(name, input, depth + 1)
            } catch (e: ZipException) {
                throw e
            } catch (e: EOFException) {
                throw e
            } catch (t: Throwable) {
                problems += "$name: ${t.label()}"
            }
        }

        /** Streams a JSON array of plays element by element instead of building the whole tree. */
        private fun readHistoryArray(fileName: String, input: InputStream) {
            var bad = 0
            JsonArrayElements(InputStreamReader(input, Charsets.UTF_8)).forEach { element ->
                val play = runCatching { json.decodeFromString(HistoryEntry.serializer(), element) }.getOrNull()
                if (play == null) {
                    bad++
                    return@forEach
                }
                val t = if (play.extTrack != null || play.extMs != null) {
                    track(title = play.extTrack.orEmpty(), artist = play.extArtist.orEmpty(), album = play.extAlbum.orEmpty())
                } else {
                    track(title = play.trackName.orEmpty(), artist = play.artistName.orEmpty(), album = "")
                } ?: return@forEach
                addPlay(t, play.extMs ?: play.msPlayed ?: 0L)
            }
            if (bad > 0) problems += "$fileName: $bad unreadable entries"
        }
    }

    /**
     * One listen from streaming history. Account data: {"trackName", "artistName", "msPlayed"};
     * extended history: {"master_metadata_track_name", "master_metadata_album_artist_name",
     * "master_metadata_album_album_name", "ms_played"} (null names for podcasts).
     */
    @Serializable
    private class HistoryEntry(
        @SerialName("master_metadata_track_name") val extTrack: String? = null,
        @SerialName("master_metadata_album_artist_name") val extArtist: String? = null,
        @SerialName("master_metadata_album_album_name") val extAlbum: String? = null,
        @SerialName("ms_played") val extMs: Long? = null,
        val trackName: String? = null,
        val artistName: String? = null,
        val msPlayed: Long? = null,
    )

    private enum class Kind { ZIP, JSON_ARRAY, JSON_OBJECT, TEXT, EMPTY }

    /** Looks at the first meaningful bytes without consuming them. */
    private fun peekKind(input: BufferedInputStream): Kind {
        input.mark(1024)
        try {
            val head = ByteArray(1024)
            var n = 0
            while (n < head.size) {
                val r = input.read(head, n, head.size - n)
                if (r < 0) break
                n += r
            }
            if (n == 0) return Kind.EMPTY
            if (n >= 4 && head[0] == 'P'.code.toByte() && head[1] == 'K'.code.toByte() && head[2].toInt() == 3 && head[3].toInt() == 4) {
                return Kind.ZIP
            }
            var i = 0
            // Skip a UTF-8 BOM and leading whitespace.
            if (n >= 3 && head[0] == 0xEF.toByte() && head[1] == 0xBB.toByte() && head[2] == 0xBF.toByte()) i = 3
            while (i < n && head[i].toInt().toChar().isWhitespace()) i++
            return when (if (i < n) head[i].toInt().toChar() else ' ') {
                '[' -> Kind.JSON_ARRAY
                '{' -> Kind.JSON_OBJECT
                else -> Kind.TEXT
            }
        } finally {
            input.reset()
        }
    }

    private fun isWanted(path: String, isDirectory: Boolean): Boolean {
        val name = path.substringAfterLast('/')
        val lower = name.lowercase()
        // macOS adds "__MACOSX/._Playlist1.json" resource forks - skip those.
        return !isDirectory && !name.startsWith("._") && !path.startsWith("__MACOSX/") &&
            (lower.endsWith(".json") || lower.endsWith(".csv") || lower.endsWith(".zip"))
    }

    /** Lets a reader "close" a ZIP entry stream without closing the whole ZipInputStream. */
    private class NonClosing(input: InputStream) : FilterInputStream(input) {
        override fun close() = Unit
    }

    // --- JSON (Spotify "Download your data") ---

    private fun parseJsonObject(text: String): List<ImportedPlaylist> {
        val root = runCatching { json.parseToJsonElement(text) }.getOrNull() as? JsonObject ?: return emptyList()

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

/**
 * Splits a top-level JSON array into its elements' raw text, one at a time, so a huge array never
 * has to sit in memory as a parsed tree. Only tracks strings and nesting; each element is then
 * decoded on its own.
 */
internal class JsonArrayElements(private val reader: Reader) {
    fun forEach(action: (String) -> Unit) {
        val r = if (reader is java.io.BufferedReader) reader else java.io.BufferedReader(reader, 64 * 1024)
        var depth = 0
        var inString = false
        var escaped = false
        val element = StringBuilder()
        while (true) {
            val code = r.read()
            if (code < 0) break
            val c = code.toChar()
            if (depth == 0) {
                if (c == '[') depth = 1
                continue
            }
            if (inString) {
                element.append(c)
                if (escaped) escaped = false
                else if (c == '\\') escaped = true
                else if (c == '"') inString = false
                continue
            }
            when (c) {
                '"' -> { inString = true; element.append(c) }
                '{', '[' -> { depth++; element.append(c) }
                '}', ']' -> {
                    depth--
                    if (depth == 0) {
                        // End of the outer array.
                        if (element.isNotBlank()) action(element.toString())
                        return
                    }
                    element.append(c)
                }
                ',' -> if (depth == 1) {
                    if (element.isNotBlank()) action(element.toString())
                    element.clear()
                } else {
                    element.append(c)
                }
                else -> element.append(c)
            }
        }
    }
}
