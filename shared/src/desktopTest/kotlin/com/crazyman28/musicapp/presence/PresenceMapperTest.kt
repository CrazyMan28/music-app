package com.crazyman28.musicapp.presence

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PresenceMapperTest {
    private val now = 1_700_000_000_000L
    private val playing = PlaybackUiState(
        connected = true,
        songId = 7L,
        title = "Blinding Lights",
        artist = "The Weeknd",
        artworkUrl = "https://i.ytimg.com/vi/abc/hqdefault.jpg",
        isPlaying = true,
        positionMs = 30_000L,
        durationMs = 200_000L,
    )

    @Test
    fun playingShowsTitleArtistArtAndTheElapsedBar() {
        val a = PresenceMapper.map(playing, now)!!
        assertEquals(7L, a.trackKey)
        assertEquals("Blinding Lights", a.title)
        assertEquals("by The Weeknd", a.artist)
        assertEquals("https://i.ytimg.com/vi/abc/hqdefault.jpg", a.artworkUrl)
        assertEquals(now - 30_000L, a.startedAtMs)
        assertEquals(now - 30_000L + 200_000L, a.endsAtMs)
    }

    @Test
    fun pausedKeepsTheSongButStopsTheClock() {
        val a = PresenceMapper.map(playing.copy(isPlaying = false), now)!!
        assertTrue(a.paused)
        assertEquals("Paused · The Weeknd", a.artist)
        assertNull(a.startedAtMs)
        assertNull(a.endsAtMs)
    }

    @Test
    fun stoppedShowsNothing() {
        assertNull(PresenceMapper.map(PlaybackUiState(connected = true), now))
    }

    @Test
    fun unknownDurationCountsUpOnly() {
        val a = PresenceMapper.map(playing.copy(durationMs = 0L), now)!!
        assertEquals(now - 30_000L, a.startedAtMs)
        assertNull(a.endsAtMs)
    }

    @Test
    fun textIsFittedToDiscordsLimits() {
        val a = PresenceMapper.map(playing.copy(title = "X", artist = ""), now)!!
        assertTrue(a.title.length >= 2)
        assertEquals("by Unknown artist", a.artist)
        val long = PresenceMapper.map(playing.copy(title = "a".repeat(300)), now)!!
        assertEquals(128, long.title.length)
    }

    @Test
    fun onlyPublicHttpsArtworkIsSent() {
        assertNull(PresenceMapper.map(playing.copy(artworkUrl = "file:///data/cover.jpg"), now)!!.artworkUrl)
        assertNull(PresenceMapper.map(playing.copy(artworkUrl = "http://example.com/a.jpg"), now)!!.artworkUrl)
        assertNull(PresenceMapper.map(playing.copy(artworkUrl = null), now)!!.artworkUrl)
    }

    @Test
    fun bufferingIsNotShownAsPaused() {
        val buffering = PresenceMapper.map(
            PlaybackUiState(songId = 3, title = "Song", artist = "Artist", isPlaying = false, isBuffering = true, positionMs = 1_000, durationMs = 10_000),
            nowMs = 50_000,
        )!!
        assertFalse(buffering.paused)
        assertEquals(49_000, buffering.startedAtMs)
    }
    private fun song(id: Long, videoId: String) = SongEntity(
        id = id, title = "Song $id", artist = "Artist", sourceVideoId = videoId, localUri = "file:///s$id.m4a",
        durationMs = 200_000L, addedAt = 0L, sourceFormat = "m4a",
    )

    @Test
    fun aYouTubeSongGetsAListenOnYouTubeMusicButton() {
        val state = playing.copy(queue = listOf(song(3, "aaaaaaaaaaa"), song(7, "dQw4w9WgXcQ")), currentIndex = 1)
        val a = PresenceMapper.map(state, now)!!
        assertEquals("Listen on YouTube Music", a.buttonLabel)
        assertEquals("https://music.youtube.com/watch?v=dQw4w9WgXcQ", a.buttonUrl)
    }

    @Test
    fun theButtonFollowsTheSongIdNotTheQueueIndex() {
        // Shuffle or a queue edit can leave currentIndex pointing elsewhere for a moment.
        val state = playing.copy(queue = listOf(song(7, "dQw4w9WgXcQ"), song(3, "aaaaaaaaaaa")), currentIndex = 1)
        assertEquals("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PresenceMapper.map(state, now)!!.buttonUrl)
    }

    @Test
    fun aSongWithoutAYouTubeIdHasNoButton() {
        val imported = playing.copy(queue = listOf(song(7, "local-abcdefghijklmnopqrstuvwxyz")))
        assertNull(PresenceMapper.map(imported, now)!!.buttonUrl)
        assertNull(PresenceMapper.map(imported, now)!!.buttonLabel)
        assertNull(PresenceMapper.map(playing, now)!!.buttonUrl) // not in the queue
    }

    @Test
    fun theButtonStaysWhilePaused() {
        val state = playing.copy(isPlaying = false, queue = listOf(song(7, "dQw4w9WgXcQ")))
        assertEquals("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PresenceMapper.map(state, now)!!.buttonUrl)
    }
}
