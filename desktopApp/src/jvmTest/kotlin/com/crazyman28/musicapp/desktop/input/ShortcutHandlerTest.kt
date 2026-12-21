package com.crazyman28.musicapp.desktop.input

import com.crazyman28.musicapp.desktop.media.RecordingPlayback
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.playback.VolumeControl
import com.crazyman28.musicapp.playback.VolumeLevel
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

class ShortcutHandlerTest {
    private class Volume(start: Int) : VolumeControl {
        private val level = VolumeLevel(start)
        override val volume: StateFlow<Int> = level.value
        override fun setVolume(volume: Int) = level.set(volume)
    }

    private fun playbackAt(positionMs: Long, durationMs: Long) = RecordingPlayback(isPlaying = true).also {
        (it.state as MutableStateFlow<PlaybackUiState>).value = it.state.value.copy(positionMs = positionMs, durationMs = durationMs)
    }

    @Test
    fun `transport shortcuts drive the player`() {
        val playback = playbackAt(60_000, 200_000)
        val handler = ShortcutHandler(playback, null, {}, {})
        handler.handle(ShortcutAction.TOGGLE_PLAY)
        handler.handle(ShortcutAction.NEXT)
        handler.handle(ShortcutAction.PREVIOUS)
        handler.handle(ShortcutAction.SEEK_FORWARD)
        handler.handle(ShortcutAction.SEEK_BACK)
        assertEquals(listOf("toggle", "next", "previous", "seek:65000", "seek:55000"), playback.calls)
    }

    @Test
    fun `seeking does nothing when nothing is loaded`() {
        val playback = RecordingPlayback(isPlaying = false, songId = null)
        ShortcutHandler(playback, null, {}, {}).handle(ShortcutAction.SEEK_FORWARD)
        assertEquals(emptyList(), playback.calls)
    }

    @Test
    fun `volume shortcuts step the volume`() {
        val volume = Volume(50)
        val handler = ShortcutHandler(RecordingPlayback(true), volume, {}, {})
        handler.handle(ShortcutAction.VOLUME_UP)
        assertEquals(55, volume.volume.value)
        handler.handle(ShortcutAction.VOLUME_DOWN)
        handler.handle(ShortcutAction.VOLUME_DOWN)
        assertEquals(45, volume.volume.value)
    }

    @Test
    fun `window shortcuts call back into the window`() {
        val calls = mutableListOf<String>()
        val handler = ShortcutHandler(RecordingPlayback(true), null, { calls += "search" }, { calls += "mini" })
        handler.handle(ShortcutAction.FOCUS_SEARCH)
        handler.handle(ShortcutAction.TOGGLE_MINI_PLAYER)
        assertEquals(listOf("search", "mini"), calls)
    }
}
