package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class MprisMetadataTest {
    private val playing = PlaybackUiState(
        connected = true,
        songId = 42L,
        title = "Voyager",
        artist = "Daft Punk",
        artworkUrl = "https://i.ytimg.com/vi/abc/hqdefault.jpg",
        isPlaying = true,
        positionMs = 12_345L,
        durationMs = 227_000L,
    )

    @Test
    fun `status follows playback`() {
        assertEquals("Playing", MprisMetadata.playbackStatus(playing))
        assertEquals("Paused", MprisMetadata.playbackStatus(playing.copy(isPlaying = false)))
        assertEquals("Stopped", MprisMetadata.playbackStatus(PlaybackUiState(connected = true)))
    }

    @Test
    fun `metadata carries title, artist list, art and length in microseconds`() {
        val metadata = MprisMetadata.metadata(playing)
        assertEquals("/com/crazyman28/musicapp/track/42", metadata["mpris:trackid"])
        assertEquals("Voyager", metadata["xesam:title"])
        assertEquals(listOf("Daft Punk"), metadata["xesam:artist"])
        assertEquals("https://i.ytimg.com/vi/abc/hqdefault.jpg", metadata["mpris:artUrl"])
        assertEquals(227_000_000L, metadata["mpris:length"])
    }

    @Test
    fun `unknown fields are left out`() {
        val metadata = MprisMetadata.metadata(playing.copy(artist = " ", artworkUrl = null, durationMs = 0L))
        assertFalse("xesam:artist" in metadata)
        assertFalse("mpris:artUrl" in metadata)
        assertFalse("mpris:length" in metadata)
        assertTrue("xesam:title" in metadata)
    }

    @Test
    fun `art that is not a url the desktop can load is left out`() {
        assertFalse("mpris:artUrl" in MprisMetadata.metadata(playing.copy(artworkUrl = "content://media/1")))
        assertEquals("file:///tmp/a.jpg", MprisMetadata.metadata(playing.copy(artworkUrl = "file:///tmp/a.jpg"))["mpris:artUrl"])
    }

    @Test
    fun `nothing loaded reports the no-track path only`() {
        assertEquals(mapOf<String, Any>("mpris:trackid" to MprisMetadata.NO_TRACK), MprisMetadata.metadata(PlaybackUiState()))
    }

    @Test
    fun `position is reported in microseconds`() {
        assertEquals(12_345_000L, MprisMetadata.positionMicros(playing))
    }
}
