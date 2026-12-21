package com.crazyman28.musicapp.desktop.input

import androidx.compose.ui.input.key.Key
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class KeyboardShortcutsTest {
    private val none = KeyModifiers()
    private val ctrl = KeyModifiers(primary = true)

    @Test
    fun `space toggles playback when no text field has focus`() {
        assertEquals(ShortcutAction.TOGGLE_PLAY, KeyboardShortcuts.actionFor(Key.Spacebar, none, textInputFocused = false))
    }

    @Test
    fun `space types a space while a text field has focus`() {
        assertNull(KeyboardShortcuts.actionFor(Key.Spacebar, none, textInputFocused = true))
    }

    @Test
    fun `arrows seek and ctrl arrows skip`() {
        assertEquals(ShortcutAction.SEEK_BACK, KeyboardShortcuts.actionFor(Key.DirectionLeft, none, false))
        assertEquals(ShortcutAction.SEEK_FORWARD, KeyboardShortcuts.actionFor(Key.DirectionRight, none, false))
        assertEquals(ShortcutAction.PREVIOUS, KeyboardShortcuts.actionFor(Key.DirectionLeft, ctrl, false))
        assertEquals(ShortcutAction.NEXT, KeyboardShortcuts.actionFor(Key.DirectionRight, ctrl, false))
    }

    @Test
    fun `arrows move the caret while typing`() {
        assertNull(KeyboardShortcuts.actionFor(Key.DirectionLeft, none, true))
        assertNull(KeyboardShortcuts.actionFor(Key.DirectionRight, none, true))
        assertNull(KeyboardShortcuts.actionFor(Key.DirectionLeft, ctrl, true), "Ctrl+Left jumps a word in a text field")
        assertNull(KeyboardShortcuts.actionFor(Key.DirectionRight, ctrl, true))
    }

    @Test
    fun `ctrl up and down change the volume even while typing`() {
        assertEquals(ShortcutAction.VOLUME_UP, KeyboardShortcuts.actionFor(Key.DirectionUp, ctrl, false))
        assertEquals(ShortcutAction.VOLUME_DOWN, KeyboardShortcuts.actionFor(Key.DirectionDown, ctrl, false))
        assertEquals(ShortcutAction.VOLUME_UP, KeyboardShortcuts.actionFor(Key.DirectionUp, ctrl, true))
    }

    @Test
    fun `bare up and down are left to lists`() {
        assertNull(KeyboardShortcuts.actionFor(Key.DirectionUp, none, false))
        assertNull(KeyboardShortcuts.actionFor(Key.DirectionDown, none, false))
    }

    @Test
    fun `ctrl f focuses search from anywhere and ctrl m toggles the mini player`() {
        assertEquals(ShortcutAction.FOCUS_SEARCH, KeyboardShortcuts.actionFor(Key.F, ctrl, false))
        assertEquals(ShortcutAction.FOCUS_SEARCH, KeyboardShortcuts.actionFor(Key.F, ctrl, true))
        assertEquals(ShortcutAction.TOGGLE_MINI_PLAYER, KeyboardShortcuts.actionFor(Key.M, ctrl, false))
    }

    @Test
    fun `plain letters and chords with alt or shift are not shortcuts`() {
        assertNull(KeyboardShortcuts.actionFor(Key.F, none, false))
        assertNull(KeyboardShortcuts.actionFor(Key.F, KeyModifiers(primary = true, alt = true), false))
        assertNull(KeyboardShortcuts.actionFor(Key.Spacebar, KeyModifiers(shift = true), false))
    }

    @Test
    fun `seeking stays inside the song`() {
        assertEquals(15_000L, KeyboardShortcuts.seekTarget(10_000L, 200_000L, 5_000L))
        assertEquals(0L, KeyboardShortcuts.seekTarget(3_000L, 200_000L, -5_000L))
        assertEquals(200_000L, KeyboardShortcuts.seekTarget(198_000L, 200_000L, 5_000L))
        // Unknown duration (still loading): only the lower bound applies.
        assertEquals(15_000L, KeyboardShortcuts.seekTarget(10_000L, 0L, 5_000L))
    }

    @Test
    fun `volume steps stay between 0 and 100`() {
        assertEquals(55, KeyboardShortcuts.steppedVolume(50, up = true))
        assertEquals(45, KeyboardShortcuts.steppedVolume(50, up = false))
        assertEquals(100, KeyboardShortcuts.steppedVolume(98, up = true))
        assertEquals(0, KeyboardShortcuts.steppedVolume(3, up = false))
    }
}
