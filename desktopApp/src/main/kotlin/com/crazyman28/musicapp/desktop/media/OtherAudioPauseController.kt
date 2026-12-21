package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackManager
import kotlin.coroutines.CoroutineContext
import kotlin.coroutines.EmptyCoroutineContext
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * One poll of the OS for [OtherAudioPauseController]: source id to "audible right now".
 *
 * [alreadyPresent] means the sampler cannot tell old from new this time - Windows just switched the
 * default output device, so every app that was playing shows up on the new device at once - and
 * everything audible in this sample must count as already playing rather than as newcomers.
 */
data class AudioSourceSample(val active: Map<String, Boolean>, val alreadyPresent: Boolean = false)

/**
 * Runs [OtherAudioPauseDecider] against the OS: polls [sampler] (Windows audio sessions or Linux
 * MPRIS players) every [pollMs] while the setting is on, and pauses [playback] when the decider says so.
 *
 * The decider keeps no history while the setting is off, so the first sample after it is turned on
 * is a baseline: what is audible then was already playing and must not pause us a second later.
 */
class OtherAudioPauseController(
    private val playback: PlaybackManager,
    private val enabled: StateFlow<Boolean>,
    private val decider: OtherAudioPauseDecider,
    private val sampler: () -> AudioSourceSample,
    private val onPause: () -> Unit = { MediaCommand.PAUSE.applyTo(playback) },
    private val now: () -> Long = System::currentTimeMillis,
    private val pollMs: Long = DEFAULT_POLL_MS,
    /** Where the (blocking COM / D-Bus) sampler runs; the app passes Dispatchers.IO. */
    private val sampleContext: CoroutineContext = EmptyCoroutineContext,
) {
    /** True until the first successful sample after the setting was (re)enabled. */
    private var needsBaseline = true

    fun start(scope: CoroutineScope): Job = scope.launch {
        while (isActive) {
            if (enabled.value) {
                tick()
            } else {
                decider.onOwnPlayback(isPlaying = false, nowMs = now())
                needsBaseline = true
            }
            delay(pollMs)
        }
    }

    private suspend fun tick() {
        decider.onOwnPlayback(playback.state.value.isPlaying, now())
        // A COM or D-Bus hiccup skips one sample; it must never end the watching.
        val samples = runCatching { withContext(sampleContext) { sampler() } }.getOrNull() ?: return
        val at = now()
        if (needsBaseline || samples.alreadyPresent) {
            needsBaseline = false
            decider.markAlreadyPresent(samples.active.filterValues { it }.keys)
        }
        var pause = false
        samples.active.forEach { (source, active) -> if (decider.onSample(source, active, at)) pause = true }
        if (pause) onPause()
    }

    companion object {
        const val DEFAULT_POLL_MS = 250L
    }
}
