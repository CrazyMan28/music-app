package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runTest

@OptIn(ExperimentalCoroutinesApi::class)
class OtherAudioPauseControllerTest {
    private fun TestScope.controller(
        playback: RecordingPlayback,
        enabled: MutableStateFlow<Boolean>,
        sampler: () -> Map<String, Boolean>,
    ) = OtherAudioPauseController(
        playback = playback,
        enabled = enabled,
        decider = OtherAudioPauseDecider(isOwnSource = { it == "me" }),
        sampler = { AudioSourceSample(sampler()) },
        now = { testScheduler.currentTime },
    )

    @Test
    fun `another app that keeps playing pauses us`() = runTest {
        val playback = RecordingPlayback(isPlaying = true)
        var otherPlaying = false
        val job = controller(playback, MutableStateFlow(true)) { mapOf("other" to otherPlaying, "me" to true) }.start(this)
        advanceTimeBy(2_000)
        otherPlaying = true
        advanceTimeBy(1_500)
        job.cancel()
        assertEquals(listOf("toggle"), playback.calls, "paused exactly once")
    }

    @Test
    fun `nothing is sampled or paused while the setting is off`() = runTest {
        val playback = RecordingPlayback(isPlaying = true)
        var samples = 0
        val job = controller(playback, MutableStateFlow(false)) { samples++; mapOf("other" to true) }.start(this)
        advanceTimeBy(5_000)
        job.cancel()
        assertEquals(0, samples)
        assertEquals(emptyList(), playback.calls)
    }

    @Test
    fun `a sampler that throws does not stop the watching`() = runTest {
        val playback = RecordingPlayback(isPlaying = true)
        var calls = 0
        var otherPlaying = false
        val job = controller(playback, MutableStateFlow(true)) {
            calls++
            if (calls == 2) error("COM hiccup")
            mapOf("other" to otherPlaying)
        }.start(this)
        advanceTimeBy(1_000)
        otherPlaying = true
        advanceTimeBy(1_500)
        job.cancel()
        assertEquals(listOf("toggle"), playback.calls)
    }

    @Test
    fun `when we are paused another app is left alone`() = runTest {
        val playback = RecordingPlayback(isPlaying = false)
        val job = controller(playback, MutableStateFlow(true)) { mapOf("other" to true) }.start(this)
        advanceTimeBy(3_000)
        job.cancel()
        assertEquals(emptyList(), playback.calls)
        assertEquals(false, (playback.state as MutableStateFlow<PlaybackUiState>).value.isPlaying)
    }

    @Test
    fun `turning the setting on while another app plays does not pause us`() = runTest {
        val playback = RecordingPlayback(isPlaying = true)
        val enabled = MutableStateFlow(false)
        val job = controller(playback, enabled) { mapOf("other" to true) }.start(this)
        advanceTimeBy(2_000)
        enabled.value = true
        advanceTimeBy(5_000)
        job.cancel()
        assertEquals(emptyList(), playback.calls, "what was audible when the setting went on was already there")
    }

    @Test
    fun `sources found right after an output device switch count as already present`() = runTest {
        val playback = RecordingPlayback(isPlaying = true)
        var tick = 0
        val job = OtherAudioPauseController(
            playback = playback,
            enabled = MutableStateFlow(true),
            decider = OtherAudioPauseDecider(isOwnSource = { it == "me" }),
            // The other app shows up on the new device in the same sample that reports the switch.
            sampler = { tick++; if (tick < 8) AudioSourceSample(emptyMap()) else AudioSourceSample(mapOf("other" to true), alreadyPresent = tick == 8) },
            now = { testScheduler.currentTime },
        ).start(this)
        advanceTimeBy(6_000)
        job.cancel()
        assertEquals(emptyList(), playback.calls)
    }
}
