package com.crazyman28.musicapp.presence

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PresenceFieldsTest {
    private val playing = ListeningActivity(
        trackKey = 7L, title = "Blinding Lights", artist = "by The Weeknd",
        artworkUrl = "https://i.ytimg.com/vi/abc/hqdefault.jpg", paused = false,
        startedAtMs = 1_700_000_000_000L, endsAtMs = 1_700_000_200_000L,
        buttonLabel = "Listen on YouTube Music", buttonUrl = "https://music.youtube.com/watch?v=dQw4w9WgXcQ",
    )

    @Test
    fun aPlayingSongIsAFullPlayerCard() {
        val f = PresenceFields.of(playing)
        assertEquals("Blinding Lights", f.details)
        assertEquals("by The Weeknd", f.state)
        assertEquals("https://i.ytimg.com/vi/abc/hqdefault.jpg", f.largeImage)
        assertEquals("Blinding Lights", f.largeText)
        assertEquals("musicapp_logo", f.smallImage)
        assertEquals("MusicApp", f.smallText)
        assertEquals(1_700_000_000_000L, f.startMs)
        assertEquals(1_700_000_200_000L, f.endMs)
        assertEquals("Listen on YouTube Music", f.buttonLabel)
        assertEquals("https://music.youtube.com/watch?v=dQw4w9WgXcQ", f.buttonUrl)
    }

    @Test
    fun pausedWithoutArtShowsTheLogoAndNoClock() {
        val f = PresenceFields.of(playing.copy(paused = true, artworkUrl = null, startedAtMs = null, endsAtMs = null))
        assertEquals("musicapp_logo", f.largeImage)
        assertNull(f.smallImage)
        assertNull(f.smallText)
        assertEquals(0L, f.startMs)
        assertEquals(0L, f.endMs)
        assertEquals("the button stays while paused", "https://music.youtube.com/watch?v=dQw4w9WgXcQ", f.buttonUrl)
    }

    @Test
    fun aButtonNeedsBothALabelAndALink() {
        assertNull(PresenceFields.of(playing.copy(buttonUrl = null)).buttonLabel)
        assertNull(PresenceFields.of(playing.copy(buttonLabel = null)).buttonUrl)
    }
}
