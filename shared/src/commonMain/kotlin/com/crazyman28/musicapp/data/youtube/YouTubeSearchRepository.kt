package com.crazyman28.musicapp.data.youtube

import com.crazyman28.musicapp.data.model.SongCandidate

sealed class YouTubeSearchOutcome {
    data class Results(val candidates: List<SongCandidate>, val nextPageToken: String? = null) : YouTubeSearchOutcome()
    data object QuotaExceeded : YouTubeSearchOutcome()
    data object NoApiKey : YouTubeSearchOutcome()
    data class OtherError(val message: String) : YouTubeSearchOutcome()
}

/** Searches the YouTube Data API. Concrete implementation lives in jvmCommonMain (uses Ktor). */
interface YouTubeSearchRepository {
    suspend fun search(query: String, pageToken: String? = null): YouTubeSearchOutcome

    /** Verifies [apiKey] with a cheap call; returns null on success or a human-readable error. */
    suspend fun testKey(apiKey: String): String?
}
