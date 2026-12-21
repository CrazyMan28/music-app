package com.crazyman28.musicapp.ui.nowplaying

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.ui.common.displayTitle
import com.crazyman28.musicapp.ui.components.Artwork
import com.crazyman28.musicapp.ui.components.CircleIconButton
import com.crazyman28.musicapp.ui.components.PlayPauseButton
import com.crazyman28.musicapp.ui.components.pressable
import com.crazyman28.musicapp.ui.components.rememberArtworkColor
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes
import com.crazyman28.musicapp.ui.theme.Spacing
import kotlin.math.abs
import kotlinx.coroutines.launch

/**
 * Floating mini-player docked above the nav bar. Tinted by the artwork's color, with a hairline
 * progress bar along the bottom. Tap or swipe up to expand; swipe sideways to skip.
 */
@Composable
fun MiniPlayer(
    state: PlaybackUiState,
    onExpand: () -> Unit,
    onTogglePlay: () -> Unit,
    onNext: () -> Unit,
    onPrevious: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MusicTheme.colors
    val artColor = rememberArtworkColor(state.artworkUrl, colors.accent)
    val container by animateColorAsState(lerp(colors.surfaceRaised, artColor, 0.28f), tween(600), label = "miniBg")
    val dragX = remember { Animatable(0f) }
    val scope = rememberCoroutineScope()

    Box(
        modifier
            .fillMaxWidth()
            .padding(horizontal = Spacing.sm)
            .shadow(24.dp, Shapes.card, ambientColor = colors.shadow, spotColor = colors.shadow)
            .clip(Shapes.card)
            .background(container)
            .pointerInput(Unit) {
                var totalX = 0f
                var totalY = 0f
                detectDragGestures(
                    onDragStart = { totalX = 0f; totalY = 0f },
                    onDragEnd = {
                        when {
                            totalY < -60f && abs(totalY) > abs(totalX) -> onExpand()
                            totalX < -140f -> onNext()
                            totalX > 140f -> onPrevious()
                        }
                        scope.launch { dragX.animateTo(0f, tween(220)) }
                    },
                    onDragCancel = { scope.launch { dragX.animateTo(0f) } },
                    onDrag = { change, amount ->
                        change.consume()
                        totalX += amount.x
                        totalY += amount.y
                        if (abs(totalX) > abs(totalY)) scope.launch { dragX.snapTo(totalX * 0.4f) }
                    },
                )
            }
            .pressable(onClick = onExpand, pressedScale = 0.98f, onClickLabel = "Open player")
            .semantics {
                customActions = listOf(
                    CustomAccessibilityAction("Next song") { onNext(); true },
                    CustomAccessibilityAction("Previous song") { onPrevious(); true },
                )
            },
    ) {
        Column {
            Row(
                Modifier
                    .fillMaxWidth()
                    .height(Sizes.miniPlayerHeight)
                    .graphicsLayer { translationX = dragX.value }
                    .padding(start = 10.dp, end = Spacing.xs),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                AnimatedContent(
                    targetState = state.songId to state.artworkUrl,
                    transitionSpec = { fadeIn(tween(250)) togetherWith fadeOut(tween(250)) },
                    label = "miniArt",
                ) { (_, art) ->
                    Artwork(url = art, seed = state.title, size = Sizes.miniPlayerArtwork, shape = Shapes.artworkSmall)
                }
                Spacer(Modifier.width(Spacing.md))
                Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(1.dp)) {
                    Text(
                        state.displayTitle.ifBlank { "Playing" },
                        style = MaterialTheme.typography.titleSmall,
                        color = colors.textHigh,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    val error = state.errorMessage
                    Text(
                        error ?: state.artist.ifBlank { "Unknown artist" },
                        style = MaterialTheme.typography.bodySmall,
                        color = if (error != null) colors.danger else colors.textMedium,
                        maxLines = if (error != null) 2 else 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                PlayPauseButton(
                    isPlaying = state.isPlaying,
                    onClick = onTogglePlay,
                    size = 48.dp,
                    container = Color.Transparent,
                    tint = colors.textHigh,
                    elevated = false,
                )
                CircleIconButton(Icons.Rounded.SkipNext, "Next song", onClick = onNext)
            }
            // Progress hairline.
            Box(Modifier.fillMaxWidth().height(2.dp).background(colors.textHigh.copy(alpha = 0.08f))) {
                Box(
                    Modifier
                        .fillMaxWidth(state.progress)
                        .height(2.dp)
                        .background(colors.textHigh.copy(alpha = 0.85f)),
                )
            }
        }
    }
}
