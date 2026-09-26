package com.crazyman28.musicapp.data.model

import kotlin.test.Test
import kotlin.test.assertEquals

class DownloadItemsTest {

    @Test
    fun `bestPerVideoId prefers active over older failed`() {
        val failed = item("v1", "old", DownloadState.FAILED)
        val running = item("v1", "new", DownloadState.DOWNLOADING)
        // Newest-first list (as observeDownloads produces).
        val best = listOf(running, failed).bestPerVideoId()
        assertEquals(listOf(running), best)
    }

    @Test
    fun `bestPerVideoId keeps newest failed when nothing is active`() {
        val older = item("v1", "a", DownloadState.FAILED)
        val newer = item("v1", "b", DownloadState.FAILED)
        val best = listOf(newer, older).bestPerVideoId()
        assertEquals(listOf(newer), best)
    }

    @Test
    fun `bestPerVideoId keeps one entry per video`() {
        val a = item("a", "1", DownloadState.QUEUED)
        val b = item("b", "2", DownloadState.FAILED)
        assertEquals(listOf(a, b), listOf(a, b).bestPerVideoId())
    }

    private fun item(videoId: String, workId: String, state: DownloadState) = DownloadItem(
        workId = workId,
        videoId = videoId,
        title = "t",
        artist = "a",
        thumbnailUrl = null,
        targetPlaylistId = null,
        state = state,
        progress = null,
    )
}
