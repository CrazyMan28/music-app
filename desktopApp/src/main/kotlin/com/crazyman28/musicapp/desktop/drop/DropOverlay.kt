package com.crazyman28.musicapp.desktop.drop

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.LibraryAdd
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.components.GradientIconTile
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing

/** What the overlay says. */
const val DROP_OVERLAY_TITLE = "Drop to add to your library"
const val DROP_OVERLAY_HINT = "Audio files and folders - MP3, M4A, FLAC, OGG, OPUS, WAV and more"

/** The full-window drop target shown while files are dragged over MusicApp. */
@Composable
fun DropOverlay(visible: Boolean, modifier: Modifier = Modifier) {
    val colors = MusicTheme.colors
    AnimatedVisibility(visible = visible, enter = fadeIn(), exit = fadeOut(), modifier = modifier) {
        Box(
            Modifier
                .fillMaxSize()
                // Nearly opaque: bright accent buttons behind a lighter scrim fight with the headline.
                .background(colors.background.copy(alpha = 0.94f))
                .padding(Spacing.xxl)
                .border(3.dp, colors.accent, Shapes.card),
            contentAlignment = Alignment.Center,
        ) {
            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(Spacing.md)) {
                GradientIconTile(Icons.Rounded.LibraryAdd, colors.accentGradient, Modifier.size(88.dp), shape = Shapes.card, iconFraction = 0.5f)
                Text(DROP_OVERLAY_TITLE, style = MaterialTheme.typography.headlineSmall, color = colors.textHigh)
                Text(DROP_OVERLAY_HINT, style = MaterialTheme.typography.bodyMedium, color = colors.textMedium, textAlign = TextAlign.Center)
            }
        }
    }
}
