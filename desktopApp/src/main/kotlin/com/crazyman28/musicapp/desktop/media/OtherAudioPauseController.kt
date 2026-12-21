package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackManager
import kotlin.coroutines.CoroutineContext
import kotlin.coroutines.EmptyCoroutineContext
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.withContext

/**
 * Runs [OtherAudioPauseDecider] against the OS: polls [sampler] (Windows audio sessions or Linux
 * MPRIS players) every [pollMs] while the setting is on, and pauses [playback] when the decider says so.
 */
class OtherAudioPauseController(
    private val playback: PlaybackManager,
    private val enabled: StateFlow<Boolean>,
    private val decider: OtherAudioPauseDecider,
    private val sampler: () -> Map<String, Boolean>,
    private val onPause: () -> Unit = { MediaCommand.PAUSE.applyTo(playback) },
    private val now: () -> Long = System::currentTimeMillis,
    private val pollMs: Long = DEFAULT_POLL_MS,
    /** Where the (blocking COM / D-Bus) sampler runs; the app passes Dispatchers.IO. */
    private val sampleContext: CoroutineContext = EmptyCoroutineContext,
) {
    fun start(scope: CoroutineScope): Job = scope.launch {
        while (isActive) {
            if (enabled.value) tick() else decider.onOwnPlayback(isPlaying = false, nowMs = now())
            delay(pollMs)
        }
    }

    private suspend fun tick() {
        decider.onOwnPlayback(playback.state.value.isPlaying, now())
        // A COM or D-Bus hiccup skips one sample; it must never end the watching.
        val samples = runCatching { withContext(sampleContext) { sampler() } }.getOrNull() ?: return
        val at = now()
        var pause = false
        samples.forEach { (source, active) -> if (decider.onSample(source, active, at)) pause = true }
        if (pause) onPause()
    }

    companion object {
        const val DEFAULT_POLL_MS = 250L
    }
}
