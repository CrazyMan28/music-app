package com.crazyman28.musicapp.desktop.sync

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Dns
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.Lan
import androidx.compose.material.icons.rounded.PhoneAndroid
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.ProgressRing
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.settings.Hairline
import com.crazyman28.musicapp.ui.settings.SettingsRow
import com.crazyman28.musicapp.ui.settings.SettingsSection
import com.crazyman28.musicapp.ui.sync.QrCodeImage
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Spacing
import com.crazyman28.musicapp.util.OsFamily
import java.awt.Toolkit
import java.awt.datatransfer.StringSelection
import kotlinx.coroutines.delay

/**
 * The desktop-only half of the Sync screen: turn this computer into the host other devices sync with,
 * show a one-time pairing code, and manage the devices that have joined.
 */
@Composable
fun SyncHostSection(controller: SyncHostController) {
    val state by controller.state.collectAsState()

    // While this is on screen, keep the device list and the pairing code's state fresh.
    LaunchedEffect(controller, state.running) {
        while (state.running) {
            controller.refresh()
            delay(REFRESH_MS)
        }
    }

    SyncHostContent(
        state = state,
        onEnabledChange = controller::setEnabled,
        onShowCode = controller::showPairingCode,
        onHideCode = controller::hidePairingCode,
        onRevoke = controller::revoke,
    )
}

/** The section's layout, with everything it shows passed in, so it can be rendered in any state. */
@Composable
internal fun SyncHostContent(
    state: HostState,
    onEnabledChange: (Boolean) -> Unit,
    onShowCode: () -> Unit,
    onHideCode: () -> Unit,
    onRevoke: (String) -> Unit,
) {
    val colors = MusicTheme.colors

    SettingsSection(title = "Host sync on this computer") {
        SettingsRow(
            icon = Icons.Rounded.Dns,
            title = "Let my other devices sync with this computer",
            subtitle = if (state.running) "On while MusicApp is open" else "Your phone and other computers connect to this one",
            onClick = if (state.busy) null else ({ onEnabledChange(!state.enabled) }),
            trailing = {
                if (state.busy) {
                    ProgressRing(progress = null, size = 22.dp, strokeWidth = 2.dp)
                } else {
                    Switch(
                        checked = state.enabled,
                        onCheckedChange = onEnabledChange,
                        colors = SwitchDefaults.colors(
                            checkedThumbColor = colors.onAccent,
                            checkedTrackColor = colors.accent,
                            uncheckedThumbColor = colors.textMedium,
                            uncheckedTrackColor = colors.surfaceHighest,
                            uncheckedBorderColor = Color.Transparent,
                        ),
                    )
                }
            },
        )
        state.error?.let {
            Box(Modifier.padding(horizontal = Spacing.lg).padding(bottom = Spacing.md)) {
                InfoBanner(text = it, icon = Icons.Rounded.ErrorOutline, tint = colors.danger)
            }
        }

        if (state.running) {
            Hairline()
            SettingsRow(
                icon = Icons.Rounded.Lan,
                title = "Reachable at",
                subtitle = state.addresses.takeIf { it.isNotEmpty() }?.joinToString("\n")
                    ?: "No network found - connect to Wi-Fi or Tailscale",
            )
            Hairline()
            PairingBlock(state, onShow = onShowCode, onHide = onHideCode)

            if (state.devices.isNotEmpty()) {
                Hairline()
                state.devices.forEachIndexed { index, device ->
                    if (index > 0) Hairline()
                    SettingsRow(
                        icon = if (device.platform.equals("android", ignoreCase = true)) Icons.Rounded.PhoneAndroid else Icons.Rounded.Computer,
                        title = device.name,
                        subtitle = if (device.isThisComputer) "This computer" else "Paired · ${device.platform}",
                        trailing = if (device.isThisComputer) {
                            null
                        } else {
                            { TonalButton(text = "Remove", onClick = { onRevoke(device.id) }) }
                        },
                    )
                }
            }

            Box(Modifier.padding(Spacing.lg)) {
                InfoBanner(
                    title = "Only while MusicApp is open",
                    text = "Other devices can sync while this app is running. For sync that is always available, run the relay on a server.\n" +
                        firewallHint(state.port),
                    icon = Icons.Rounded.CheckCircle,
                )
            }
        }
    }
}

@Composable
private fun PairingBlock(state: HostState, onShow: () -> Unit, onHide: () -> Unit) {
    val colors = MusicTheme.colors
    val offer = state.offer
    Column(Modifier.fillMaxWidth().padding(Spacing.lg), verticalArrangement = Arrangement.spacedBy(Spacing.md)) {
        state.justPaired?.let {
            InfoBanner(text = "$it is now paired and will start syncing.", icon = Icons.Rounded.CheckCircle, tint = colors.success)
        }
        if (offer == null) {
            Text(
                "To add a phone or another computer, show a pairing code. A code works once and expires after ten minutes.",
                style = MaterialTheme.typography.bodyMedium,
                color = colors.textMedium,
            )
            TonalButton(text = "Show pairing code", onClick = onShow)
        } else {
            Text("Scan this with MusicApp on your phone", style = MaterialTheme.typography.titleSmall, color = colors.textHigh)
            QrCodeImage(
                size = offer.qr.size,
                isDark = { x, y -> offer.qr[x, y] },
                contentDescription = "Pairing QR code",
                modifier = Modifier.width(QR_WIDTH),
            )
            val remaining by produceState(remainingSeconds(offer), offer) {
                while (true) {
                    value = remainingSeconds(offer)
                    delay(1_000)
                }
            }
            Text(
                "Expires in ${remaining / 60}:${(remaining % 60).toString().padStart(2, '0')}",
                style = MaterialTheme.typography.labelMedium,
                color = colors.textMedium,
            )
            Text(
                "On a computer, paste this link instead (it is a secret until it is used):",
                style = MaterialTheme.typography.bodySmall,
                color = colors.textMedium,
            )
            SelectionContainer {
                Text(offer.link, style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace), color = colors.textHigh)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                TonalButton(text = "Copy link", onClick = { copyToClipboard(offer.link) })
                TonalButton(text = "Hide code", onClick = onHide)
            }
        }
    }
}

private fun remainingSeconds(offer: PairingOffer): Long = ((offer.expiresAt - System.currentTimeMillis()) / 1000).coerceAtLeast(0)

private fun copyToClipboard(text: String) {
    runCatching { Toolkit.getDefaultToolkit().systemClipboard.setContents(StringSelection(text), null) }
}

/** What to do when a phone cannot reach this computer, in the words of the OS it is likely running. */
private fun firewallHint(port: Int?): String {
    val p = port ?: 8443
    return when (OsFamily.of()) {
        OsFamily.LINUX ->
            "If a device cannot connect, allow the port in the firewall. On Fedora: " +
                "sudo firewall-cmd --add-port=$p/tcp --permanent && sudo firewall-cmd --reload"
        OsFamily.WINDOWS -> "If a device cannot connect, allow MusicApp through Windows Firewall on private networks."
        OsFamily.MAC -> "If macOS asks whether MusicApp may accept incoming connections, choose Allow."
    }
}

private const val REFRESH_MS = 2_000L

/** Large enough for about four screen pixels per module at normal density: small codes are hard for a phone to read off a monitor. */
private val QR_WIDTH = 320.dp
