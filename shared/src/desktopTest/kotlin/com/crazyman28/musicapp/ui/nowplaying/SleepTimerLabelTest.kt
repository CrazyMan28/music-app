package com.crazyman28.musicapp.ui.nowplaying

import com.crazyman28.musicapp.playback.SleepTimerState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class SleepTimerLabelTest {
    @Test
    fun offShowsNothing() = assertNull(sleepTimerLabel(SleepTimerState.Off, nowMs = 0))

    @Test
    fun countingShowsTheMinutesLeftRoundedUp() {
        assertEquals("30 min", sleepTimerLabel(SleepTimerState.Counting(endsAtMs = 30 * 60_000L), nowMs = 0))
        assertEquals("1 min", sleepTimerLabel(SleepTimerState.Counting(endsAtMs = 60_000L), nowMs = 59_000L))
        assertEquals("1 min", sleepTimerLabel(SleepTimerState.Counting(endsAtMs = 60_000L), nowMs = 61_000L))
    }

    @Test
    fun endOfSongSaysSo() = assertEquals("End of song", sleepTimerLabel(SleepTimerState.EndOfSong, nowMs = 0))
}
