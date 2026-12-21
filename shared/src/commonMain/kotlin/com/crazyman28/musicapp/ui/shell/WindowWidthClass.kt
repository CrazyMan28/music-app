package com.crazyman28.musicapp.ui.shell

import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * Material's window width size classes, computed from the width the shell is given. Only the
 * desktop app opts into a layout per class (see [AppShell]'s `desktop` parameter); phones always
 * get the compact layout, so their screens are unchanged.
 */
enum class WindowWidthClass {
    /** Phones in portrait; under 600dp. */
    COMPACT,

    /** Small tablets, a narrow desktop window; 600-839dp. */
    MEDIUM,

    /** 840dp and up: room for a sidebar and a full-width player bar. */
    EXPANDED,
    ;

    companion object {
        fun fromWidth(width: Dp): WindowWidthClass = when {
            width < 600.dp -> COMPACT
            width < 840.dp -> MEDIUM
            else -> EXPANDED
        }
    }
}
