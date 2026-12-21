package com.crazyman28.musicapp.ui.settings

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.Link
import androidx.compose.material.icons.rounded.LinkOff
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.graphics.Color
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.presence.DiscordPresenceController
import com.crazyman28.musicapp.presence.DiscordStatus
import com.crazyman28.musicapp.ui.theme.MusicTheme
import org.koin.compose.koinInject

/**
 * Settings > Discord: the "Share what I'm listening to" switch and Connect/Disconnect. The switch is
 * the user's consent; nothing reaches Discord while it is off, whatever the connection state.
 */
@Composable
fun DiscordSettingsSection(
    controller: DiscordPresenceController = koinInject(),
    preferences: AppPreferences = koinInject(),
) {
    val colors = MusicTheme.colors
    val enabled by preferences.discordPresenceEnabled.collectAsStateWithLifecycle()
    val linked by preferences.discordLinked.collectAsStateWithLifecycle()
    val status by controller.status.collectAsStateWithLifecycle()
    val usable = status !is DiscordStatus.NotConfigured && status !is DiscordStatus.Unavailable

    // On a computer there is nothing to sign in to, so switching sharing on also connects. On Android
    // connecting opens a Discord sign-in, which only ever happens when the user presses Connect.
    val setSharing: (Boolean) -> Unit = { on ->
        preferences.setDiscordPresenceEnabled(on)
        if (on && !linked && usable && !controller.connectSignsIn) controller.connect()
    }

    SettingsSection(title = "Discord") {
        SettingsRow(
            icon = Icons.Rounded.Headphones,
            title = "Share what I'm listening to on Discord",
            subtitle = if (enabled) "Your Discord profile shows the song, artist and time" else "Off - nothing is sent to Discord",
            onClick = { setSharing(!enabled) },
            trailing = {
                Switch(
                    checked = enabled,
                    onCheckedChange = { setSharing(it) },
                    colors = SwitchDefaults.colors(
                        checkedThumbColor = colors.onAccent,
                        checkedTrackColor = colors.accent,
                        uncheckedThumbColor = colors.textMedium,
                        uncheckedTrackColor = colors.surfaceHighest,
                        uncheckedBorderColor = Color.Transparent,
                    ),
                )
            },
        )
        Hairline()
        val action = connectionAction(status, linked)
        SettingsRow(
            icon = if (linked) Icons.Rounded.Link else Icons.Rounded.LinkOff,
            title = connectionTitle(status, linked),
            subtitle = statusText(status, linked, enabled, controller.connectSignsIn),
            onClick = when {
                !usable -> null
                action == ConnectionAction.Disconnect -> controller::disconnect
                else -> controller::connect
            },
            trailing = if (usable) {
                {
                    Text(
                        action.label,
                        style = MaterialTheme.typography.labelLarge,
                        color = if (action == ConnectionAction.Disconnect) colors.danger else colors.accentSecondary,
                    )
                }
            } else {
                null
            },
        )
        if (usable && action == ConnectionAction.TryAgain) {
            Hairline()
            SettingsRow(
                icon = Icons.Rounded.LinkOff,
                title = "Unlink Discord",
                subtitle = "Forget the sign-in on this device",
                onClick = controller::disconnect,
                trailing = {
                    Text("Disconnect", style = MaterialTheme.typography.labelLarge, color = colors.danger)
                },
            )
        }
    }
}

internal enum class ConnectionAction(val label: String) { Connect("Connect"), TryAgain("Try again"), Disconnect("Disconnect") }

/** What the button on the connection row does: a failed sign-in or connection offers a retry. */
internal fun connectionAction(status: DiscordStatus, linked: Boolean): ConnectionAction = when {
    !linked -> ConnectionAction.Connect
    status is DiscordStatus.Problem -> ConnectionAction.TryAgain
    else -> ConnectionAction.Disconnect
}

internal fun connectionTitle(status: DiscordStatus, linked: Boolean): String = when {
    !linked -> "Connect Discord"
    status is DiscordStatus.Connected -> "Discord connected"
    status == DiscordStatus.Connecting -> "Connecting to Discord"
    status is DiscordStatus.Problem -> "Discord isn't connected"
    else -> "Discord linked"
}

internal fun statusText(status: DiscordStatus, linked: Boolean, enabled: Boolean, signsIn: Boolean): String = when (status) {
    DiscordStatus.NotConfigured -> "Not available in this build (no Discord App ID was set when it was built)"
    is DiscordStatus.Unavailable -> status.reason
    DiscordStatus.Connecting -> "Connecting to Discord…"
    is DiscordStatus.Connected -> buildString {
        append(status.userName?.let { "Signed in as $it" } ?: "Connected")
        if (!enabled) append(" · sharing is off")
    }
    is DiscordStatus.Problem -> status.message
    DiscordStatus.Disconnected -> when {
        !linked && signsIn -> "Sign in with Discord to show your music on your profile"
        !linked -> "Uses the Discord app on this computer - nothing else to install"
        !enabled -> "Turn on sharing above to show your music"
        else -> "Waiting for Discord…"
    }
}
