package com.crazyman28.musicapp.desktop.settings

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Inventory2
import androidx.compose.material.icons.rounded.VolumeOff
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.testTag
import com.crazyman28.musicapp.ui.settings.Hairline
import com.crazyman28.musicapp.ui.settings.SettingsRow
import com.crazyman28.musicapp.ui.settings.SettingsSection
import com.crazyman28.musicapp.ui.theme.MusicTheme

/**
 * The "Desktop" section of Settings: close to the tray and pause when another app plays sound.
 * [trayAvailable] is false on desktops without a system tray (stock GNOME), where closing to it
 * would hide the window with no way back, so that switch is shown disabled with the reason.
 */
@Composable
fun DesktopSettingsSection(settings: DesktopSettings, trayAvailable: Boolean) {
    val closeToTray by settings.closeToTray.collectAsState()
    val pauseForOtherApps by settings.pauseForOtherApps.collectAsState()
    SettingsSection(title = "Desktop") {
        SettingsRow(
            icon = Icons.Rounded.Inventory2,
            title = "Close to tray",
            subtitle = if (trayAvailable) {
                "Closing the window keeps the music playing; quit from the tray icon"
            } else {
                "This desktop has no system tray, so closing the window quits MusicApp"
            },
            onClick = if (trayAvailable) ({ settings.setCloseToTray(!closeToTray) }) else null,
            trailing = {
                SettingSwitch(
                    checked = closeToTray && trayAvailable,
                    onCheckedChange = settings::setCloseToTray,
                    enabled = trayAvailable,
                    tag = "close-to-tray",
                )
            },
        )
        Hairline()
        SettingsRow(
            icon = Icons.Rounded.VolumeOff,
            title = "Pause when another app plays sound",
            subtitle = "Like a phone: a video or another player starting pauses MusicApp",
            onClick = { settings.setPauseForOtherApps(!pauseForOtherApps) },
            trailing = {
                SettingSwitch(
                    checked = pauseForOtherApps,
                    onCheckedChange = settings::setPauseForOtherApps,
                    enabled = true,
                    tag = "pause-for-other-apps",
                )
            },
        )
    }
}

@Composable
private fun SettingSwitch(checked: Boolean, onCheckedChange: (Boolean) -> Unit, enabled: Boolean, tag: String) {
    val colors = MusicTheme.colors
    Switch(
        checked = checked,
        onCheckedChange = onCheckedChange,
        enabled = enabled,
        modifier = Modifier.testTag(tag),
        colors = SwitchDefaults.colors(
            checkedThumbColor = colors.onAccent,
            checkedTrackColor = colors.accent,
            uncheckedThumbColor = colors.textMedium,
            uncheckedTrackColor = colors.surfaceHighest,
            uncheckedBorderColor = Color.Transparent,
        ),
    )
}
