package com.crazyman28.musicapp.data.settings

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class ThemeAndPresencePreferencesTest {

    @Test
    fun themeDefaultsToSystem() {
        assertEquals(ThemeMode.SYSTEM, AppPreferences(MemoryStore()).themeMode.value)
    }

    @Test
    fun themeChoiceSurvivesARestart() {
        val store = MemoryStore()
        AppPreferences(store).setThemeMode(ThemeMode.LIGHT)
        assertEquals(ThemeMode.LIGHT, AppPreferences(store).themeMode.value)
        AppPreferences(store).setThemeMode(ThemeMode.DARK)
        assertEquals(ThemeMode.DARK, AppPreferences(store).themeMode.value)
    }

    @Test
    fun anUnknownStoredThemeFallsBackToSystem() {
        val store = MemoryStore().apply { putString("theme_mode", "SEPIA") }
        assertEquals(ThemeMode.SYSTEM, AppPreferences(store).themeMode.value)
    }

    @Test
    fun discordSharingIsOffUntilTurnedOnAndPersists() {
        val store = MemoryStore()
        val prefs = AppPreferences(store)
        assertFalse(prefs.discordPresenceEnabled.value)
        assertFalse(prefs.discordLinked.value)
        prefs.setDiscordPresenceEnabled(true)
        prefs.setDiscordLinked(true)
        val reopened = AppPreferences(store)
        assertTrue(reopened.discordPresenceEnabled.value)
        assertTrue(reopened.discordLinked.value)
    }
}
