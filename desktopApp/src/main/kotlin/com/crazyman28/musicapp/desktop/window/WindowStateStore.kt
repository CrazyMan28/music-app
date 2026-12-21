package com.crazyman28.musicapp.desktop.window

import java.io.File
import java.io.StringReader
import java.util.Properties

/** A screen's usable area in window-system coordinates (pixels at 1x, as AWT reports them). */
data class ScreenArea(val x: Int, val y: Int, val width: Int, val height: Int)

/**
 * The main window's size and place, as saved between runs. Sizes are in dp (Compose's window units)
 * and the position in screen coordinates; a null position means "let the OS centre it".
 */
data class SavedWindowState(
    val x: Int? = null,
    val y: Int? = null,
    val width: Int = DEFAULT_WIDTH,
    val height: Int = DEFAULT_HEIGHT,
    val maximized: Boolean = false,
) {
    companion object {
        /** Wide enough for the sidebar layout (840dp breakpoint) on a 1366x768 laptop. */
        const val DEFAULT_WIDTH = 1200
        const val DEFAULT_HEIGHT = 760

        /** Below this the phone layout's controls start clipping. */
        const val MIN_WIDTH = 400
        const val MIN_HEIGHT = 560
    }
}

/**
 * Remembers the main window between runs in `window-state.properties` in the app's data directory.
 * A plain file rather than java.util.prefs, so it travels with the rest of the app's data and a
 * broken value can be fixed by deleting one file.
 */
class WindowStateStore(private val file: File) {
    fun load(): SavedWindowState =
        runCatching { file.takeIf { it.isFile }?.readText()?.let(::decode) }.getOrNull() ?: SavedWindowState()

    /** Best effort: a read-only data directory must never stop the app from closing. */
    fun save(state: SavedWindowState) {
        runCatching {
            file.parentFile?.mkdirs()
            val temp = File(file.parentFile, "${file.name}.tmp")
            temp.writeText(encode(state))
            if (!temp.renameTo(file)) {
                file.delete()
                temp.renameTo(file)
            }
        }
    }

    companion object {
        const val FILE_NAME = "window-state.properties"

        fun encode(state: SavedWindowState): String = buildString {
            state.x?.let { appendLine("x=$it") }
            state.y?.let { appendLine("y=$it") }
            appendLine("width=${state.width}")
            appendLine("height=${state.height}")
            appendLine("maximized=${state.maximized}")
        }

        /** Null when [text] is not a saved window state (missing keys, garbage). */
        fun decode(text: String): SavedWindowState? {
            val props = runCatching { Properties().apply { load(StringReader(text)) } }.getOrNull() ?: return null
            val width = props.getProperty("width")?.trim()?.toIntOrNull() ?: return null
            val height = props.getProperty("height")?.trim()?.toIntOrNull() ?: return null
            val x = props.getProperty("x")?.trim()?.toIntOrNull()
            val y = props.getProperty("y")?.trim()?.toIntOrNull()
            return SavedWindowState(
                // A position is only meaningful as a pair.
                x = x.takeIf { y != null },
                y = y.takeIf { x != null },
                width = width,
                height = height,
                maximized = props.getProperty("maximized")?.trim().toBoolean(),
            )
        }

        /**
         * Makes a saved state safe to apply on the screens attached now: the size is kept within the
         * minimum and the largest screen, and a position whose title bar would be off every screen
         * (a monitor was unplugged) is dropped so the window opens centred instead.
         */
        fun sanitize(state: SavedWindowState, screens: List<ScreenArea>): SavedWindowState {
            val maxWidth = screens.maxOfOrNull { it.width }?.coerceAtLeast(SavedWindowState.MIN_WIDTH) ?: Int.MAX_VALUE
            val maxHeight = screens.maxOfOrNull { it.height }?.coerceAtLeast(SavedWindowState.MIN_HEIGHT) ?: Int.MAX_VALUE
            val sized = state.copy(
                width = state.width.coerceIn(SavedWindowState.MIN_WIDTH, maxWidth),
                height = state.height.coerceIn(SavedWindowState.MIN_HEIGHT, maxHeight),
            )
            val x = sized.x ?: return sized
            val y = sized.y ?: return sized
            if (screens.isEmpty()) return sized
            return if (screens.any { titleBarVisibleOn(it, x, y, sized.width) }) sized else sized.copy(x = null, y = null)
        }

        /** How much of the title bar must be on a screen for the user to grab and move the window. */
        private const val GRAB_WIDTH = 120
        private const val TITLE_BAR_HEIGHT = 32

        private fun titleBarVisibleOn(screen: ScreenArea, x: Int, y: Int, width: Int): Boolean {
            val visibleWidth = minOf(x + width, screen.x + screen.width) - maxOf(x, screen.x)
            val titleBarOnScreen = y >= screen.y && y + TITLE_BAR_HEIGHT <= screen.y + screen.height
            return visibleWidth >= GRAB_WIDTH && titleBarOnScreen
        }
    }
}
