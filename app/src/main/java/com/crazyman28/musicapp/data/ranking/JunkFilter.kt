package com.crazyman28.musicapp.data.ranking

import com.crazyman28.musicapp.data.model.SongCandidate

object JunkFilter {
    /** No legitimate single-song upload runs this long; drop compilations/podcasts/streams outright. */
    private const val MAX_DURATION_SEC = 20 * 60L

    /** "Mix" uploads longer than this are DJ sets / compilations, not a single track. */
    private const val MAX_SINGLE_MIX_SEC = 8 * 60L

    // "20 PHONK/FUNK SONGS", "TOP 50 HITS", "10 best tracks"
    private val numberedCollection = Regex("""\b\d{1,3}\+?\b[^|()\[\]]{0,40}?\b(songs|tracks|hits|phonks)\b""", RegexOption.IGNORE_CASE)
    // "phonk songs 2025", "best hits of 2024"
    private val yearCollection = Regex("""\b(songs|tracks|hits)\b\s*(of\s+)?(19|20)\d\d\b""", RegexOption.IGNORE_CASE)
    private val collectionWords = Regex(
        """\b(playlist|compilation|megamix|mega mix|nonstop|non-stop|full album|best of|mixtape|mashup mix|dj set)\b""",
        RegexOption.IGNORE_CASE,
    )
    // "1 hour", "2 hours of", "30 minutes"
    private val longForm = Regex("""\b\d+\s*(hours?|hrs?|minutes|mins)\b""", RegexOption.IGNORE_CASE)
    private val standaloneMix = Regex("""(?<![a-z])mix\b""", RegexOption.IGNORE_CASE) // "phonk mix", not "remix"

    /**
     * True when an upload is a compilation/mix of many songs rather than one song. Downloading one
     * of these produces a single long file that plays as one "song".
     */
    fun isLikelyCompilation(candidate: SongCandidate): Boolean {
        val title = candidate.title
        val duration = candidate.durationSec
        if (duration != null && duration > MAX_DURATION_SEC) return true
        if (numberedCollection.containsMatchIn(title)) return true
        if (yearCollection.containsMatchIn(title)) return true
        if (collectionWords.containsMatchIn(title)) return true
        if (longForm.containsMatchIn(title)) return true
        if (standaloneMix.containsMatchIn(title) && (duration == null || duration > MAX_SINGLE_MIX_SEC)) return true
        return false
    }

    fun dropObviousJunk(candidates: List<SongCandidate>): List<SongCandidate> =
        candidates.filterNot(::isLikelyCompilation)
}
