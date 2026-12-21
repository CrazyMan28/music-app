package com.crazyman28.musicapp.desktop.settings

import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.assertIsOff
import androidx.compose.ui.test.assertIsOn
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import org.junit.Rule
import org.junit.Test

class DesktopSettingsSectionTest {
    @get:Rule
    val compose = createComposeRule()

    private val settings = DesktopSettings(object : KeyValueStore {
        private val values = mutableMapOf<String, Any?>()
        override fun getString(key: String, default: String?) = values[key] as String? ?: default
        override fun putString(key: String, value: String?) { values[key] = value }
        override fun getBoolean(key: String, default: Boolean) = values[key] as Boolean? ?: default
        override fun putBoolean(key: String, value: Boolean) { values[key] = value }
        override fun getLong(key: String, default: Long) = values[key] as Long? ?: default
        override fun putLong(key: String, value: Long) { values[key] = value }
    })

    @Test
    fun `both desktop settings can be switched`() {
        compose.setContent { MusicAppTheme(AccentOption.Violet, darkTheme = true) { DesktopSettingsSection(settings, trayAvailable = true) } }
        compose.onNodeWithText("Close to tray").assertExists()
        compose.onNodeWithText("Pause when another app plays sound").assertExists()
        compose.onNodeWithTag("close-to-tray").assertIsOff().performClick()
        compose.onNodeWithTag("pause-for-other-apps").assertIsOn().performClick()
        compose.waitForIdle()
        assertTrue(settings.closeToTray.value)
        assertFalse(settings.pauseForOtherApps.value)
    }

    @Test
    fun `close to tray cannot be turned on without a tray`() {
        compose.setContent { MusicAppTheme(AccentOption.Violet, darkTheme = true) { DesktopSettingsSection(settings, trayAvailable = false) } }
        compose.onNodeWithTag("close-to-tray").assertIsNotEnabled()
        compose.onNodeWithText("This desktop has no system tray", substring = true).assertExists()
    }
}
