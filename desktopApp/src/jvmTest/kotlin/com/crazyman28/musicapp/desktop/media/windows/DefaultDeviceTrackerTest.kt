package com.crazyman28.musicapp.desktop.media.windows

import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class DefaultDeviceTrackerTest {
    @Test
    fun `the session manager is re-resolved exactly when the default output device changes`() {
        val tracker = DefaultDeviceTracker()
        assertTrue(tracker.changed("{speakers}"), "first device seen")
        assertFalse(tracker.changed("{speakers}"))
        assertFalse(tracker.changed("{speakers}"))
        assertTrue(tracker.changed("{headphones}"), "headphones plugged in")
        assertFalse(tracker.changed("{headphones}"))
        assertTrue(tracker.changed(null), "no output device at all")
        assertTrue(tracker.changed("{speakers}"))
    }

    @Test
    fun `forgetting the device (after a COM error) re-resolves on the next sample`() {
        val tracker = DefaultDeviceTracker()
        tracker.changed("{speakers}")
        tracker.forget()
        assertTrue(tracker.changed("{speakers}"))
    }

    @Test
    fun `sessions keep counting as already present for a moment after a switch`() {
        val tracker = DefaultDeviceTracker()
        tracker.changed("{speakers}", nowMs = 0)
        assertFalse(tracker.changed("{speakers}", nowMs = 60_000))
        assertFalse(tracker.isSettling(nowMs = 60_000), "nothing switched recently")
        assertTrue(tracker.changed("{headphones}", nowMs = 61_000))
        // Apps reopen their streams on the new device over the next second or so, not all at once.
        assertTrue(tracker.isSettling(nowMs = 61_000))
        assertTrue(tracker.isSettling(nowMs = 62_500))
        assertFalse(tracker.isSettling(nowMs = 61_000 + DefaultDeviceTracker.SETTLE_MS))
    }
}
