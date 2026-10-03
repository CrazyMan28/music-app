package com.crazyman28.musicapp.data.db

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlinx.coroutines.runBlocking

/**
 * Two devices that each append a song to the same playlist while offline both pick the next free
 * position, so the positions tie. Every device must still show the same order.
 */
class PlaylistOrderingTest {
    private suspend fun order(t: TestDatabase, playlistId: Long) =
        t.db.playlistSongCrossRefDao().getSongsForPlaylistOnce(playlistId).map { it.sourceVideoId }

    @Test
    fun `position decides first`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val playlist = t.db.playlistDao().insert(PlaylistEntity(name = "Mix", createdAt = 1))
            val a = t.db.songDao().insert(song("aaaaaaaaaaa"))
            val b = t.db.songDao().insert(song("bbbbbbbbbbb"))
            // The later-added, later-named song has the lower position, so it must still come first.
            t.db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlist, a, position = 1, addedAt = 1))
            t.db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlist, b, position = 0, addedAt = 99))

            assertEquals(listOf("bbbbbbbbbbb", "aaaaaaaaaaa"), order(t, playlist))
        }
    }

    @Test
    fun `a tie on position is broken by when the song was added`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val playlist = t.db.playlistDao().insert(PlaylistEntity(name = "Mix", createdAt = 1))
            val a = t.db.songDao().insert(song("aaaaaaaaaaa"))
            val b = t.db.songDao().insert(song("bbbbbbbbbbb"))
            t.db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlist, a, position = 0, addedAt = 200))
            t.db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlist, b, position = 0, addedAt = 100))

            assertEquals(listOf("bbbbbbbbbbb", "aaaaaaaaaaa"), order(t, playlist))
        }
    }

    @Test
    fun `a tie on position and time is broken by video id so every device agrees`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val playlist = t.db.playlistDao().insert(PlaylistEntity(name = "Mix", createdAt = 1))
            // Insert in the opposite order to the expected result, with different local row ids.
            val b = t.db.songDao().insert(song("bbbbbbbbbbb"))
            val a = t.db.songDao().insert(song("aaaaaaaaaaa"))
            t.db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlist, b, position = 0, addedAt = 100))
            t.db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlist, a, position = 0, addedAt = 100))

            assertEquals(listOf("aaaaaaaaaaa", "bbbbbbbbbbb"), order(t, playlist))
        }
    }
}
