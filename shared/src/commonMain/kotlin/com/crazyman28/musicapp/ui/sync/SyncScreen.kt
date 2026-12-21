package com.crazyman28.musicapp.ui.sync

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.CloudOff
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.Schedule
import androidx.compose.material.icons.rounded.Sync
import androidx.compose.material.icons.rounded.SyncProblem
import androidx.compose.material.icons.rounded.WifiOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.sync.SyncConnectionInfo
import com.crazyman28.musicapp.data.sync.SyncHostKind
import com.crazyman28.musicapp.data.sync.SyncProblem
import com.crazyman28.musicapp.data.sync.SyncStatus
import com.crazyman28.musicapp.ui.components.AppTextField
import com.crazyman28.musicapp.ui.components.DetailTopBar
import com.crazyman28.musicapp.ui.components.GradientButton
import com.crazyman28.musicapp.ui.components.InfoBanner
import com.crazyman28.musicapp.ui.components.ProgressRing
import com.crazyman28.musicapp.ui.components.StatusBadge
import com.crazyman28.musicapp.ui.components.TonalButton
import com.crazyman28.musicapp.ui.settings.Hairline
import com.crazyman28.musicapp.ui.settings.SettingsRow
import com.crazyman28.musicapp.ui.settings.SettingsSection
import com.crazyman28.musicapp.ui.shell.LocalBottomChromePadding
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing
import com.crazyman28.musicapp.util.currentTimeMillis
import kotlinx.coroutines.delay
import org.koin.compose.viewmodel.koinViewModel

/**
 * Sync across devices: connect to a computer or relay, see how sync is doing, and choose how it runs.
 * [hostSection] is only provided on desktop, where the computer can host sync for the other devices.
 */
@Composable
fun SyncScreen(
    onBack: () -> Unit,
    hostSection: (@Composable () -> Unit)? = null,
    viewModel: SyncViewModel = koinViewModel(),
) {
    val connection by viewModel.connection.collectAsStateWithLifecycle()
    val status by viewModel.status.collectAsStateWithLifecycle()
    val form by viewModel.form.collectAsStateWithLifecycle()
    val wifiOnly by viewModel.wifiOnly.collectAsStateWithLifecycle()
    val autoSync by viewModel.autoSync.collectAsStateWithLifecycle()
    val colors = MusicTheme.colors
    var confirmDisconnect by remember { mutableStateOf(false) }

    val scanner = rememberQrScanner(onScanned = viewModel::connectFromScan, onFailed = viewModel::onScanFailed)

    Column(Modifier.fillMaxSize()) {
        DetailTopBar(title = "Sync", collapsedFraction = 1f, onBack = onBack)
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(bottom = LocalBottomChromePadding.current + Spacing.xl),
        ) {
            item(key = "privacy") {
                InfoBanner(
                    title = "Your devices, your server",
                    text = "Songs, playlists, likes, labels, AI chats and appearance sync between your devices. " +
                        "API keys never leave the device they were typed on.",
                    icon = Icons.Rounded.Lock,
                    tint = colors.success,
                    modifier = Modifier.padding(horizontal = Spacing.gutter, vertical = Spacing.sm).widthIn(max = 720.dp),
                )
            }

            connection?.let { hub ->
                item(key = "status") {
                    StatusCard(
                        hub = hub,
                        status = status,
                        autoSync = autoSync,
                        onSyncNow = viewModel::syncNow,
                        onDisconnect = { confirmDisconnect = true },
                    )
                }
            }

            if (hostSection != null) {
                item(key = "host") {
                    Column(Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.xl).widthIn(max = 720.dp)) {
                        hostSection()
                    }
                }
            }

            // A computer that hosts the hub is already connected to it; everything else offers to connect.
            if (connection == null) {
                item(key = "connect") {
                    ConnectCard(
                        linkText = form.linkText,
                        connecting = form.connecting,
                        error = form.error,
                        canConnect = form.canConnect,
                        onLinkChanged = viewModel::onLinkChanged,
                        onConnect = viewModel::connectFromField,
                        onScan = scanner?.let { launcher -> { launcher.launch() } },
                    )
                }
            }

            item(key = "options") {
                SettingsSection(title = "Options") {
                    SettingsRow(
                        icon = Icons.Rounded.Sync,
                        title = "Sync automatically",
                        subtitle = "Shortly after something changes, and every few minutes",
                        onClick = { viewModel.setAutoSync(!autoSync) },
                        trailing = { SyncSwitch(checked = autoSync, onCheckedChange = viewModel::setAutoSync) },
                    )
                    if (viewModel.supportsWifiOnly) {
                        Hairline()
                        SettingsRow(
                            icon = Icons.Rounded.WifiOff,
                            title = "Download songs on Wi-Fi only",
                            subtitle = "Playlists and likes still sync on mobile data; audio waits for Wi-Fi",
                            onClick = { viewModel.setWifiOnly(!wifiOnly) },
                            trailing = { SyncSwitch(checked = wifiOnly, onCheckedChange = viewModel::setWifiOnly) },
                        )
                    }
                }
            }
        }
    }

    if (confirmDisconnect) {
        AlertDialog(
            onDismissRequest = { confirmDisconnect = false },
            title = { Text("Disconnect from ${connection?.hubName ?: "this host"}?") },
            text = {
                Text(
                    "Everything already on this device stays: songs, playlists and likes. " +
                        "It just stops syncing, and you can connect again at any time.",
                )
            },
            confirmButton = {
                TextButton(onClick = { confirmDisconnect = false; viewModel.disconnect() }) { Text("Disconnect") }
            },
            dismissButton = { TextButton(onClick = { confirmDisconnect = false }) { Text("Keep connected") } },
        )
    }
}

