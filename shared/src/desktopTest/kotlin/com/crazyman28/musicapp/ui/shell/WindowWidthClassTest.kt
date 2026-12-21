package com.crazyman28.musicapp.ui.shell

import androidx.compose.ui.unit.dp
import kotlin.test.Test
import kotlin.test.assertEquals

class WindowWidthClassTest {
    @Test
    fun `widths map to material size classes`() {
        assertEquals(WindowWidthClass.COMPACT, WindowWidthClass.fromWidth(480.dp))
        assertEquals(WindowWidthClass.COMPACT, WindowWidthClass.fromWidth(599.dp))
        assertEquals(WindowWidthClass.MEDIUM, WindowWidthClass.fromWidth(600.dp))
        assertEquals(WindowWidthClass.MEDIUM, WindowWidthClass.fromWidth(839.dp))
        assertEquals(WindowWidthClass.EXPANDED, WindowWidthClass.fromWidth(840.dp))
        assertEquals(WindowWidthClass.EXPANDED, WindowWidthClass.fromWidth(1920.dp))
    }
}
