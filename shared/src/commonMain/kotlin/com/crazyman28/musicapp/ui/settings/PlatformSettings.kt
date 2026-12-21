package com.crazyman28.musicapp.ui.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.staticCompositionLocalOf

/**
 * Extra Settings sections only one platform has (the desktop's "Desktop" section: close to tray,
 * pause when another app plays sound). Provided around the shell; shown after "Playback".
 */
val LocalPlatformSettingsSection = staticCompositionLocalOf<(@Composable () -> Unit)?> { null }
