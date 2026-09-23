package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.newpipe.NewPipeSearchSource
import com.crazyman28.musicapp.data.ranking.CandidateRanker
import com.crazyman28.musicapp.data.ranking.JunkFilter
import com.crazyman28.musicapp.data.youtube.YouTubeSearchOutcome
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepository
import com.crazyman28.musicapp.util.NetworkResult
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class SongSearchRepository @Inject constructor(
    private val youTubeSearchRepository: YouTubeSearchRepository,
    private val newPipeSearchSource: NewPipeSearchSource,
) {
    /**
     * Tries the primary query, then broadens through [SongQuery.fallbackQueries] if empty.
     * [onDeviceOnly] skips the YouTube Data API (bulk imports would burn its daily quota).
     * [maxResults] caps the ranked list (e.g. 1 when only the best match is needed).
     */
    suspend fun search(
        query: SongQuery,
        onDeviceOnly: Boolean = false,
        maxResults: Int = MAX_RESULTS,
    ): NetworkResult<List<SongCandidate>> {
        val queriesToTry = listOf(query.searchQuery) + query.fallbackQueries()

        for (searchText in queriesToTry) {
            if (searchText.isBlank()) continue
            val raw = if (onDeviceOnly) fallbackToNewPipe(searchText) else searchOne(searchText)
            if (raw is NetworkResult.Error) return raw
            val candidates = (raw as? NetworkResult.Success)?.data.orEmpty()
            if (candidates.isNotEmpty()) {
                val filtered = JunkFilter.dropObviousJunk(candidates)
                val ranked = CandidateRanker.rank(filtered.ifEmpty { candidates }, query)
                return NetworkResult.Success(ranked.take(maxResults))
            }
        }
        return NetworkResult.Success(emptyList())
    }

    private suspend fun searchOne(text: String): NetworkResult<List<SongCandidate>> {
        return when (val outcome = youTubeSearchRepository.search(text)) {
            is YouTubeSearchOutcome.Results -> NetworkResult.Success(outcome.candidates)
            is YouTubeSearchOutcome.QuotaExceeded, YouTubeSearchOutcome.NoApiKey -> {
                fallbackToNewPipe(text)
            }
            is YouTubeSearchOutcome.OtherError -> fallbackToNewPipe(text)
        }
    }

    private suspend fun fallbackToNewPipe(text: String): NetworkResult<List<SongCandidate>> {
        return try {
            NetworkResult.Success(newPipeSearchSource.search(text))
        } catch (t: Throwable) {
            NetworkResult.Error("Search failed: ${t.message}", t)
        }
    }

    companion object {
        const val MAX_RESULTS = 20
    }
}
