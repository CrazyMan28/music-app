package com.crazyman28.musicapp.data.ranking

import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery

/**
 * Kotlin port of kizek-edit-agent's MusicPicker::rank heuristic, generalized from
 * phonk-specific genre words to neutral "this is probably the real track" signals.
 */
object CandidateRanker {

    private val GOOD_PHRASES = listOf("official audio", "official video", "official music video")
    private val BAD_WORDS = listOf(
        "reaction", "tutorial", "how to", "interview", "podcast", "lyrics video",
        "lyric video", "1 hour", "10 hours", "full album", "playlist", "type beat",
        "compilation", "megamix", "nonstop", "songs 20",
    )
    private const val COMPILATION_PENALTY = -3.0
    private const val COVER_PENALTY = -0.5
    private const val BAD_WORD_PENALTY = -2.0
    private const val GOOD_PHRASE_BONUS = 0.5
    private const val CHANNEL_MATCH_BONUS = 1.5
    private const val TOKEN_MATCH_BONUS = 1.0

    /** Ranks candidates highest-first. Falls back to the original order if nothing scores above zero. */
    fun rank(candidates: List<SongCandidate>, query: SongQuery): List<SongCandidate> {
        if (candidates.isEmpty()) return candidates

        val tokens = tokenize("${query.title} ${query.artist}")
        val scored = candidates.map { it.copy(score = score(it, tokens, query.artist)) }
        val sorted = scored.sortedByDescending { it.score }

        return if (sorted.first().score <= 0.0) {
            // Nothing scored well - fall back to the API's own relevance order (first result).
            scored
        } else {
            sorted
        }
    }

    private fun score(candidate: SongCandidate, queryTokens: Set<String>, artist: String): Double {
        val titleLower = candidate.title.lowercase()
        val channelLower = candidate.channelName.lowercase()

        var score = 0.0

        val titleTokens = tokenize(candidate.title)
        score += queryTokens.count { it in titleTokens } * TOKEN_MATCH_BONUS

        if (GOOD_PHRASES.any { titleLower.contains(it) }) {
            score += GOOD_PHRASE_BONUS
        }

        val artistTokens = tokenize(artist)
        if (artistTokens.isNotEmpty() && artistTokens.any { channelLower.contains(it) }) {
            score += CHANNEL_MATCH_BONUS
        }

        if (titleLower.contains("cover")) {
            score += COVER_PENALTY
        }

        BAD_WORDS.forEach { bad ->
            if (titleLower.contains(bad)) {
                score += BAD_WORD_PENALTY
            }
        }

        // Compilations are never "the song" the user wanted, even when every word matches.
        if (JunkFilter.isLikelyCompilation(candidate)) {
            score += COMPILATION_PENALTY
        }

        return score
    }

    private fun tokenize(text: String): Set<String> =
        text.lowercase()
            .split(Regex("[^a-z0-9]+"))
            .filter { it.length > 2 }
            .toSet()
}
