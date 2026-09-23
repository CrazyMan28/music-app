package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.model.SearchCursor
import com.crazyman28.musicapp.data.model.SearchPage
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.newpipe.NewPipeSearchSource
import com.crazyman28.musicapp.data.ranking.CandidateRanker
import com.crazyman28.musicapp.data.ranking.JunkFilter
import com.crazyman28.musicapp.data.youtube.YouTubeSearchOutcome
import com.crazyman28.musicapp.data.youtube.YouTubeSearchRepository
import com.crazyman28.musicapp.util.NetworkResult
import org.schabi.newpipe.extractor.Page

class SongSearchRepositoryImpl(
    private val youTubeSearchRepository: YouTubeSearchRepository,
    private val newPipeSearchSource: NewPipeSearchSource,
) : SongSearchRepository {

    override suspend fun search(
        query: SongQuery,
        onDeviceOnly: Boolean,
        maxResults: Int,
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

    override suspend fun searchPage(query: String, cursor: SearchCursor?): NetworkResult<SearchPage> {
        val songQuery = SongQuery(title = query, artist = "", alternates = emptyList(), searchQuery = query)
        val collected = mutableListOf<SongCandidate>()
        var next: SearchCursor? = cursor
        var first = cursor == null
        var pages = 0
        while (pages < MAX_AUTO_PAGES && (first || next != null)) {
            val result = fetchPage(query, if (first) null else next)
            first = false
            pages++
            when (result) {
                is NetworkResult.Error -> return if (collected.isEmpty()) result else NetworkResult.Success(SearchPage(collected, next))
                is NetworkResult.Success -> {
                    val (raw, nextCursor) = result.data
                    next = nextCursor
                    val songs = JunkFilter.dropObviousJunk(raw)
                    collected += CandidateRanker.rank(songs, songQuery).filterNot { c -> collected.any { it.videoId == c.videoId } }
                }
                NetworkResult.Loading -> Unit
            }
            if (collected.size >= MIN_SONGS_PER_PAGE) break
        }
        return NetworkResult.Success(SearchPage(collected, next))
    }

    private suspend fun fetchPage(query: String, cursor: SearchCursor?): NetworkResult<Pair<List<SongCandidate>, SearchCursor?>> {
        val continueWithNewPipe = cursor?.newPipePage != null
        if (!continueWithNewPipe) {
            val outcome = youTubeSearchRepository.search(query, cursor?.youtubePageToken)
            if (outcome is YouTubeSearchOutcome.Results) {
                val next = outcome.nextPageToken?.let { SearchCursor(query, youtubePageToken = it) }
                return NetworkResult.Success(outcome.candidates to next)
            }
        }
        return try {
            val (items, nextPage) = newPipeSearchSource.searchPage(query, cursor?.newPipePage as? Page)
            NetworkResult.Success(items to nextPage?.let { SearchCursor(query, newPipePage = it) })
        } catch (t: Throwable) {
            NetworkResult.Error("Search failed: ${t.message}", t)
        }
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

    private companion object {
        private const val MIN_SONGS_PER_PAGE = 8
        private const val MAX_AUTO_PAGES = 3
    }
}
