package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class WindowsMediaMappingTest {
    @Test
    fun `the media overlay shows playing, paused or closed`() {
        val song = PlaybackUiState(connected = true, songId = 1, title = "Voyager")
        assertEquals(3, WindowsMediaMapping.smtcPlaybackStatus(song.copy(isPlaying = true)))
        assertEquals(4, WindowsMediaMapping.smtcPlaybackStatus(song.copy(isPlaying = false)))
        assertEquals(1, WindowsMediaMapping.smtcPlaybackStatus(song.copy(isPlaying = false, isBuffering = true)))
        assertEquals(0, WindowsMediaMapping.smtcPlaybackStatus(PlaybackUiState(connected = true)))
    }

    @Test
    fun `only an active, non-system session above the noise floor is audible`() {
        assertTrue(WindowsMediaMapping.isAudible(sessionState = 1, peak = 0.3f, isSystemSounds = false))
        assertFalse(WindowsMediaMapping.isAudible(sessionState = 1, peak = 0.0f, isSystemSounds = false), "open but silent")
        assertFalse(WindowsMediaMapping.isAudible(sessionState = 1, peak = 0.005f, isSystemSounds = false), "noise floor")
        assertFalse(WindowsMediaMapping.isAudible(sessionState = 0, peak = 0.3f, isSystemSounds = false), "inactive")
        assertFalse(WindowsMediaMapping.isAudible(sessionState = 1, peak = 0.9f, isSystemSounds = true), "Windows sounds")
    }
}