@Composable
private fun StatusCard(
    hub: SyncConnectionInfo,
    status: SyncStatus,
    autoSync: Boolean,
    onSyncNow: () -> Unit,
    onDisconnect: () -> Unit,
) {
    val colors = MusicTheme.colors
    Column(Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.md).widthIn(max = 720.dp)) {
        Column(
            Modifier
                .fillMaxWidth()
                .clip(Shapes.card)
                .background(colors.surface)
                .padding(Spacing.lg),
            verticalArrangement = Arrangement.spacedBy(Spacing.md),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(hub.hubName, style = MaterialTheme.typography.titleMedium, color = colors.textHigh)
                    Text(hostDescription(hub), style = MaterialTheme.typography.bodySmall, color = colors.textMedium)
                }
                when {
                    status.running -> ProgressRing(progress = null, size = 24.dp, strokeWidth = 2.dp)
                    status.problem != null -> StatusBadge("Needs attention", colors.warning, icon = Icons.Rounded.SyncProblem)
                    status.lastSuccessAt != null -> StatusBadge("Up to date", colors.success, icon = Icons.Rounded.CheckCircle)
                }
            }

            Text(statusLine(status), style = MaterialTheme.typography.bodyMedium, color = colors.textHigh)

            when (val problem = status.problem) {
                is SyncProblem.Offline -> InfoBanner(
                    text = if (autoSync) "${problem.message}. It will keep trying on its own." else problem.message,
                    icon = Icons.Rounded.CloudOff,
                    tint = colors.warning,
                )
                SyncProblem.Revoked -> InfoBanner(
                    title = "This device was removed",
                    text = "${hub.hubName} no longer recognises this device. Disconnect, then connect again with a new code.",
                    icon = Icons.Rounded.ErrorOutline,
                    tint = colors.danger,
                )
                is SyncProblem.Failed -> InfoBanner(text = problem.message, icon = Icons.Rounded.ErrorOutline, tint = colors.danger)
                null -> Unit
            }

            if (status.clockLooksWrong) {
                val skew = status.clockSkewMs ?: 0L
                val minutes = kotlin.math.abs(skew) / 60_000
                InfoBanner(
                    title = "This device's clock is off",
                    text = "It is about ${if (minutes >= 1) "$minutes min" else "a minute"} ${if (skew > 0) "ahead of" else "behind"} ${hub.hubName}. " +
                        "The latest edit wins, so edits made here can lose to older ones until the date and time are set automatically.",
                    icon = Icons.Rounded.Schedule,
                    tint = colors.warning,
                )
            }

            if (status.waitingForAudio > 0) {
                InfoBanner(
                    text = "${status.waitingForAudio} ${if (status.waitingForAudio == 1) "song is" else "songs are"} waiting to download. " +
                        "They come over once the host is reachable, and on Wi-Fi if \"Wi-Fi only\" is on.",
                    icon = Icons.Rounded.WifiOff,
                )
            }

            Row(horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
                GradientButton(
                    text = if (status.running) "Syncing…" else "Sync now",
                    onClick = onSyncNow,
                    icon = Icons.Rounded.Sync,
                    enabled = !status.running,
                )
                if (!hub.isLocalHost) TonalButton(text = "Disconnect", onClick = onDisconnect)
            }
        }
    }
}

