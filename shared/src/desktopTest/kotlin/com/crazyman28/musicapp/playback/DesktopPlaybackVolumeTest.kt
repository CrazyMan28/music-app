package com.crazyman28.musicapp.playback

import kotlin.test.Test
import kotlin.test.assertEquals

class DesktopPlaybackVolumeTest {
    @Test
    fun `volume starts at full and is kept between 0 and 100`() {
        // No song is played, so libVLC is never loaded: volume must work without it.
        val volume = VolumeLevel()
        assertEquals(100, volume.value.value)
        volume.set(150)
        assertEquals(100, volume.value.value)
        volume.set(-5)
        assertEquals(0, volume.value.value)
        volume.set(42)
        assertEquals(42, volume.value.value)
    }
}
