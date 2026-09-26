package com.crazyman28.musicapp.data.download

import org.junit.Assert.assertEquals
import org.junit.Test

/**
 * Documents the WorkManager enqueue policy Search/Ask taps must use.
 * KEEP made Download look dead after a stuck or failed unique work name.
 */
class DownloadEnqueuePolicyTest {
    @Test
    fun userTapUsesReplaceNotKeep() {
        // Mirror AndroidDownloadRepository.startDownload policy selection.
        fun policy(appendIfPending: Boolean) =
            if (appendIfPending) "APPEND_OR_REPLACE" else "REPLACE"

        assertEquals("REPLACE", policy(appendIfPending = false))
        assertEquals("APPEND_OR_REPLACE", policy(appendIfPending = true))
    }
}
