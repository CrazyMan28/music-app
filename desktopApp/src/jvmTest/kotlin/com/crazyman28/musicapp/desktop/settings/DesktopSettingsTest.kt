package com.crazyman28.musicapp.desktop.settings

import com.crazyman28.musicapp.data.settings.KeyValueStore
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class DesktopSettingsTest {

    @Test
    fun `close to tray is off and pausing for other apps is on by default`() {
        val settings = DesktopSettings(MapStore())
        assertFalse(settings.closeToTray.value)
        assertTrue(settings.pauseForOtherApps.value)
    }

    @Test
    fun `changes are published and survive a restart`() {
        val store = MapStore()
        DesktopSettings(store).apply {
            setCloseToTray(true)
            setPauseForOtherApps(false)
            assertTrue(closeToTray.value)
            assertFalse(pauseForOtherApps.value)
        }
        val reopened = DesktopSettings(store)
        assertTrue(reopened.closeToTray.value)
        assertFalse(reopened.pauseForOtherApps.value)
    }
}

private class MapStore : KeyValueStore {
    private val values = mutableMapOf<String, Any?>()
    override fun getString(key: String, default: String?) = values[key] as String? ?: default
    override fun putString(key: String, value: String?) { values[key] = value }
    override fun getBoolean(key: String, default: Boolean) = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long) = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}
