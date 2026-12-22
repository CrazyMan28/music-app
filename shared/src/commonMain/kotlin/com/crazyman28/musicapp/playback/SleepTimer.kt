package com.crazyman28.musicapp.playback

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

sealed interface SleepTimerState {
    data object Off : SleepTimerState

    /** Pauses at [endsAtMs] (epoch ms, from the timer's clock). */
    data class Counting(val endsAtMs: Long) : SleepTimerState

    /** Pauses when the current song finishes. */
    data object EndOfSong : SleepTimerState
}

/**
 * The sleep timer: pauses playback after a number of minutes, or when the current song ends. One
 * timer at a time; starting another replaces it. It only ever pauses (never stops or clears the
 * queue), so the morning picks up where the night left off.
 *
 * [pause] must really pause (not toggle): it is also called while the next song is still loading.
 */
class SleepTimer(
    private val playback: StateFlow<PlaybackUiState>,
    private val pause: () -> Unit,
    private val scope: CoroutineScope,
    private val now: () -> Long,
) {
    private val _state = MutableStateFlow<SleepTimerState>(SleepTimerState.Off)
    val state: StateFlow<SleepTimerState> = _state.asStateFlow()

    private var job: Job? = null

    fun start(minutes: Int) {
        require(minutes > 0) { "minutes must be positive" }
        val ms = minutes * 60_000L
        replace(SleepTimerState.Counting(now() + ms)) {
            delay(ms)
        }
    }

    fun stopAtEndOfSong() {
        val songId = playback.value.songId
        replace(SleepTimerState.EndOfSong) {
            playback.first { s ->
                // Ticks arrive every half second: stop on the last one before the end, or as the next
                // song (or nothing) takes over if that comes first.
                s.songId != songId || (s.durationMs > 0L && s.durationMs - s.positionMs <= END_OF_SONG_SLACK_MS)
            }
        }
    }

    fun cancel() {
        job?.cancel()
        job = null
        _state.value = SleepTimerState.Off
    }

    private fun replace(next: SleepTimerState, waitFor: suspend () -> Unit) {
        job?.cancel()
        _state.value = next
        job = scope.launch {
            waitFor()
            playback.value.let { if (it.isPlaying || it.isBuffering) pause() }
            _state.value = SleepTimerState.Off
            job = null
        }
    }

    private companion object {
        /** A bit over one position tick (500 ms), so the last tick of a song always counts. */
        const val END_OF_SONG_SLACK_MS = 600L
    }
}
