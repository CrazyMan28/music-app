package com.crazyman28.musicapp.presence

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs

class PresenceDeciderTest {
    private fun song(key: Long = 1L, start: Long? = 1_000L, paused: Boolean = false) = ListeningActivity(
        trackKey = key, title = "Song $key", artist = "by Someone", artworkUrl = null,
        paused = paused, startedAtMs = start, endsAtMs = start?.plus(180_000L),
    )

    private fun PresenceDecider.step(desired: ListeningActivity?): PresenceAction = next(desired).also { applied(it) }

    @Test
    fun firstSongIsShownAndPlainProgressIsNotResent() {
        val d = PresenceDecider()
        assertIs<PresenceAction.Show>(d.step(song()))
        // Same song a moment later: start drifts by a few ms of rounding only.
        assertEquals(PresenceAction.Nothing, d.step(song(start = 1_150L)))
    }

    @Test
    fun theListenButtonAppearingIsSent() {
        // The queue (and with it the song's YouTube id) can arrive a moment after the song itself.
        val d = PresenceDecider()
        d.step(song())
        val withButton = song().copy(buttonLabel = "Listen on YouTube Music", buttonUrl = "https://music.youtube.com/watch?v=dQw4w9WgXcQ")
        assertIs<PresenceAction.Show>(d.step(withButton))
        assertEquals(PresenceAction.Nothing, d.step(withButton))
    }

    @Test
    fun seekResendsWithTheNewStart() {
        val d = PresenceDecider()
        d.step(song(start = 1_000L))
        val action = d.step(song(start = -59_000L)) // jumped forward a minute
        assertIs<PresenceAction.Show>(action)
        assertEquals(-59_000L, action.activity.startedAtMs)
    }

    @Test
    fun pauseResumeAndTrackChangeAreSent() {
        val d = PresenceDecider()
        d.step(song())
        assertIs<PresenceAction.Show>(d.step(song(start = null, paused = true)))
        assertIs<PresenceAction.Show>(d.step(song(start = 5_000L)))
        assertIs<PresenceAction.Show>(d.step(song(key = 2L, start = 5_000L)))
    }

    @Test
    fun stoppingClearsOnceThenStaysQuiet() {
        val d = PresenceDecider()
        d.step(song())
        assertEquals(PresenceAction.Clear, d.step(null))
        assertEquals(PresenceAction.Nothing, d.step(null))
    }

    @Test
    fun aStatusLeftOverFromAPreviousRunIsClearedOnStart() {
        assertEquals(PresenceAction.Clear, PresenceDecider().next(null))
    }

    @Test
    fun afterAReconnectTheCurrentSongIsSentAgain() {
        val d = PresenceDecider()
        d.step(song())
        d.forget()
        assertIs<PresenceAction.Show>(d.step(song()))
    }
}
