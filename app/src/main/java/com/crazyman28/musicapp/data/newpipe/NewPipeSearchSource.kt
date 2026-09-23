package com.crazyman28.musicapp.data.newpipe

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.schabi.newpipe.extractor.NewPipe
import org.schabi.newpipe.extractor.Page
import org.schabi.newpipe.extractor.stream.StreamInfoItem

/**
 * Quota-free fallback search: on-device scraping via NewPipeExtractor, used when the YouTube
 * Data API key is missing or its quota is exhausted. Android-native equivalent of the Laravel
 * backend's yt-dlp `ytsearchN:` scrape fallback.
 */
@Singleton
class NewPipeSearchSource @Inject constructor() {

    suspend fun search(query: String): List<SongCandidate> = withContext(Dispatchers.IO) {
        NewPipeInit.ensureInitialized()
        val service = NewPipe.getService(YOUTUBE_SERVICE_NAME)
        val extractor = service.getSearchExtractor(query)
        extractor.fetchPage()
        val items = extractor.initialPage.items

        items.filterIsInstance<StreamInfoItem>().mapNotNull { it.toCandidate() }
    }

    /**
     * One page of results plus an opaque handle for the next page (null when there are no more).
     * [page] null fetches the first page.
     */
    suspend fun searchPage(query: String, page: Page?): Pair<List<SongCandidate>, Page?> = withContext(Dispatchers.IO) {
        NewPipeInit.ensureInitialized()
        val service = NewPipe.getService(YOUTUBE_SERVICE_NAME)
        val extractor = service.getSearchExtractor(query)
        val result = if (page == null) {
            extractor.fetchPage()
            extractor.initialPage
        } else {
            extractor.getPage(page)
        }
        val next = result.nextPage?.takeIf { result.hasNextPage() }
        result.items.filterIsInstance<StreamInfoItem>().mapNotNull { it.toCandidate() } to next
    }

    private fun StreamInfoItem.toCandidate(): SongCandidate? {
        val videoId = extractVideoId(url) ?: return null
        return SongCandidate(
            videoId = videoId,
            title = name,
            channelName = uploaderName.orEmpty(),
            durationSec = duration.takeIf { it > 0 },
            thumbnailUrl = thumbnails.maxByOrNull { it.height }?.url,
            source = CandidateSource.NEWPIPE,
        )
    }

    private fun extractVideoId(url: String): String? {
        val vParam = Regex("[?&]v=([\\w-]{6,})").find(url)?.groupValues?.get(1)
        if (vParam != null) return vParam
        val shortUrl = Regex("youtu\\.be/([\\w-]{6,})").find(url)?.groupValues?.get(1)
        return shortUrl
    }

    private companion object {
        const val YOUTUBE_SERVICE_NAME = "YouTube"
    }
}
