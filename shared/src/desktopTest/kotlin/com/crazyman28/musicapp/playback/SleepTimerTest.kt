package com.crazyman28.musicapp.playback

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs

@OptIn(ExperimentalCoroutinesApi::class)
class SleepTimerTest {
    private val song = PlaybackUiState(connected = true, songId = 1L, isPlaying = true, positionMs = 0L, durationMs = 180_000L)

    private class Rig(test: TestScope, start: PlaybackUiState) : AutoCloseable {
        private val job = SupervisorJob()
        val playback = MutableStateFlow(start)
        var pauses = 0
        /** Wall-clock time that passed without the coroutine clock moving (the phone was in deep sleep). */
        var slept = 0L
        val timer = SleepTimer(
            playback = playback,
            pause = { pauses++; playback.value = playback.value.copy(isPlaying = false) },
            scope = CoroutineScope(StandardTestDispatcher(test.testScheduler) + job),
            now = { test.testScheduler.currentTime + slept },
        )

        override fun close() = job.cancel()
    }

    @Test
    fun pausesWhenTheTimeIsUp() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.start(minutes = 30)
            runCurrent()
            assertEquals(SleepTimerState.Counting(endsAtMs = 30 * 60_000L), rig.timer.state.value)

            advanceTimeBy(30 * 60_000L - 1)
            assertEquals(0, rig.pauses)
            advanceTimeBy(2)
            assertEquals(1, rig.pauses)
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
        }
    }

    @Test
    fun cancellingStopsIt() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.start(minutes = 15)
            runCurrent()
            rig.timer.cancel()
            advanceUntilIdle()
            assertEquals(0, rig.pauses)
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
        }
    }

    @Test
    fun startingAgainReplacesTheOldTimer() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.start(minutes = 5)
            runCurrent()
            rig.timer.start(minutes = 60)
            advanceTimeBy(10 * 60_000L)
            assertEquals(0, rig.pauses)
            advanceTimeBy(51 * 60_000L)
            assertEquals(1, rig.pauses)
        }
    }

    @Test
    fun endOfSongPausesAsTheSongFinishes() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.stopAtEndOfSong()
            runCurrent()
            assertIs<SleepTimerState.EndOfSong>(rig.timer.state.value)
            rig.playback.value = song.copy(positionMs = 170_000L)
            runCurrent()
            assertEquals(0, rig.pauses)
            rig.playback.value = song.copy(positionMs = 179_600L) // the last tick before the end
            runCurrent()
            assertEquals(1, rig.pauses)
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
        }
    }

    @Test
    fun endOfSongAlsoCatchesTheNextSongStarting() = runTest {
        // Ticks come every half second, so the switch to the next song can come first.
        Rig(this, song).use { rig ->
            rig.timer.stopAtEndOfSong()
            runCurrent()
            rig.playback.value = song.copy(songId = 2L, positionMs = 0L)
            runCurrent()
            assertEquals(1, rig.pauses)
        }
    }

    @Test
    fun aNextSongThatIsStillLoadingIsPausedToo() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.stopAtEndOfSong()
            runCurrent()
            rig.playback.value = song.copy(songId = 2L, positionMs = 0L, isPlaying = false, isBuffering = true)
            runCurrent()
            assertEquals(1, rig.pauses, "it would start playing as soon as it loaded")
        }
    }

    @Test
    fun nothingPlayingIsNotPausedAgain() = runTest {
        Rig(this, song.copy(isPlaying = false)).use { rig ->
            rig.timer.start(minutes = 1)
            advanceUntilIdle()
            assertEquals(0, rig.pauses, "pausing toggles, so a paused player must be left alone")
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
        }
    }
    @Test
    fun timeSpentInDeepSleepCountsTowardsTheTimer() = runTest {
        // delay() stops while the phone sleeps, the wall clock (and the "x min" label) doesn't.
        Rig(this, song).use { rig ->
            rig.timer.start(minutes = 30)
            runCurrent()
            rig.slept = 30 * 60_000L
            advanceTimeBy(31_000L)
            assertEquals(1, rig.pauses)
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
        }
    }

    @Test
    fun stoppingPlaybackTurnsTheTimerOff() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.start(minutes = 30)
            runCurrent()
            rig.playback.value = PlaybackUiState(connected = true)
            runCurrent()
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
            advanceUntilIdle()
            assertEquals(0, rig.pauses)
        }
    }

    @Test
    fun endOfSongCatchesRepeatOneStartingTheSongAgain() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.stopAtEndOfSong()
            runCurrent()
            rig.playback.value = song.copy(positionMs = 178_000L) // the last tick came 2 s before the end
            runCurrent()
            assertEquals(0, rig.pauses)
            rig.playback.value = song.copy(positionMs = 300L) // same song again from the top
            runCurrent()
            assertEquals(1, rig.pauses)
        }
    }

    @Test
    fun seekingNearTheEndWhilePausedDoesNotUseUpTheTimer() = runTest {
        Rig(this, song).use { rig ->
            rig.timer.stopAtEndOfSong()
            runCurrent()
            rig.playback.value = song.copy(isPlaying = false, positionMs = 179_800L)
            runCurrent()
            assertEquals(SleepTimerState.EndOfSong, rig.timer.state.value)
        }
    }

    @Test
    fun endOfSongWithNothingLoadedDoesNothing() = runTest {
        Rig(this, PlaybackUiState(connected = true)).use { rig ->
            rig.timer.stopAtEndOfSong()
            runCurrent()
            assertEquals(SleepTimerState.Off, rig.timer.state.value)
        }
    }
}
