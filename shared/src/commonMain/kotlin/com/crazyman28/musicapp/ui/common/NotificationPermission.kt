package com.crazyman28.musicapp.ui.common

import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.staticCompositionLocalOf
import com.crazyman28.musicapp.data.settings.AppPreferences

/**
 * Notification permission (Android 13+) as UI state. Downloads show progress in a notification,
 * so we ask on first launch, again right before a download if it's still off (at most once per
 * session), and Settings can fix it later. Desktop has no such permission - its actual is a no-op
 * that always reports granted.
 */
@Stable
interface NotificationPermissionState {
    val granted: Boolean

    /** True when the system dialog can still be shown (never asked, or asked once and denied). */
    val canAskInApp: Boolean

    /** Shows the system dialog if permission is missing and we haven't already asked this session. */
    fun requestIfNeeded()

    /** From Settings: ask in-app when possible, otherwise open the system notification settings. */
    fun fix()

    fun openSystemSettings()
}

@Composable
expect fun rememberNotificationPermission(prefs: AppPreferences): NotificationPermissionState

/** Provided by the app shell so any screen can ask before starting a download. */
val LocalNotificationPermission = staticCompositionLocalOf<NotificationPermissionState?> { null }
