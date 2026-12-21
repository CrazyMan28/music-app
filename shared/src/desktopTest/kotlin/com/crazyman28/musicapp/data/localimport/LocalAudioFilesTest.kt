package com.crazyman28.musicapp.data.localimport

import java.io.File
import java.nio.file.Files
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class LocalAudioFilesTest {
    private val root: File = Files.createTempDirectory("local-audio").toFile()

    @AfterTest
    fun cleanUp() {
        root.deleteRecursively()
    }

    private fun file(path: String) = File(root, path).apply { parentFile.mkdirs(); writeText(path) }

    @Test
    fun `common audio extensions are songs, in any case`() {
        listOf("a.mp3", "b.M4A", "c.flac", "d.ogg", "e.opus", "f.wav", "g.aac").forEach {
            assertTrue(LocalAudioFiles.isAudio(File(it)), it)
        }
        listOf("cover.jpg", "notes.txt", "playlist.m3u", "noext", "video.mp4").forEach {
            assertFalse(LocalAudioFiles.isAudio(File(it)), it)
        }
    }

    @Test
    fun `every extension fits the sync blob name rules`() {
        assertTrue(LocalAudioFiles.EXTENSIONS.isNotEmpty())
        LocalAudioFiles.EXTENSIONS.forEach { assertTrue(Regex("[a-z0-9]{2,5}").matches(it), it) }
    }

    @Test
    fun `folders are searched recursively and other files are counted as skipped`() {
        val a = file("Album/01 - One.mp3")
        val b = file("Album/Disc 2/02 - Two.flac")
        file("Album/cover.jpg")
        file("Album/Disc 2/booklet.pdf")
        val loose = file("Loose.ogg")
        val result = LocalAudioFiles.collect(listOf(File(root, "Album"), loose))
        assertEquals(listOf(a, b, loose).map { it.canonicalFile }, result.audio)
        assertEquals(2, result.skipped)
    }

    @Test
    fun `the same file dropped twice is collected once`() {
        val a = file("Album/One.mp3")
        val result = LocalAudioFiles.collect(listOf(a, File(root, "Album"), a))
        assertEquals(listOf(a.canonicalFile), result.audio)
    }

    @Test
    fun `hidden files and folders are passed over`() {
        file(".git/objects/x.mp3")
        file("Album/._One.mp3")
        val one = file("Album/One.mp3")
        assertEquals(listOf(one.canonicalFile), LocalAudioFiles.collect(listOf(root)).audio)
    }

    @Test
    fun `missing paths are ignored`() {
        assertEquals(CollectedAudio(emptyList(), 0), LocalAudioFiles.collect(listOf(File(root, "gone.mp3"))))
    }

    @Test
    fun `titles and artists come from the file name`() {
        assertEquals("Voyager" to "Daft Punk", LocalAudioFiles.titleAndArtist(File("Daft Punk - Voyager.mp3")))
        assertEquals("Voyager" to "Daft Punk", LocalAudioFiles.titleAndArtist(File("03 - Daft Punk - Voyager.flac")))
        assertEquals("Voyager" to "", LocalAudioFiles.titleAndArtist(File("03. Voyager.m4a")))
        assertEquals("Voyager" to "", LocalAudioFiles.titleAndArtist(File("Voyager.ogg")))
        assertEquals("Song_Name" to "", LocalAudioFiles.titleAndArtist(File("Song_Name.mp3")))
        // A name that is only a number stays a title rather than vanishing.
        assertEquals("1999" to "", LocalAudioFiles.titleAndArtist(File("1999.mp3")))
    }
}
