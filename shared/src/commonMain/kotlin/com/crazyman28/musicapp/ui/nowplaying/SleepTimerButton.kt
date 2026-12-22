package com.crazyman28.musicapp.ui.nowplaying

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Bedtime
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.Color
import com.crazyman28.musicapp.playback.SleepTimerState
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.util.currentTimeMillis
import kotlinx.coroutines.delay

/** What the sleep timer button shows next to its icon, or null when it is off. */
internal fun sleepTimerLabel(state: SleepTimerState, nowMs: Long): String? = when (state) {
    SleepTimerState.Off -> null
    SleepTimerState.EndOfSong -> "End of song"
    is SleepTimerState.Counting -> {
        val left = (state.endsAtMs - nowMs).coerceAtLeast(0L)
        "${((left + 59_999L) / 60_000L).coerceAtLeast(1L)} min"
    }
}

/** What the user picked in the sleep timer menu. */
sealed interface SleepTimerChoice {
    data class Minutes(val minutes: Int) : SleepTimerChoice
    data object EndOfSong : SleepTimerChoice
    data object Off : SleepTimerChoice
}

private val MINUTE_CHOICES = listOf(5, 15, 30, 45, 60, 90)

/** The moon button on the player: pick a time (or "end of song") after which playback pauses. */
@Composable
internal fun SleepTimerButton(state: SleepTimerState, onChoose: (SleepTimerChoice) -> Unit, tint: Color) {
    val colors = MusicTheme.colors
    var expanded by remember { mutableStateOf(false) }
    var now by remember { mutableLongStateOf(currentTimeMillis()) }
    LaunchedEffect(state) {
        while (state is SleepTimerState.Counting) {
            now = currentTimeMillis()
            delay(15_000L)
        }
    }
    val label = sleepTimerLabel(state, now)
    Box {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (label != null) Text(label, style = MaterialTheme.typography.labelLarge, color = colors.accentSecondary)
            CircleIconButton(
                Icons.Rounded.Bedtime,
                contentDescription = if (label != null) "Sleep timer: $label" else "Sleep timer",
                onClick = { expanded = true },
                tint = if (label != null) colors.accentSecondary else tint,
            )
        }
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = { expanded = false },
            containerColor = colors.surfaceRaised,
            shape = Shapes.input,
        ) {
            fun pick(choice: SleepTimerChoice) {
                onChoose(choice)
                expanded = false
            }
            MINUTE_CHOICES.forEach { minutes ->
                DropdownMenuItem(text = { Text("$minutes minutes", color = colors.textHigh) }, onClick = { pick(SleepTimerChoice.Minutes(minutes)) })
            }
            DropdownMenuItem(
                text = { Text("End of song", color = colors.textHigh) },
                trailingIcon = {
                    if (state == SleepTimerState.EndOfSong) Icon(Icons.Rounded.Check, contentDescription = "Selected", tint = colors.accentSecondary)
                },
                onClick = { pick(SleepTimerChoice.EndOfSong) },
            )
            if (state != SleepTimerState.Off) {
                DropdownMenuItem(text = { Text("Turn off timer", color = colors.danger) }, onClick = { pick(SleepTimerChoice.Off) })
            }
        }
    }
}
