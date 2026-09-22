package com.crazyman28.musicapp.data.youtube

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.settings.SecurePrefs
import kotlinx.serialization.json.Json
import javax.inject.Inject
import javax.inject.Singleton

sealed class YouTubeSearchOutcome {
    data class Results(val candidates: List<SongCandidate>) : YouTubeSearchOutcome()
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

    suspend fun search(query: String): YouTubeSearchOutcome {
        val apiKey = securePrefs.youtubeApiKey ?: return YouTubeSearchOutcome.NoApiKey

        return try {
            val response = api.search(query = query, apiKey = apiKey)
            if (response.isSuccessful) {
                val items = response.body()?.items.orEmpty()
                val candidates = items.mapNotNull { it.toCandidate() }
                YouTubeSearchOutcome.Results(candidates)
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
