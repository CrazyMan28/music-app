package com.crazyman28.musicapp.desktop.media.windows

import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ComThreadTest {
    @Test
    fun `a sample is not queued while the previous one is still stuck in a COM call`() {
        val thread = ComThread("test-com")
        val stuck = CountDownLatch(1)
        val runs = AtomicInteger()
        val first = assertNotNull(thread.trySubmit { runs.incrementAndGet(); stuck.await(5, TimeUnit.SECONDS) })
        // Four more polls (a second at 250 ms) while the first sample hangs: none may pile up.
        repeat(4) { assertNull(thread.trySubmit { runs.incrementAndGet() }, "poll ${it + 1} while stuck") }
        stuck.countDown()
        first.get(5, TimeUnit.SECONDS)
        assertEquals(true, assertNotNull(thread.trySubmit { runs.incrementAndGet() > 0 }).get(5, TimeUnit.SECONDS))
        assertEquals(2, runs.get(), "only the stuck sample and the one after it ran")
        thread.shutdown()
    }

    @Test
    fun `work handed over after shutdown is dropped instead of throwing`() {
        val thread = ComThread("test-com")
        thread.shutdown()
        var ran = false
        thread.execute { ran = true } // e.g. a playback-state update racing the app's quit
        assertNull(thread.trySubmit { ran = true })
        Thread.sleep(50)
        assertTrue(!ran)
    }
}
