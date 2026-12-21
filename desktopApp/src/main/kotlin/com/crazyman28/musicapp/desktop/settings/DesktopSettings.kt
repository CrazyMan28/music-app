package com.crazyman28.musicapp.desktop.settings

import com.crazyman28.musicapp.data.settings.KeyValueStore
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Settings only the Windows/Linux app has. They live in the same store as [com.crazyman28.musicapp.data.settings.AppPreferences]
 * but under their own keys and are deliberately not synced: closing to the tray on one computer
 * says nothing about another.
 */
class DesktopSettings(private val store: KeyValueStore) {
    private val _closeToTray = MutableStateFlow(store.getBoolean(KEY_CLOSE_TO_TRAY, false))

    /** Closing the window keeps MusicApp playing in the system tray. Off by default. */
    val closeToTray: StateFlow<Boolean> = _closeToTray.asStateFlow()

    fun setCloseToTray(enabled: Boolean) {
        store.putBoolean(KEY_CLOSE_TO_TRAY, enabled)
        _closeToTray.value = enabled
    }

    private val _pauseForOtherApps = MutableStateFlow(store.getBoolean(KEY_PAUSE_FOR_OTHER_APPS, true))

    /** "Pause when another app plays sound". On by default, like audio focus on a phone. */
    val pauseForOtherApps: StateFlow<Boolean> = _pauseForOtherApps.asStateFlow()

    fun setPauseForOtherApps(enabled: Boolean) {
        store.putBoolean(KEY_PAUSE_FOR_OTHER_APPS, enabled)
        _pauseForOtherApps.value = enabled
    }

    private companion object {
        const val KEY_CLOSE_TO_TRAY = "desktop_close_to_tray"
        const val KEY_PAUSE_FOR_OTHER_APPS = "desktop_pause_for_other_apps"
    }
}
