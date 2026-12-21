package com.crazyman28.musicapp.desktop.window

import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class WindowStateStoreTest {
    private val laptop = ScreenArea(0, 0, 1920, 1080)

    @Test
    fun `a saved state survives encode and decode`() {
        val state = SavedWindowState(x = 120, y = -40, width = 1400, height = 900, maximized = true)
        assertEquals(state, WindowStateStore.decode(WindowStateStore.encode(state)))
    }

    @Test
    fun `a state without a position decodes with a null position`() {
        val state = SavedWindowState(width = 900, height = 700)
        assertEquals(state, WindowStateStore.decode(WindowStateStore.encode(state)))
    }

    @Test
    fun `garbage is not a window state`() {
        assertNull(WindowStateStore.decode("width=wide\nheight=tall"))
        assertNull(WindowStateStore.decode(""))
    }

    @Test
    fun `the first run opens at the default size, centred`() {
        val dir = Files.createTempDirectory("window-state").toFile()
        val store = WindowStateStore(dir.resolve(WindowStateStore.FILE_NAME))
        assertEquals(SavedWindowState(), store.load())
        assertNull(store.load().x)
        dir.deleteRecursively()
    }

    @Test
    fun `what was saved is loaded on the next run`() {
        val dir = Files.createTempDirectory("window-state").toFile()
        val file = dir.resolve("nested/${WindowStateStore.FILE_NAME}")
        val state = SavedWindowState(x = 10, y = 20, width = 1000, height = 800, maximized = false)
        WindowStateStore(file).save(state)
        assertEquals(state, WindowStateStore(file).load())
        dir.deleteRecursively()
    }

    @Test
    fun `a corrupt file falls back to the default`() {
        val dir = Files.createTempDirectory("window-state").toFile()
        val file = dir.resolve(WindowStateStore.FILE_NAME).apply { writeText("\u0000\u0001 nonsense") }
        assertEquals(SavedWindowState(), WindowStateStore(file).load())
        dir.deleteRecursively()
    }

    @Test
    fun `a window smaller than the minimum is grown to it`() {
        val sane = WindowStateStore.sanitize(SavedWindowState(x = 0, y = 0, width = 100, height = 50), listOf(laptop))
        assertEquals(SavedWindowState.MIN_WIDTH, sane.width)
        assertEquals(SavedWindowState.MIN_HEIGHT, sane.height)
    }

    @Test
    fun `a window larger than every screen is shrunk to the largest`() {
        val sane = WindowStateStore.sanitize(SavedWindowState(x = 0, y = 0, width = 5000, height = 3000), listOf(laptop))
        assertEquals(1920, sane.width)
        assertEquals(1080, sane.height)
    }

    @Test
    fun `a window left on an unplugged monitor reopens centred`() {
        // Saved on a second monitor to the right; only the laptop screen is attached now.
        val sane = WindowStateStore.sanitize(SavedWindowState(x = 2500, y = 100, width = 1200, height = 800), listOf(laptop))
        assertNull(sane.x)
        assertNull(sane.y)
        assertEquals(1200, sane.width)
    }

    @Test
    fun `a window on a second monitor keeps its place while that monitor is attached`() {
        val second = ScreenArea(1920, 0, 2560, 1440)
        val state = SavedWindowState(x = 2500, y = 100, width = 1200, height = 800)
        assertEquals(state, WindowStateStore.sanitize(state, listOf(laptop, second)))
    }

    @Test
    fun `a window whose title bar is above the screen reopens centred`() {
        val sane = WindowStateStore.sanitize(SavedWindowState(x = 100, y = -700, width = 1200, height = 800), listOf(laptop))
        assertNull(sane.x)
    }

    @Test
    fun `without screen information the size rules still apply`() {
        val sane = WindowStateStore.sanitize(SavedWindowState(x = 5, y = 5, width = 10, height = 10), emptyList())
        assertEquals(SavedWindowState.MIN_WIDTH, sane.width)
        assertEquals(5, sane.x)
    }
}
