package com.crazyman28.musicapp.relay

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class FailureRateLimiterTest {
    private var clock = 1_000_000L
    private val limiter = FailureRateLimiter(maxFailures = 3, windowMs = 60_000, now = { clock })

    @Test
    fun `nobody is limited before failing`() {
        assertFalse(limiter.isLimited("1.2.3.4"))
        assertEquals(0, limiter.retryAfterSeconds("1.2.3.4"))
    }

    @Test
    fun `the limit applies once the maximum number of failures is reached`() {
        repeat(2) { limiter.recordFailure("1.2.3.4") }
        assertFalse(limiter.isLimited("1.2.3.4"), "two failures are still allowed")

        limiter.recordFailure("1.2.3.4")

        assertTrue(limiter.isLimited("1.2.3.4"))
    }

    @Test
    fun `each address has its own count`() {
        repeat(3) { limiter.recordFailure("1.2.3.4") }

        assertTrue(limiter.isLimited("1.2.3.4"))
        assertFalse(limiter.isLimited("5.6.7.8"))
    }

    @Test
    fun `failures age out of the window`() {
        repeat(3) { limiter.recordFailure("1.2.3.4") }
        assertTrue(limiter.isLimited("1.2.3.4"))

        clock += 60_001

        assertFalse(limiter.isLimited("1.2.3.4"))
    }

    @Test
    fun `the limit lifts one failure at a time as they age`() {
        limiter.recordFailure("ip") // t0
        clock += 20_000
        limiter.recordFailure("ip") // t0+20s
        clock += 20_000
        limiter.recordFailure("ip") // t0+40s
        assertTrue(limiter.isLimited("ip"))

        clock += 21_000 // t0+61s: the first failure has aged out, two remain

        assertFalse(limiter.isLimited("ip"))
    }

    @Test
    fun `retry after says how long until the limit lifts`() {
        repeat(3) { limiter.recordFailure("ip") }

        assertEquals(61, limiter.retryAfterSeconds("ip"))

        clock += 30_000
        assertEquals(31, limiter.retryAfterSeconds("ip"))

        clock += 31_000
        assertEquals(0, limiter.retryAfterSeconds("ip"))
        assertFalse(limiter.isLimited("ip"))
    }

    @Test
    fun `a count that is still being built up reports nothing to wait for`() {
        repeat(2) { limiter.recordFailure("ip") }

        assertEquals(0, limiter.retryAfterSeconds("ip"))
    }

    @Test
    fun `addresses that stopped failing are forgotten`() {
        repeat(2_000) { limiter.recordFailure("ip-$it") }
        clock += 120_000

        limiter.recordFailure("fresh") // triggers the sweep

        assertFalse(limiter.isLimited("ip-5"))
        repeat(2) { limiter.recordFailure("fresh") }
        assertTrue(limiter.isLimited("fresh"))
    }
}
