package com.crazyman28.musicapp.data.backup

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class LibraryBackupCodecTest {

    private val backup = LibraryBackup(
        exportedAt = 123L,
        songs = listOf(
            BackupSong("a", "Blinding Lights", "The Weeknd", "https://t/a.jpg", 200_000, 1),
            BackupSong("b", "Close Eyes", "DVRST"),
            BackupSong("c", "Numb", "Linkin Park"),
        ),
        playlists = listOf(
            BackupPlaylist("Gym", videoIds = listOf("b", "a", "missing")),
            BackupPlaylist("Liked Songs", liked = true, videoIds = listOf("c")),
        ),
    )

    @Test
    fun `round trips through json`() {
        val decoded = LibraryBackupCodec.decode(LibraryBackupCodec.encode(backup))
        assertEquals(backup, decoded)
    }

    @Test
    fun `rejects files that are not library backups`() {
        assertNull(LibraryBackupCodec.decode("""{"format":"something-else","songs":[{"videoId":"x","title":"t"}]}"""))
        assertNull(LibraryBackupCodec.decode("not json"))
        assertNull(LibraryBackupCodec.decode("""{"format":"music-app-library"}"""))
    }

    @Test
    fun `tolerates unknown fields and drops blank or duplicate songs`() {
        val text = """
            {"format":"music-app-library","version":9,"future":true,
             "songs":[{"videoId":"a","title":"A","extra":1},{"videoId":"a","title":"A again"},{"videoId":"","title":"none"}]}
        """.trimIndent()
        val decoded = LibraryBackupCodec.decode(text)
        assertNotNull(decoded)
        assertEquals(listOf("a"), decoded!!.songs.map { it.videoId })
    }

    @Test
    fun `plan splits local and missing songs and keeps playlist order`() {
        val plan = LibraryBackupCodec.plan(backup, localVideoIds = setOf("a"))
        assertEquals(setOf("a"), plan.alreadyHere)
        assertEquals(listOf("b", "c"), plan.toDownload.map { it.videoId })
        assertEquals(listOf("b", "a"), plan.playlists.first { it.name == "Gym" }.videoIds)
        assertTrue(plan.playlists.first { it.name == "Liked Songs" }.liked)
    }
}
