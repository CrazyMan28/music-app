package com.crazyman28.musicapp.desktop.input

import androidx.compose.ui.input.key.Key

/** What a keyboard shortcut asks the app to do. */
enum class ShortcutAction {
    TOGGLE_PLAY,
    SEEK_BACK,
    SEEK_FORWARD,
    PREVIOUS,
    NEXT,
    VOLUME_UP,
    VOLUME_DOWN,
    FOCUS_SEARCH,
    TOGGLE_MINI_PLAYER,
}

/** The modifier keys held with a key press. `primary` is Ctrl (Cmd on macOS). */
data class KeyModifiers(
    val primary: Boolean = false,
    val shift: Boolean = false,
    val alt: Boolean = false,
)

object KeyboardShortcuts {
    /** How far Left/Right jump within the current song. */
    const val SEEK_STEP_MS: Long = 5_000L

    /** How much Ctrl+Up/Down changes the volume (on a 0..100 scale). */
    const val VOLUME_STEP: Int = 5

    /**
     * Maps a key press to an app action, or null when the key is not a shortcut.
     *
     * [textInputFocused] is true while a text field has focus. Space and the bare/word-jump arrows
     * then belong to the text field (typing a space, moving the caret), so they are not shortcuts;
     * chords that a text field has no use for (Ctrl+F, Ctrl+Up/Down, Ctrl+M) still work.
     */
    fun actionFor(key: Key, modifiers: KeyModifiers, textInputFocused: Boolean): ShortcutAction? {
        // Alt and Shift chords belong to the OS, menus and text selection; none of ours use them.
        if (modifiers.alt || modifiers.shift) return null
        return if (modifiers.primary) {
            when (key) {
                Key.F -> ShortcutAction.FOCUS_SEARCH
                Key.M -> ShortcutAction.TOGGLE_MINI_PLAYER
                Key.DirectionUp -> ShortcutAction.VOLUME_UP
                Key.DirectionDown -> ShortcutAction.VOLUME_DOWN
                Key.DirectionLeft -> ShortcutAction.PREVIOUS.unlessTyping(textInputFocused)
                Key.DirectionRight -> ShortcutAction.NEXT.unlessTyping(textInputFocused)
                else -> null
            }
        } else {
            when (key) {
                Key.Spacebar -> ShortcutAction.TOGGLE_PLAY.unlessTyping(textInputFocused)
                Key.DirectionLeft -> ShortcutAction.SEEK_BACK.unlessTyping(textInputFocused)
                Key.DirectionRight -> ShortcutAction.SEEK_FORWARD.unlessTyping(textInputFocused)
                else -> null
            }
        }
    }

    private fun ShortcutAction.unlessTyping(textInputFocused: Boolean): ShortcutAction? = takeUnless { textInputFocused }

    /** Where a ±[deltaMs] seek lands: never before the start, never past the end of a known duration. */
    fun seekTarget(positionMs: Long, durationMs: Long, deltaMs: Long): Long {
        val target = (positionMs + deltaMs).coerceAtLeast(0L)
        return if (durationMs > 0L) target.coerceAtMost(durationMs) else target
    }

    /** The volume after one step [up] or down, kept within 0..100. */
    fun steppedVolume(volume: Int, up: Boolean): Int =
        (volume + if (up) VOLUME_STEP else -VOLUME_STEP).coerceIn(0, 100)
}