@Composable
private fun ConnectCard(
    linkText: String,
    connecting: Boolean,
    error: String?,
    canConnect: Boolean,
    onLinkChanged: (String) -> Unit,
    onConnect: () -> Unit,
    onScan: (() -> Unit)?,
) {
    val colors = MusicTheme.colors
    Column(Modifier.padding(horizontal = Spacing.gutter).padding(top = Spacing.xl).widthIn(max = 720.dp)) {
        Column(
            Modifier
                .fillMaxWidth()
                .clip(Shapes.card)
                .background(colors.surface)
                .padding(Spacing.lg),
            verticalArrangement = Arrangement.spacedBy(Spacing.md),
        ) {
            Text("Connect to a computer or relay", style = MaterialTheme.typography.titleMedium, color = colors.textHigh)
            Text(
                "On the computer that hosts sync (or the relay on your server) show its pairing code. " +
                    "${if (onScan != null) "Scan the QR code, or paste" else "Paste"} the pairing link below. " +
                    "Each code works once and expires after ten minutes.",
                style = MaterialTheme.typography.bodyMedium,
                color = colors.textMedium,
            )
            if (onScan != null) {
                GradientButton(
                    text = "Scan QR code",
                    onClick = onScan,
                    icon = Icons.Rounded.QrCodeScanner,
                    enabled = !connecting,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            AppTextField(
                value = linkText,
                onValueChange = onLinkChanged,
                label = "Pairing link",
                placeholder = "musicapp://pair?…",
                imeAction = ImeAction.Go,
                onImeAction = { if (canConnect) onConnect() },
            )
            error?.let { InfoBanner(text = it, icon = Icons.Rounded.ErrorOutline, tint = colors.danger) }
            if (onScan != null) {
                TonalButton(text = "Connect", onClick = onConnect, enabled = canConnect, loading = connecting, modifier = Modifier.fillMaxWidth())
            } else {
                GradientButton(text = "Connect", onClick = onConnect, enabled = canConnect, loading = connecting, modifier = Modifier.fillMaxWidth())
            }
            Spacer(Modifier.height(Spacing.xs))
        }
    }
}

@Composable
private fun SyncSwitch(checked: Boolean, onCheckedChange: (Boolean) -> Unit) {
    val colors = MusicTheme.colors
    Switch(
        checked = checked,
        onCheckedChange = onCheckedChange,
        colors = SwitchDefaults.colors(
            checkedThumbColor = MusicTheme.colors.onAccent,
            checkedTrackColor = colors.accent,
            uncheckedThumbColor = colors.textMedium,
            uncheckedTrackColor = colors.surfaceHighest,
            uncheckedBorderColor = Color.Transparent,
        ),
    )
}

private fun hostDescription(hub: SyncConnectionInfo): String = when {
    hub.isLocalHost -> "This computer is hosting sync"
    hub.kind == SyncHostKind.PC -> "A computer running MusicApp"
    else -> "A relay server"
}

@Composable
private fun statusLine(status: SyncStatus): String {
    // Re-read the clock every 30 seconds so "3 min ago" keeps moving while the screen is open.
    val now by produceState(currentTimeMillis()) {
        while (true) {
            delay(30_000)
            value = currentTimeMillis()
        }
    }
    return when {
        status.running -> status.phase ?: "Syncing…"
        status.lastSuccessAt != null -> "Last synced ${relativeTime(status.lastSuccessAt, now)}"
        status.problem != null -> "Hasn't synced yet"
        else -> "Waiting for the first sync"
    }
}

/** "just now", "5 min ago", "3 h ago", "2 days ago". [then] in the future (clock skew) reads as just now. */
internal fun relativeTime(then: Long, now: Long): String {
    val seconds = ((now - then) / 1000).coerceAtLeast(0)
    return when {
        seconds < 45 -> "just now"
        seconds < 90 * 60 -> "${maxOf(1, (seconds + 30) / 60)} min ago"
        seconds < 36 * 3600 -> "${(seconds + 1800) / 3600} h ago"
        else -> "${(seconds + 43200) / 86400} days ago"
    }
}
