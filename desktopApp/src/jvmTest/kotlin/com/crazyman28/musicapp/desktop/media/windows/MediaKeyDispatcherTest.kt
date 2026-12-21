package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.desktop.media.MediaCommand
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class MediaKeyDispatcherTest {
    @Test
    fun `the hook callback only enqueues and returns at once even when the app is slow`() {
        val release = CountDownLatch(1)
        val seen = CopyOnWriteArrayList<MediaCommand>()
        val done = CountDownLatch(3)
        val dispatcher = MediaKeyDispatcher { command ->
            release.await(2, TimeUnit.SECONDS) // a busy UI thread
            seen += command
            done.countDown()
        }
        val startNs = System.nanoTime()
        assertTrue(dispatcher.offer(MediaCommand.VK_MEDIA_PLAY_PAUSE))
        assertTrue(dispatcher.offer(MediaCommand.VK_MEDIA_NEXT_TRACK))
        assertTrue(dispatcher.offer(MediaCommand.VK_MEDIA_PREV_TRACK))
        val tookMs = (System.nanoTime() - startNs) / 1_000_000
        assertTrue(tookMs < 100, "three key presses took $tookMs ms in the hook callback")
        release.countDown()
        assertTrue(done.await(5, TimeUnit.SECONDS))
        assertEquals(listOf(MediaCommand.PLAY_PAUSE, MediaCommand.NEXT, MediaCommand.PREVIOUS), seen)
        dispatcher.close()
    }

    @Test
    fun `keys that are not media keys are not queued`() {
        val dispatcher = MediaKeyDispatcher { error("must not run") }
        assertFalse(dispatcher.offer(0x41)) // 'A'
        assertFalse(dispatcher.offer(0xAF)) // VK_VOLUME_UP is Windows' own
        dispatcher.close()
    }
}
