package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.util.OsFamily
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow

class DesktopMediaIntegrationTest {
    @Test
    fun `closing stops mirroring playback into the media overlay`() {
        val playback = RecordingPlayback(isPlaying = false)
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        val integration = DesktopMediaIntegration(
            playback = playback,
            volume = null,
            pauseForOtherApps = MutableStateFlow(false),
            onUi = { it() },
            onRaise = {},
            onQuit = {},
            scope = scope,
            os = OsFamily.MAC,
        )
        val shown = mutableListOf<Boolean>()
        integration.mirrorPlayback { shown += it.isPlaying }
        val state = playback.state as MutableStateFlow<PlaybackUiState>
        state.value = state.value.copy(isPlaying = true)
        integration.close()
        // After close the SMTC thread is gone; a later state change must not reach it.
        state.value = state.value.copy(isPlaying = false)
        assertEquals(listOf(false, true), shown)
        scope.cancel()
    }
}
