package com.crazyman28.musicapp.data.ranking

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.SongQuery
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CandidateRankerTest {

    private fun candidate(title: String, channel: String = "Some Channel", durationSec: Long? = 200) =
        SongCandidate(
            videoId = title.hashCode().toString(),
            title = title,
            channelName = channel,
            durationSec = durationSec,
            thumbnailUrl = null,
            source = CandidateSource.YOUTUBE_API,
        )

    private val query = SongQuery(
        title = "Blinding Lights",
        artist = "The Weeknd",
        alternates = emptyList(),
        searchQuery = "Blinding Lights The Weeknd",
    )

    @Test
    fun `official audio ranks above reaction video`() {
        val official = candidate("The Weeknd - Blinding Lights (Official Audio)")
        val reaction = candidate("Blinding Lights REACTION")

        val ranked = CandidateRanker.rank(listOf(reaction, official), query)

        assertEquals(official.title, ranked.first().title)
    }

    @Test
    fun `artist channel match gets a bonus`() {
        val artistChannel = candidate("Blinding Lights", channel = "The Weeknd")
        val randomChannel = candidate("Blinding Lights", channel = "Random Uploads")

        val ranked = CandidateRanker.rank(listOf(randomChannel, artistChannel), query)

        assertEquals("The Weeknd", ranked.first().channelName)
    }

    @Test
    fun `bad words are penalized below good matches`() {
        val tutorial = candidate("How to play Blinding Lights on guitar TUTORIAL")
        val official = candidate("Blinding Lights (Official Video)")

        val ranked = CandidateRanker.rank(listOf(tutorial, official), query)

        // Compare by title, not indexOf(candidate) - rank() returns copies with a new `score`,
        // and SongCandidate's data-class equals() includes that field, so indexOf would never match.
        val officialIndex = ranked.indexOfFirst { it.title == official.title }
        val tutorialIndex = ranked.indexOfFirst { it.title == tutorial.title }
        assertTrue(officialIndex < tutorialIndex)
    }

    @Test
    fun `empty candidate list returns empty`() {
        assertEquals(emptyList<SongCandidate>(), CandidateRanker.rank(emptyList(), query))
    }

    @Test
    fun `nothing scoring well falls back to original order`() {
        val a = candidate("Completely Unrelated Video Title")
        val b = candidate("Another Unrelated Clip")

        val ranked = CandidateRanker.rank(listOf(a, b), query)

        assertEquals(listOf(a.title, b.title), ranked.map { it.title })
    }

    @Test
    fun `junk filter drops long compilations`() {
        val shortSong = candidate("Blinding Lights", durationSec = 200)
        val longCompilation = candidate("Blinding Lights 1 HOUR LOOP", durationSec = 3700)

        val filtered = JunkFilter.dropObviousJunk(listOf(shortSong, longCompilation))

        assertEquals(listOf(shortSong), filtered)
    }

    @Test
    fun `junk filter keeps candidates with unknown duration`() {
        val unknownDuration = candidate("Blinding Lights", durationSec = null)

        val filtered = JunkFilter.dropObviousJunk(listOf(unknownDuration))

        assertEquals(listOf(unknownDuration), filtered)
    }
}
