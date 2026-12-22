package com.crazyman28.musicapp.playback

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select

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
        val endsAt = now() + minutes * 60_000L
        replace(SleepTimerState.Counting(endsAt)) {
            // Against the wall clock, in short steps: delay() stands still while the phone is in deep
            // sleep, the clock (and the "x min" the button shows) doesn't.
            while (true) {
                val left = endsAt - now()
                if (left <= 0L) break
                delay(minOf(left, MAX_STEP_MS))
            }
        }
    }

    /** Pauses as the current song ends. Does nothing when no song is loaded. */
    fun stopAtEndOfSong() {
        val songId = playback.value.songId ?: return
        replace(SleepTimerState.EndOfSong) {
            var last: PlaybackUiState? = null
            playback.first { s ->
                val prev = last
                last = s
                val playing = s.isPlaying || s.isBuffering
                // Ticks arrive every half second: stop on the last one before the end, or as the next
                // song (or nothing) takes over if that comes first. Only while playing: a seek near the
                // end while paused is not the song ending.
                s.songId != songId ||
                    (s.isPlaying && s.durationMs > 0L && s.durationMs - s.positionMs <= END_OF_SONG_SLACK_MS) ||
                    // Repeat-one starts the same song again: the position jumps from the end back to the top.
                    (playing && prev != null && prev.songId == songId && prev.durationMs > 0L &&
                        prev.durationMs - prev.positionMs <= REPEAT_WINDOW_MS && s.positionMs + REPEAT_WINDOW_MS < prev.positionMs)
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
            // Stopping playback (the queue cleared) turns the timer off: there is nothing left to pause.
            val fire = coroutineScope {
                val stopped = async { playback.first { it.songId == null }; false }
                val due = async { waitFor(); true }
                select { stopped.onAwait { it }; due.onAwait { it } }.also {
                    stopped.cancel()
                    due.cancel()
                }
            }
            if (fire) playback.value.let { if (it.isPlaying || it.isBuffering) pause() }
            _state.value = SleepTimerState.Off
            job = null
        }
    }

    private companion object {
        /** A bit over one position tick (500 ms), so the last tick of a song always counts. */
        const val END_OF_SONG_SLACK_MS = 600L

        /** How close to the end the last tick before a repeat-one restart can be. */
        const val REPEAT_WINDOW_MS = 3_000L

        /** The countdown re-reads the wall clock at least this often. */
        const val MAX_STEP_MS = 30_000L
    }
}
