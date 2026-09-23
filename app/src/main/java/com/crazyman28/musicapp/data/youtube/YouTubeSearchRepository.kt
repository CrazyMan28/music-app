package com.crazyman28.musicapp.data.youtube

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.settings.SecurePrefs
import kotlinx.serialization.json.Json
import javax.inject.Inject
import javax.inject.Singleton

sealed class YouTubeSearchOutcome {
    data class Results(val candidates: List<SongCandidate>, val nextPageToken: String? = null) : YouTubeSearchOutcome()
    data object QuotaExceeded : YouTubeSearchOutcome()
    data object NoApiKey : YouTubeSearchOutcome()
    data class OtherError(val message: String) : YouTubeSearchOutcome()
}

@Singleton
class YouTubeSearchRepository @Inject constructor(
    private val api: YouTubeDataApi,
    private val securePrefs: SecurePrefs,
) {
    private val lenientJson = Json { ignoreUnknownKeys = true; isLenient = true }

    suspend fun search(query: String, pageToken: String? = null): YouTubeSearchOutcome {
        val apiKey = securePrefs.youtubeApiKey ?: return YouTubeSearchOutcome.NoApiKey

        return try {
            val response = api.search(query = query, apiKey = apiKey, pageToken = pageToken)
            if (response.isSuccessful) {
                val items = response.body()?.items.orEmpty()
                val candidates = items.mapNotNull { it.toCandidate() }
                YouTubeSearchOutcome.Results(candidates, response.body()?.nextPageToken)
            } else {
                val errorBody = response.errorBody()?.string().orEmpty()
                if (isQuotaError(response.code(), errorBody)) {
                    YouTubeSearchOutcome.QuotaExceeded
                } else {
                    YouTubeSearchOutcome.OtherError("YouTube search failed (HTTP ${response.code()})")
                }
            }
        } catch (t: Throwable) {
            YouTubeSearchOutcome.OtherError("Network error talking to YouTube: ${t.message}")
        }
    }

    /** Verifies [apiKey] with a cheap call; returns null on success or a human-readable error. */
    suspend fun testKey(apiKey: String): String? = try {
        val response = api.videos(id = "dQw4w9WgXcQ", apiKey = apiKey)
        when {
            response.isSuccessful -> null
            isQuotaError(response.code(), response.errorBody()?.string().orEmpty()) -> "Key works, but today's quota is used up."
            response.code() == 400 || response.code() == 403 -> "Key was rejected (HTTP ${response.code()}). Check it and that YouTube Data API v3 is enabled."
            else -> "YouTube returned HTTP ${response.code()}."
        }
    } catch (t: Throwable) {
        "Couldn't reach YouTube: ${t.message}"
    }

    private fun isQuotaError(httpCode: Int, errorBody: String): Boolean {
        if (httpCode != 403) return false
        val parsed = runCatching { lenientJson.decodeFromString(YouTubeErrorResponse.serializer(), errorBody) }
            .getOrNull()
        val reasons = parsed?.error?.errors.orEmpty().mapNotNull { it.reason }
        return reasons.any { it == "quotaExceeded" || it == "dailyLimitExceeded" } ||
            errorBody.contains("quotaExceeded", ignoreCase = true) ||
            errorBody.contains("dailyLimitExceeded", ignoreCase = true)
    }

    private fun YouTubeSearchResponse.Item.toCandidate(): SongCandidate? {
        val videoId = id?.videoId ?: return null
        val title = snippet?.title ?: return null
        return SongCandidate(
            videoId = videoId,
            title = title,
            channelName = snippet.channelTitle.orEmpty(),
            durationSec = null, // Data API search endpoint doesn't return duration; ranker treats unknown as "keep".
            thumbnailUrl = snippet.thumbnails?.medium?.url ?: snippet.thumbnails?.default?.url,
            source = CandidateSource.YOUTUBE_API,
        )
    }
}
