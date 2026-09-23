package com.crazyman28.musicapp.data.ranking

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class JunkFilterTest {

    private fun c(title: String, sec: Long? = 180) =
        SongCandidate(videoId = title.hashCode().toString(), title = title, channelName = "ch", durationSec = sec, thumbnailUrl = null, source = CandidateSource.NEWPIPE)

    @Test
    fun `flags numbered and yearly compilations even when short enough`() {
        // The real-world case: a 14-minute "20 songs" video that downloaded as one "song".
        assertTrue(JunkFilter.isLikelyCompilation(c("TOP 20 BRAZILIAN/VIRAL PHONK/FUNK SONGS 2025", 14 * 60)))
        assertTrue(JunkFilter.isLikelyCompilation(c("Best Phonk Songs 2024", 6 * 60)))
        assertTrue(JunkFilter.isLikelyCompilation(c("10 best tracks for the gym")))
    }

    @Test
    fun `flags playlist style uploads and long mixes`() {
        assertTrue(JunkFilter.isLikelyCompilation(c("Aggressive Phonk Playlist")))
        assertTrue(JunkFilter.isLikelyCompilation(c("Nonstop Drift Phonk")))
        assertTrue(JunkFilter.isLikelyCompilation(c("Phonk Mix", 25 * 60)))
        assertTrue(JunkFilter.isLikelyCompilation(c("Phonk Mix", 12 * 60)))
        assertTrue(JunkFilter.isLikelyCompilation(c("Murder in my mind 1 hour loop")))
    }

    @Test
    fun `keeps real single songs`() {
        assertFalse(JunkFilter.isLikelyCompilation(c("Kordhell - Murder In My Mind")))
        assertFalse(JunkFilter.isLikelyCompilation(c("MURDER IN MY MIND (Slowed + Reverb)", 188)))
        assertFalse(JunkFilter.isLikelyCompilation(c("Close Eyes (Remix)")))
        assertFalse(JunkFilter.isLikelyCompilation(c("Blinding Lights (Radio Mix)", 200)))
        assertFalse(JunkFilter.isLikelyCompilation(c("22 - Taylor Swift", 230)))
        assertFalse(JunkFilter.isLikelyCompilation(c("Unknown duration song", null)))
    }

    @Test
    fun `drop keeps order of the singles`() {
        val list = listOf(c("A song"), c("20 phonk songs"), c("Another song"))
        assertEquals(listOf("A song", "Another song"), JunkFilter.dropObviousJunk(list).map { it.title })
    }
}
