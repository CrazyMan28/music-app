package com.crazyman28.musicapp.data.ranking

import com.crazyman28.musicapp.data.model.SongCandidate

object JunkFilter {
    /** No legitimate single-song upload runs this long; drop compilations/podcasts/streams outright. */
    private const val MAX_DURATION_SEC = 20 * 60L

    fun dropObviousJunk(candidates: List<SongCandidate>): List<SongCandidate> =
        candidates.filter { candidate ->
            val duration = candidate.durationSec
            duration == null || duration <= MAX_DURATION_SEC
        }
}
