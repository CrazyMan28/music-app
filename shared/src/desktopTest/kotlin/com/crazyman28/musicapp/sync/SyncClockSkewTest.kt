package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.sync.SyncStatus
import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** A device whose clock is wrong is told so: edits are ordered by timestamp, so the clock decides who wins. */
class SyncClockSkewTest {
    private fun skewOf(deviceClockOffsetMs: Long): Long? {
        var skew: Long? = null
        val hubClock = TestClock()
        TestHub(hubClock).use { hub ->
            val device = TestDevice("Phone", TestClock(hubClock.millis + deviceClockOffsetMs))
            try {
                kotlinx.coroutines.runBlocking {
                    device.pairOk(hub)
                    skew = device.syncOk().clockSkewMs
                }
            } finally {
                device.close()
            }
        }
        return skew
    }

    @Test
    fun aDeviceWithTheRightClockSeesNoSkew() {
        val skew = assertNotNull(skewOf(0))
        assertTrue(abs(skew) < 2_000, "skew was $skew")
    }

    @Test
    fun aDeviceAheadReportsHowFar() {
        val skew = assertNotNull(skewOf(10 * 60_000))
        assertTrue(abs(skew - 10 * 60_000) < 5_000, "skew was $skew")
    }

    @Test
    fun aDeviceBehindReportsNegative() {
        val skew = assertNotNull(skewOf(-45 * 60_000))
        assertTrue(abs(skew + 45 * 60_000) < 5_000, "skew was $skew")
    }

    @Test
    fun theWarningAppearsOnlyBeyondTwoMinutes() {
        assertFalse(SyncStatus(clockSkewMs = null).clockLooksWrong)
        assertFalse(SyncStatus(clockSkewMs = 0).clockLooksWrong)
        assertFalse(SyncStatus(clockSkewMs = 119_000).clockLooksWrong)
        assertFalse(SyncStatus(clockSkewMs = -119_000).clockLooksWrong)
        assertTrue(SyncStatus(clockSkewMs = 121_000).clockLooksWrong)
        assertTrue(SyncStatus(clockSkewMs = -3_600_000).clockLooksWrong)
    }

    @Test
    fun theSkewReachesTheScreensStatus() {
        val state = SyncState(lastOutcome = SyncOutcome.Success(SyncSummary(clockSkewMs = 600_000)))
        assertEquals(600_000L, state.toStatus().clockSkewMs)
        assertTrue(state.toStatus().clockLooksWrong)
        assertNull(SyncState(lastOutcome = SyncOutcome.Offline("x")).toStatus().clockSkewMs)
        assertIs<SyncOutcome.Success>(state.lastOutcome)
    }
}
