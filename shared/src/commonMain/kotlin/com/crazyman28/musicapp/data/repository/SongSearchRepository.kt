package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.model.SearchCursor
import com.crazyman28.musicapp.data.model.SearchPage
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.util.NetworkResult

/** Searches YouTube (Data API, falling back to on-device extraction) for song candidates. The
 * concrete implementation lives in jvmCommonMain (it wraps NewPipeExtractor, a plain JVM library
 * with no Kotlin Multiplatform artifact of its own). */
interface SongSearchRepository {
    /**
     * Tries the primary query, then broadens through [SongQuery.fallbackQueries] if empty.
     * [onDeviceOnly] skips the YouTube Data API (bulk imports would burn its daily quota).
     * [maxResults] caps the ranked list (e.g. 1 when only the best match is needed).
     */
    suspend fun search(
        query: SongQuery,
        onDeviceOnly: Boolean = false,
        maxResults: Int = MAX_RESULTS,
    ): NetworkResult<List<SongCandidate>>

    /**
     * Paged free-text search for the Search screen. [cursor] null starts a new search.
     */
    suspend fun searchPage(query: String, cursor: SearchCursor? = null): NetworkResult<SearchPage>

    companion object {
        const val MAX_RESULTS = 20
    }
}
