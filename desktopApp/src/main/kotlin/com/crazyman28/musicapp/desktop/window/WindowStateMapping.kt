package com.crazyman28.musicapp.desktop.window

import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.WindowPlacement
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.WindowState
import kotlin.math.roundToInt

/** Converts between Compose's live [WindowState] and what [WindowStateStore] keeps. */
object WindowStateMapping {
    /**
     * The state to save. While maximised (or minimised) the size and place are those of the
     * screen, not the user's window, so the previous floating bounds are kept from [previous].
     */
    fun toSaved(state: WindowState, previous: SavedWindowState): SavedWindowState {
        if (state.isMinimized) return previous
        if (state.placement != WindowPlacement.Floating) return previous.copy(maximized = true)
        val position = state.position
        val placed = position.isSpecified && position !is WindowPosition.Aligned
        return SavedWindowState(
            x = if (placed) position.x.value.roundToInt() else previous.x,
            y = if (placed) position.y.value.roundToInt() else previous.y,
            width = state.size.width.value.roundToInt(),
            height = state.size.height.value.roundToInt(),
            maximized = false,
        )
    }

    /** A Compose window state for [saved] (already sanitised for the attached screens). */
    fun toWindowState(saved: SavedWindowState): WindowState = WindowState(
        placement = if (saved.maximized) WindowPlacement.Maximized else WindowPlacement.Floating,
        position = if (saved.x != null && saved.y != null) {
            WindowPosition(saved.x.dp, saved.y.dp)
        } else {
            WindowPosition.Aligned(androidx.compose.ui.Alignment.Center)
        },
        size = DpSize(saved.width.dp, saved.height.dp),
    )
}
