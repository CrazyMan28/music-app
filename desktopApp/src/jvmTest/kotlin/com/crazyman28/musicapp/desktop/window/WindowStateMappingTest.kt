package com.crazyman28.musicapp.desktop.window

import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.WindowPlacement
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.WindowState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class WindowStateMappingTest {
    @Test
    fun `a floating window saves its size and place`() {
        val state = WindowState(placement = WindowPlacement.Floating, position = WindowPosition(30.dp, 40.dp), size = DpSize(1300.dp, 820.dp))
        assertEquals(SavedWindowState(x = 30, y = 40, width = 1300, height = 820, maximized = false), WindowStateMapping.toSaved(state, SavedWindowState()))
    }

    @Test
    fun `a maximised window keeps the floating bounds it had before`() {
        val previous = SavedWindowState(x = 30, y = 40, width = 1300, height = 820)
        val state = WindowState(placement = WindowPlacement.Maximized, position = WindowPosition(0.dp, 0.dp), size = DpSize(1920.dp, 1040.dp))
        assertEquals(previous.copy(maximized = true), WindowStateMapping.toSaved(state, previous))
    }

    @Test
    fun `a minimised window does not overwrite the saved bounds`() {
        val previous = SavedWindowState(x = 30, y = 40, width = 1300, height = 820)
        val state = WindowState(placement = WindowPlacement.Floating, isMinimized = true, position = WindowPosition(-32000.dp, -32000.dp), size = DpSize(160.dp, 28.dp))
        assertEquals(previous, WindowStateMapping.toSaved(state, previous))
    }

    @Test
    fun `a saved state opens where it was, or centred without a position`() {
        val placed = WindowStateMapping.toWindowState(SavedWindowState(x = 30, y = 40, width = 1300, height = 820, maximized = true))
        assertEquals(WindowPosition(30.dp, 40.dp), placed.position)
        assertEquals(DpSize(1300.dp, 820.dp), placed.size)
        assertEquals(WindowPlacement.Maximized, placed.placement)

        val centred = WindowStateMapping.toWindowState(SavedWindowState(width = 1200, height = 760))
        assertTrue(centred.position is WindowPosition.Aligned)
        assertEquals(WindowPlacement.Floating, centred.placement)
    }
}
