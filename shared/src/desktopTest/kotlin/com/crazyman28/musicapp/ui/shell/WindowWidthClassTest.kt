package com.crazyman28.musicapp.ui.shell

import androidx.compose.ui.unit.Dp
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

    @Test
    fun `song lists use more columns only in a wide desktop window`() {
        assertEquals(1, songListColumns(WindowWidthClass.COMPACT, 1200.dp), "phones keep one column")
        assertEquals(1, songListColumns(WindowWidthClass.EXPANDED, Dp.Unspecified))
        assertEquals(1, songListColumns(WindowWidthClass.EXPANDED, 616.dp))
        assertEquals(2, songListColumns(WindowWidthClass.EXPANDED, 976.dp))
        assertEquals(3, songListColumns(WindowWidthClass.EXPANDED, 1400.dp))
        assertEquals(3, songListColumns(WindowWidthClass.EXPANDED, 3000.dp))
    }
}
