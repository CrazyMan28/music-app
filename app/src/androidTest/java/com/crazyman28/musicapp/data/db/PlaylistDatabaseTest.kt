package com.crazyman28.musicapp.data.db

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class PlaylistDatabaseTest {

    private lateinit var db: AppDatabase
    private lateinit var songDao: SongDao
    private lateinit var playlistDao: PlaylistDao
    private lateinit var crossRefDao: PlaylistSongCrossRefDao

    @Before
    fun setUp() {
        db = Room.inMemoryDatabaseBuilder(ApplicationProvider.getApplicationContext(), AppDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        songDao = db.songDao()
        playlistDao = db.playlistDao()
        crossRefDao = db.playlistSongCrossRefDao()
    }

    @After
    fun tearDown() {
        db.close()
    }

    private fun sampleSong(videoId: String = "abc123") = SongEntity(
        title = "Blinding Lights",
        artist = "The Weeknd",
        sourceVideoId = videoId,
        localUri = "file:///music/$videoId.m4a",
        durationMs = 200_000,
        addedAt = System.currentTimeMillis(),
        sourceFormat = "m4a",
    )

    @Test
    fun createRenameDeletePlaylist() = runBlocking {
        val id = playlistDao.insert(PlaylistEntity(name = "Workout", createdAt = System.currentTimeMillis()))

        assertEquals("Workout", playlistDao.getPlaylistById(id).first()?.name)

        playlistDao.rename(id, "Cardio")
        assertEquals("Cardio", playlistDao.getPlaylistById(id).first()?.name)

        playlistDao.delete(id)
        assertNull(playlistDao.getPlaylistById(id).first())
    }

    @Test
    fun addAndRemoveSongFromPlaylist() = runBlocking {
        val playlistId = playlistDao.insert(PlaylistEntity(name = "Chill", createdAt = System.currentTimeMillis()))
        val songId = songDao.insert(sampleSong())

        crossRefDao.addSongToPlaylist(
            PlaylistSongCrossRef(playlistId = playlistId, songId = songId, position = 0, addedAt = 0L),
        )
        assertEquals(1, crossRefDao.getSongsForPlaylist(playlistId).first().size)

        crossRefDao.removeSongFromPlaylist(playlistId, songId)
        assertTrue(crossRefDao.getSongsForPlaylist(playlistId).first().isEmpty())
    }

    @Test
    fun deletingPlaylistCascadesCrossRefButKeepsSong() = runBlocking {
        val playlistId = playlistDao.insert(PlaylistEntity(name = "Focus", createdAt = System.currentTimeMillis()))
        val songId = songDao.insert(sampleSong())
        crossRefDao.addSongToPlaylist(
            PlaylistSongCrossRef(playlistId = playlistId, songId = songId, position = 0, addedAt = 0L),
        )

        playlistDao.delete(playlistId)

        assertTrue(crossRefDao.getSongsForPlaylist(playlistId).first().isEmpty())
        assertEquals(songId, songDao.getById(songId)?.id)
    }

    @Test
    fun deletingSongCascadesCrossRef() = runBlocking {
        val playlistId = playlistDao.insert(PlaylistEntity(name = "Focus", createdAt = System.currentTimeMillis()))
        val song = sampleSong()
        val songId = songDao.insert(song)
        crossRefDao.addSongToPlaylist(
            PlaylistSongCrossRef(playlistId = playlistId, songId = songId, position = 0, addedAt = 0L),
        )

        songDao.delete(song.copy(id = songId))

        assertTrue(crossRefDao.getSongsForPlaylist(playlistId).first().isEmpty())
    }

    @Test
    fun findBySourceVideoIdDedupesDownloads() = runBlocking {
        songDao.insert(sampleSong(videoId = "dup1"))

        val found = songDao.findBySourceVideoId("dup1")
        val notFound = songDao.findBySourceVideoId("dup2")

        assertEquals("dup1", found?.sourceVideoId)
        assertNull(notFound)
    }
}
