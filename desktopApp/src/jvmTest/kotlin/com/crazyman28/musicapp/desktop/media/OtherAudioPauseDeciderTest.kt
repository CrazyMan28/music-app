package com.crazyman28.musicapp.desktop.media

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class OtherAudioPauseDeciderTest {
    private fun decider() = OtherAudioPauseDecider(isOwnSource = { it == "pid:100" })

    /** Feeds [source] as active every 100 ms over [fromMs, toMs] and returns the times a pause was asked. */
    private fun OtherAudioPauseDecider.play(source: String, fromMs: Long, toMs: Long): List<Long> =
        (fromMs..toMs step 100).filter { onSample(source, active = true, nowMs = it) }

    @Test
    fun `another app playing for a second pauses us once`() {
        val d = decider()
        d.onOwnPlayback(isPlaying = true, nowMs = 0)
        assertEquals(listOf(6_000L), d.play("pid:200", 5_000, 9_000))
    }

    @Test
    fun `a short blip such as a notification sound is ignored`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        assertEquals(emptyList(), d.play("pid:200", 5_000, 5_700))
        // ... and silence afterwards.
        assertFalse(d.onSample("pid:200", active = false, nowMs = 6_000))
    }

    @Test
    fun `blips separated by silence never add up to a pause`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        val pauses = d.play("pid:200", 5_000, 5_500) + d.play("pid:200", 6_500, 7_000) + d.play("pid:200", 8_000, 8_500)
        assertEquals(emptyList(), pauses)
    }

    @Test
    fun `our own audio never pauses us`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        assertEquals(emptyList(), d.play("pid:100", 100, 10_000))
    }

    @Test
    fun `nothing happens while we are not playing`() {
        val d = decider()
        assertEquals(emptyList(), d.play("pid:200", 0, 3_000))
        d.onOwnPlayback(true, 1_000)
        d.onOwnPlayback(false, 2_000)
        assertEquals(emptyList(), d.play("pid:300", 3_000, 6_000))
    }

    @Test
    fun `if the other app was already playing when we started, we win`() {
        val d = decider()
        d.onSample("pid:200", true, 0)
        d.onOwnPlayback(true, 500) // user pressed play in MusicApp over the other app
        assertEquals(emptyList(), d.play("pid:200", 100, 10_000))
    }

    @Test
    fun `resuming us while the other app keeps playing does not pause again`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        assertEquals(listOf(6_000L), d.play("pid:200", 5_000, 6_500))
        d.onOwnPlayback(false, 6_000)
        d.onOwnPlayback(true, 8_000) // user resumes MusicApp
        assertEquals(emptyList(), d.play("pid:200", 6_600, 12_000))
    }

    @Test
    fun `a short gap between the other app's songs keeps it one burst`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        assertEquals(listOf(2_000L), d.play("pid:200", 1_000, 3_000))
        d.onOwnPlayback(false, 2_000)
        d.onOwnPlayback(true, 3_100)
        // 400 ms of silence between two songs, then it carries on: still the same burst.
        assertEquals(emptyList(), d.play("pid:200", 3_500, 6_000))
    }

    @Test
    fun `a new burst after real silence pauses us again`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        assertEquals(listOf(2_000L), d.play("pid:200", 1_000, 2_500))
        d.onOwnPlayback(false, 2_000)
        d.onOwnPlayback(true, 3_000)
        assertEquals(listOf(11_000L), d.play("pid:200", 10_000, 12_000))
    }

    @Test
    fun `turning the setting off stops all pausing`() {
        val d = decider()
        d.enabled = false
        d.onOwnPlayback(true, 0)
        assertEquals(emptyList(), d.play("pid:200", 1_000, 5_000))
    }

    @Test
    fun `inactive samples alone never pause`() {
        val d = decider()
        d.onOwnPlayback(true, 0)
        assertTrue((1_000L..5_000L step 100).none { d.onSample("pid:200", active = false, nowMs = it) })
    }
}
