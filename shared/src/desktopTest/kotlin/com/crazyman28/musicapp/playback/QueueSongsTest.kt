package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals

/**
 * The player can hold items this process never queued itself: after a headset or car "resume" of a
 * killed app, the playback service fills the player straight from the saved point. The songs behind
 * them must still be found, or the queue screen, the resume point and Discord's button go empty.
 */
class QueueSongsTest {
    private fun song(id: Long) = SongEntity(
        id = id, title = "Song $id", artist = "Artist", sourceVideoId = "v$id", localUri = "file:///s$id.m4a",
        durationMs = 200_000L, addedAt = 0L, sourceFormat = "m4a",
    )

    @Test
    fun itemsTheAppQueuedItselfNeedNoLookup() = runTest {
        var loads = 0
        val songs = QueueSongs { loads++; emptyList() }.resolve(listOf("2", "1"), known = listOf(song(1), song(2)))
        assertEquals(listOf(2L, 1L), songs.map { it.id })
        assertEquals(0, loads)
    }

    @Test
    fun itemsPutThereByTheServiceAreLookedUpInTheLibrary() = runTest {
        var loads = 0
        val songs = QueueSongs { loads++; listOf(song(1), song(2), song(3)) }.resolve(listOf("3", "1"), known = emptyList())
        assertEquals(listOf(3L, 1L), songs.map { it.id })
        assertEquals(1, loads)
    }

    @Test
    fun songsNoLongerInTheLibraryAreLeftOut() = runTest {
        val songs = QueueSongs { listOf(song(1)) }.resolve(listOf("9", "1"), known = emptyList())
        assertEquals(listOf(1L), songs.map { it.id })
    }
}
