package com.crazyman28.musicapp.data.download

import java.io.IOException
import com.crazyman28.musicapp.util.describe
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class DownloadTagsTest {

    @Test
    fun `title and enqueue time round-trip through tags`() {
        val tags = setOf(
            DownloadWorker.DOWNLOAD_TAG,
            DownloadTags.titleTag("Blinding Lights: Official Audio"),
            DownloadTags.enqueuedAtTag(1_700_000_000_000L),
        )

        assertEquals("Blinding Lights: Official Audio", DownloadTags.titleFrom(tags))
        assertEquals(1_700_000_000_000L, DownloadTags.enqueuedAtFrom(tags))
    }

    @Test
    fun `entries from older builds have no metadata tags`() {
        val tags = setOf(DownloadWorker.DOWNLOAD_TAG, "com.crazyman28.musicapp.data.download.DownloadWorker")

        assertNull(DownloadTags.titleFrom(tags))
        assertNull(DownloadTags.enqueuedAtFrom(tags))
    }

    @Test
    fun `describe includes class name and root cause`() {
        val error = IllegalStateException("wrapper", IOException("HTTP 403"))

        assertEquals(
            "IllegalStateException: wrapper (caused by IOException: HTTP 403)",
            error.describe(),
        )
        assertEquals("IOException: no message", IOException().describe())
    }
}
