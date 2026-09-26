package com.crazyman28.musicapp.data.aichat

import com.crazyman28.musicapp.data.mistral.toolParams
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class LibraryChatToolsTest {
    @Test
    fun toolDefinitionsCoverLibraryActions() {
        val names = LibraryChatTools.DEFINITIONS.map { it.function.name }.toSet()
        assertTrue("list_library" in names)
        assertTrue("search_playlists" in names)
        assertTrue("create_playlist" in names)
        assertTrue("delete_song" in names)
        assertTrue("label_song" in names)
        assertTrue("search_online" in names)
        assertTrue("download_song" in names)
        assertTrue("organize_by_artist" in names)
        assertEquals(19, names.size)
    }

    @Test
    fun toolParamsMarksRequiredFields() {
        val schema = toolParams(
            "query" to com.crazyman28.musicapp.data.mistral.stringProp("q"),
            required = listOf("query"),
        )
        val required = schema["required"].toString()
        assertTrue(required.contains("query"))
    }
}
