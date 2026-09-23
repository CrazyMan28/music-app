package com.crazyman28.musicapp.data.youtube

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.network.AppKtorClient
import com.crazyman28.musicapp.data.settings.SecurePrefs
import io.ktor.client.call.body
import io.ktor.client.request.get
import io.ktor.client.request.parameter
import io.ktor.client.statement.bodyAsText
import io.ktor.http.isSuccess
import kotlinx.serialization.json.Json

private const val YOUTUBE_BASE_URL = "https://www.googleapis.com/"

class YouTubeSearchRepositoryImpl(
    private val securePrefs: SecurePrefs,
) : YouTubeSearchRepository {
    private val client get() = AppKtorClient.instance
    private val lenientJson = Json { ignoreUnknownKeys = true; isLenient = true }

    override suspend fun search(query: String, pageToken: String?): YouTubeSearchOutcome {
        val apiKey = securePrefs.youtubeApiKey ?: return YouTubeSearchOutcome.NoApiKey

        return try {
            val response = client.get("${YOUTUBE_BASE_URL}youtube/v3/search") {
                parameter("q", query)
                parameter("key", apiKey)
                parameter("part", "snippet")
                parameter("type", "video")
                parameter("videoCategoryId", "10")
                parameter("maxResults", 15)
                pageToken?.let { parameter("pageToken", it) }
            }
            if (response.status.isSuccess()) {
                val body = response.body<YouTubeSearchResponse>()
                val candidates = body.items.mapNotNull { it.toCandidate() }
                YouTubeSearchOutcome.Results(candidates, body.nextPageToken)
            } else {
                val errorBody = response.bodyAsText()
                if (isQuotaError(response.status.value, errorBody)) {
                    YouTubeSearchOutcome.QuotaExceeded
                } else {
                    YouTubeSearchOutcome.OtherError("YouTube search failed (HTTP ${response.status.value})")
                }
            }
        } catch (t: Throwable) {
            YouTubeSearchOutcome.OtherError("Network error talking to YouTube: ${t.message}")
        }
    }

    /** Verifies [apiKey] with a cheap call; returns null on success or a human-readable error. */
    override suspend fun testKey(apiKey: String): String? = try {
        val response = client.get("${YOUTUBE_BASE_URL}youtube/v3/videos") {
            parameter("id", "dQw4w9WgXcQ")
            parameter("key", apiKey)
            parameter("part", "id")
        }
        when {
            response.status.isSuccess() -> null
            isQuotaError(response.status.value, response.bodyAsText()) -> "Key works, but today's quota is used up."
            response.status.value == 400 || response.status.value == 403 ->
                "Key was rejected (HTTP ${response.status.value}). Check it and that YouTube Data API v3 is enabled."
            else -> "YouTube returned HTTP ${response.status.value}."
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
