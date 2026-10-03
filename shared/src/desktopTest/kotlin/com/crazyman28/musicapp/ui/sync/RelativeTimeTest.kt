package com.crazyman28.musicapp.ui.sync

import kotlin.test.Test
import kotlin.test.assertEquals

class RelativeTimeTest {
    private val now = 1_000_000_000_000L

    private fun ago(seconds: Long) = relativeTime(now - seconds * 1000, now)

    @Test
    fun recentIsJustNow() {
        assertEquals("just now", ago(0))
        assertEquals("just now", ago(44))
    }

    @Test
    fun minutesRoundToTheNearest() {
        assertEquals("1 min ago", ago(45))
        assertEquals("1 min ago", ago(89))
        assertEquals("5 min ago", ago(5 * 60))
        assertEquals("89 min ago", ago(89 * 60))
    }

    @Test
    fun hoursAndDays() {
        assertEquals("2 h ago", ago(2 * 3600))
        assertEquals("35 h ago", ago(35 * 3600))
        assertEquals("2 days ago", ago(48 * 3600))
        assertEquals("30 days ago", ago(30 * 86_400))
    }

    @Test
    fun aClockSkewedIntoTheFutureReadsAsJustNow() {
        assertEquals("just now", relativeTime(now + 600_000, now))
    }
}
