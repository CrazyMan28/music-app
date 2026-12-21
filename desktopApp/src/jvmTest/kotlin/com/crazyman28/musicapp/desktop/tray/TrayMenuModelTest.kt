package com.crazyman28.musicapp.desktop.tray

import kotlin.test.Test
import kotlin.test.assertEquals

class TrayMenuModelTest {
    @Test
    fun `the menu offers transport, window and quit entries`() {
        val entries = TrayMenuModel.entries(isPlaying = true, hasMedia = true, miniPlayerOpen = false)
        assertEquals(
            listOf("Pause", "Next", "Previous", null, "Show MusicApp", "Mini player", null, "Quit"),
            entries.map { it.label },
        )
        assertEquals(false, entries.first { it.id == TrayAction.MINI_PLAYER }.checked)
    }

    @Test
    fun `the first entry says play while paused and the mini player shows its state`() {
        val entries = TrayMenuModel.entries(isPlaying = false, hasMedia = true, miniPlayerOpen = true)
        assertEquals("Play", entries.first().label)
        assertEquals(true, entries.first { it.id == TrayAction.MINI_PLAYER }.checked)
    }

    @Test
    fun `transport entries are disabled with nothing loaded`() {
        val entries = TrayMenuModel.entries(isPlaying = false, hasMedia = false, miniPlayerOpen = false)
        listOf(TrayAction.PLAY_PAUSE, TrayAction.NEXT, TrayAction.PREVIOUS).forEach { id ->
            assertEquals(false, entries.first { it.id == id }.enabled, id.name)
        }
        assertEquals(true, entries.first { it.id == TrayAction.SHOW }.enabled)
    }

    @Test
    fun `the tooltip names the song`() {
        assertEquals("Voyager - Daft Punk", TrayMenuModel.tooltip("Voyager", "Daft Punk", hasMedia = true))
        assertEquals("Voyager", TrayMenuModel.tooltip("Voyager", "", hasMedia = true))
        assertEquals("MusicApp", TrayMenuModel.tooltip("", "", hasMedia = false))
    }
}
