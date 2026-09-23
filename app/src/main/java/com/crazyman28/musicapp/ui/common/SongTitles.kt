package com.crazyman28.musicapp.ui.common

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.playback.PlaybackUiState

/**
 * Display-only cleanup for song titles that come straight from YouTube, e.g.
 * "The Weeknd - Blinding Lights (Official Audio)" -> "Blinding Lights". The stored title is never
 * changed; this only affects how it's shown.
 *
 * Keeps meaningful qualifiers like "(feat. X)", "(Slowed + Reverb)", "(Live)" or "(Remix)".
 */
object SongTitles {

    // Bracketed groups that only describe the upload, not the song.
    private val noiseGroup = Regex(
        """\s*[(\[]\s*[^()\[\]]*\b(official|video|audio|visuali[sz]er|lyrics?|mv|hd|hq|4k|explicit|color coded)\b[^()\[\]]*[)\]]""",
        RegexOption.IGNORE_CASE,
    )

    // Unbracketed trailing noise: "... Official Music Video", "... | Lyrics", "... - Audio".
    private val trailingNoise = Regex(
        """\s*(?:[|/]\s*[^|/]*$|[-–]\s*(official\s+)?(music\s+)?(video|audio|lyrics?|visuali[sz]er)\s*$|\s+official\s+(music\s+)?(video|audio)\s*$)""",
        RegexOption.IGNORE_CASE,
    )

    private val dashSeparator = Regex("""\s+[-–—]\s+""")

    fun clean(title: String, artist: String = ""): String {
        var t = title.trim()
        if (t.isEmpty()) return title

        t = noiseGroup.replace(t, "")
        t = trailingNoise.replace(t, "")

        // "Artist - Title" -> "Title" when the prefix is (one of) the song's artist(s).
        val parts = t.split(dashSeparator, limit = 2)
        if (parts.size == 2 && parts[1].isNotBlank() && prefixMatchesArtist(parts[0], artist)) {
            t = parts[1]
        }

        t = t.replace(Regex("""\s{2,}"""), " ").trim().trim('-', '–', '|', ' ')
        return t.ifBlank { title.trim() }
    }

    private fun prefixMatchesArtist(prefix: String, artist: String): Boolean {
        if (artist.isBlank()) return false
        val p = normalize(prefix)
        val names = artist.split(',', '&', '/').map(::normalize).filter { it.isNotBlank() } + normalize(artist)
        return names.any { it == p || p.startsWith("$it ") || it.startsWith("$p ") }
    }

    private fun normalize(s: String): String =
        s.lowercase().removeSuffix(" - topic").replace("vevo", "").replace(Regex("""[^\p{L}\p{N} ]"""), "").trim()
}

/** Title as shown in the UI (artist prefix / "Official Video" noise removed). */
val SongEntity.displayTitle: String get() = SongTitles.clean(title, artist)

val PlaybackUiState.displayTitle: String get() = SongTitles.clean(title, artist)
