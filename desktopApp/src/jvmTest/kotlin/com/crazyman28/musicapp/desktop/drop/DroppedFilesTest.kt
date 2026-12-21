package com.crazyman28.musicapp.desktop.drop

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals

class DroppedFilesTest {
    @Test
    fun `a linux uri list becomes files`() {
        val text = "# dragged from Nautilus\r\nfile:///home/me/Music/Daft%20Punk%20-%20Voyager.mp3\r\nfile:///home/me/Music/Album/\r\n"
        assertEquals(
            listOf(File("/home/me/Music/Daft Punk - Voyager.mp3"), File("/home/me/Music/Album")),
            DroppedFiles.parseUriList(text),
        )
    }

    @Test
    fun `non-file uris and blank lines are ignored`() {
        assertEquals(emptyList(), DroppedFiles.parseUriList("https://example.com/a.mp3\n\n  \nsmb://nas/share/b.mp3"))
    }

    @Test
    fun `a malformed line does not lose the rest`() {
        assertEquals(listOf(File("/tmp/a.mp3")), DroppedFiles.parseUriList("file://%zz\nfile:///tmp/a.mp3"))
    }
}
