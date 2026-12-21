package com.crazyman28.musicapp.desktop.shell

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.OpenInNew
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.PlayPauseButton
import com.crazyman28.musicapp.ui.components.SeekBar
import com.crazyman28.musicapp.ui.components.rememberArtworkColor
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Spacing

/**
 * The always-on-top mini player: artwork, title and artist, previous/play/next, a seek bar and a
 * button back to the main window. Stateless so it can be tested and rendered on its own.
 */
@Composable
fun MiniPlayerContent(
    state: PlaybackUiState,
    onTogglePlay: () -> Unit,
    onNext: () -> Unit,
    onPrevious: () -> Unit,
    onSeek: (Long) -> Unit,
    onShowMainWindow: () -> Unit,
    onClose: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    val artColor = rememberArtworkColor(state.artworkUrl, colors.accent)
    Column(
        modifier
            .fillMaxSize()
            .background(Brush.verticalGradient(listOf(lerp(colors.surface, artColor, 0.35f), colors.surface)))
            .padding(Spacing.md),
        verticalArrangement = Arrangement.spacedBy(Spacing.xs),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Artwork(url = state.artworkUrl, seed = state.title, size = 64.dp, shape = Shapes.artworkSmall)
            Spacer(Modifier.width(Spacing.md))
            Column(Modifier.weight(1f)) {
                Text(
                    state.displayTitle.ifBlank { "Nothing playing" },
                    style = MaterialTheme.typography.titleSmall,
                    color = colors.textHigh,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    state.errorMessage ?: state.artist.ifBlank { if (state.hasMedia) "Unknown artist" else "Play something in MusicApp" },
                    style = MaterialTheme.typography.bodySmall,
                    color = if (state.errorMessage != null) colors.danger else colors.textMedium,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Column {
                CircleIconButton(Icons.Rounded.Close, "Close mini player", onClick = onClose, size = 32.dp, iconSize = 16.dp, tint = colors.textMedium)
                CircleIconButton(Icons.AutoMirrored.Rounded.OpenInNew, "Open MusicApp", onClick = onShowMainWindow, size = 32.dp, iconSize = 16.dp, tint = colors.textMedium)
            }
        }
        SeekBar(
            positionMs = state.positionMs,
            durationMs = state.durationMs,
            onSeek = onSeek,
            showLabels = false,
            modifier = Modifier.fillMaxWidth(),
            activeColor = colors.textHigh,
            inactiveColor = colors.textHigh.copy(alpha = 0.16f),
        )
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
            CircleIconButton(Icons.Rounded.SkipPrevious, "Previous song", onClick = onPrevious, size = 40.dp)
            Spacer(Modifier.width(Spacing.md))
            PlayPauseButton(isPlaying = state.isPlaying, onClick = onTogglePlay, size = 44.dp, elevated = false)
            Spacer(Modifier.width(Spacing.md))
            CircleIconButton(Icons.Rounded.SkipNext, "Next song", onClick = onNext, size = 40.dp)
        }
    }
}
