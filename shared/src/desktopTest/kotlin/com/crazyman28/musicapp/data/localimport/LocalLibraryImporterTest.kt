package com.crazyman28.musicapp.data.localimport

import com.crazyman28.musicapp.data.db.TestDatabase
import com.crazyman28.musicapp.sync.protocol.BlobNames
import java.io.File
import java.net.URI
import java.nio.file.Files
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertTrue
import kotlinx.coroutines.runBlocking

class LocalLibraryImporterTest {
    private val database = TestDatabase()
    private val source: File = Files.createTempDirectory("dropped").toFile()
    private val musicDir: File = Files.createTempDirectory("music").toFile()
    private val importer = LocalLibraryImporter(database.db.songDao(), { musicDir }, now = { 1_234L })

    @AfterTest
    fun cleanUp() {
        database.close()
        source.deleteRecursively()
        musicDir.deleteRecursively()
    }

    private fun audio(path: String, content: String = path) = File(source, path).apply { parentFile.mkdirs(); writeText(content) }

    @Test
    fun `a dropped file is copied into the music folder and added as a song`(): Unit = runBlocking {
        val original = audio("Daft Punk - Voyager.mp3")
        val result = importer.import(listOf(original))
        assertEquals(LocalImportResult(imported = 1), result)

        val song = database.db.songDao().getAllOnce().single()
        assertEquals("Voyager", song.title)
        assertEquals("Daft Punk", song.artist)
        assertEquals("mp3", song.sourceFormat)
        assertEquals(1_234L, song.addedAt)
        assertTrue(song.sourceVideoId.startsWith(LocalLibraryImporter.KEY_PREFIX))
        val copy = File(URI(song.localUri))
        assertEquals(musicDir.canonicalFile, copy.parentFile.canonicalFile)
        assertEquals(original.readText(), copy.readText())
        assertTrue(original.isFile, "the user's original is left where it was")
        assertNotNull(BlobNames.parse(copy.name), "the copy is named so it can sync")
    }

    @Test
    fun `a folder imports every song inside it and counts the rest`(): Unit = runBlocking {
        audio("Album/01 - One.mp3")
        audio("Album/CD2/02 - Two.flac")
        audio("Album/cover.jpg")
        val result = importer.import(listOf(File(source, "Album")))
        assertEquals(LocalImportResult(imported = 2, notAudio = 1), result)
        assertEquals(setOf("One", "Two"), database.db.songDao().getAllOnce().map { it.title }.toSet())
    }

    @Test
    fun `the same song dropped again is not added twice`(): Unit = runBlocking {
        audio("A/Song.mp3", content = "same bytes")
        audio("B/Song copy.mp3", content = "same bytes")
        assertEquals(LocalImportResult(imported = 1, alreadyInLibrary = 1), importer.import(listOf(source)))
        assertEquals(LocalImportResult(alreadyInLibrary = 2), importer.import(listOf(source)))
        assertEquals(1, database.db.songDao().getAllOnce().size)
        assertEquals(1, musicDir.listFiles()!!.size)
    }

    @Test
    fun `snackbar messages say what happened`() {
        assertEquals("Added 1 song", LocalImportResult(imported = 1).message)
        assertEquals("Added 3 songs · 1 already in your library", LocalImportResult(imported = 3, alreadyInLibrary = 1).message)
        assertEquals("Already in your library", LocalImportResult(alreadyInLibrary = 2).message)
        assertEquals("Added 2 songs · 1 couldn't be added", LocalImportResult(imported = 2, failed = 1).message)
        assertEquals("No audio files found", LocalImportResult(notAudio = 4).message)
        assertEquals("No audio files found", LocalImportResult().message)
    }
}
