package com.crazyman28.musicapp.ui.library

import com.crazyman28.musicapp.data.download.DownloadTags
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DownloadStatusTest {

    @Test
    fun `title prefers worker progress, then output, then tag`() {
        val tags = setOf(DownloadTags.titleTag("From tag"))

        assertEquals("From progress", downloadTitle("From progress", "From output", tags))
        assertEquals("From output", downloadTitle(null, "From output", tags))
        assertEquals("From tag", downloadTitle(null, null, tags))
        assertEquals("Unknown song", downloadTitle(null, null, emptySet()))
    }

    @Test
    fun `reported worker error is shown as-is`() {
        assertEquals("IOException: HTTP 403", downloadFailureMessage("IOException: HTTP 403", 1L))
    }

    @Test
    fun `failure without error explains the worker never ran`() {
        val message = downloadFailureMessage(reportedError = null, enqueuedAtMillis = 1L)

        assertTrue(message.contains("never started"))
        assertTrue(message.contains("logcat"))
    }

    @Test
    fun `failure without enqueue time is flagged as stale`() {
        val message = downloadFailureMessage(reportedError = null, enqueuedAtMillis = null)

        assertTrue(message.contains("older version"))
    }
}
