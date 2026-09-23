package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import com.crazyman28.musicapp.data.settings.AppPreferences

/** Windows needs no runtime grant to show toast/tray notifications. */
private object DesktopNotificationPermissionState : NotificationPermissionState {
    override val granted = true
    override val canAskInApp = false
    override fun requestIfNeeded() {}
    override fun fix() {}
    override fun openSystemSettings() {}
}

@Composable
actual fun rememberNotificationPermission(prefs: AppPreferences): NotificationPermissionState =
    remember { DesktopNotificationPermissionState }
