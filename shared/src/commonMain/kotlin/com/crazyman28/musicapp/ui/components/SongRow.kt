package com.crazyman28.musicapp.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes
import com.crazyman28.musicapp.ui.theme.Spacing

/**
 * The canonical song row: artwork, title, subtitle, optional metadata (duration), and trailing
 * actions. Tap plays; long-press (or the overflow button) opens the song's action sheet. The
 * currently-playing song gets accent-colored text and an animated equalizer over its artwork.
 */
@Composable
fun SongRow(
    title: String,
    subtitle: String,
    artworkUrl: String?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    meta: String? = null,
    isCurrent: Boolean = false,
    isPlaying: Boolean = false,
    leading: (@Composable () -> Unit)? = null,
    onLongClick: (() -> Unit)? = null,
    onMoreClick: (() -> Unit)? = null,
    artworkSize: Dp = Sizes.rowArtwork,
    onClickLabel: String = "Play",
    trailing: @Composable RowScope.() -> Unit = {},
) {
    val colors = MusicTheme.colors
    val titleColor by animateColorAsState(if (isCurrent) colors.accentSecondary else colors.textHigh, label = "rowTitle")
    Row(
        modifier = modifier
            .fillMaxWidth()
            .pressable(onClick = onClick, onLongClick = onLongClick, pressedScale = 0.985f, onClickLabel = onClickLabel)
            .semantics(mergeDescendants = true) {
                if (onMoreClick != null) {
                    customActions = listOf(CustomAccessibilityAction("More options") { onMoreClick(); true })
                }
            }
            .padding(start = Spacing.gutter, end = Spacing.md, top = Spacing.sm, bottom = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        leading?.let {
            it()
            Spacer(Modifier.width(Spacing.md))
        }
        Box(Modifier.size(artworkSize)) {
            Artwork(url = artworkUrl, seed = title, modifier = Modifier.fillMaxSize())
            val overlayAlpha by animateFloatAsState(if (isCurrent) 1f else 0f, label = "nowPlayingOverlay")
            if (overlayAlpha > 0f) {
                Box(
                    Modifier
                        .fillMaxSize()
                        .graphicsLayer { alpha = overlayAlpha }
                        .clip(Shapes.artworkSmall)
                        .background(MusicTheme.colors.mediaScrim.copy(alpha = 0.45f)),
                    contentAlignment = Alignment.Center,
                ) {
                    EqualizerBars(animating = isPlaying, color = MusicTheme.colors.onMedia, modifier = Modifier.size(20.dp))
                }
            }
        }
        Spacer(Modifier.width(Spacing.md))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleMedium, color = titleColor, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    subtitle,
                    style = MaterialTheme.typography.bodyMedium,
                    color = colors.textMedium,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f, fill = false),
                )
                if (!meta.isNullOrBlank()) {
                    Text(" · $meta", style = MaterialTheme.typography.bodyMedium, color = colors.textLow, maxLines = 1)
                }
            }
        }
        Spacer(Modifier.width(Spacing.xs))
        Row(verticalAlignment = Alignment.CenterVertically, content = trailing)
        if (onMoreClick != null) {
            CircleIconButton(
                icon = Icons.Rounded.MoreVert,
                contentDescription = "More options for $title",
                onClick = onMoreClick,
                tint = colors.textMedium,
                iconSize = 20.dp,
            )
        }
    }
}

/** Three bouncing bars - the "now playing" indicator. Freezes (low bars) when paused. */
@Composable
fun EqualizerBars(animating: Boolean, color: Color, modifier: Modifier = Modifier) {
    val transition = rememberInfiniteTransition(label = "eq")
    val bars = listOf(420, 560, 360).mapIndexed { i, dur ->
        transition.animateFloat(
            initialValue = 0.25f,
            targetValue = 1f,
            animationSpec = infiniteRepeatable(tween(dur, delayMillis = i * 90), RepeatMode.Reverse),
            label = "bar$i",
        )
    }
    val frozen = listOf(0.35f, 0.6f, 0.45f)
    Canvas(modifier) {
        val gap = size.width * 0.14f
        val w = (size.width - gap * 2) / 3
        for (i in 0 until 3) {
            val f = if (animating) bars[i].value else frozen[i]
            val h = size.height * f
            drawRoundRect(
                color = color,
                topLeft = Offset(i * (w + gap), size.height - h),
                size = Size(w, h),
                cornerRadius = CornerRadius(w / 2),
            )
        }
    }
}

/** Title + optional subtitle + optional trailing action ("See all", sort toggle). */
@Composable
fun SectionHeader(
    title: String,
    modifier: Modifier = Modifier,
    subtitle: String? = null,
    actionLabel: String? = null,
    onAction: (() -> Unit)? = null,
    trailing: (@Composable () -> Unit)? = null,
) {
    Row(
        modifier = modifier.fillMaxWidth().padding(start = Spacing.gutter, end = Spacing.sm, top = Spacing.xl, bottom = Spacing.sm),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleLarge, color = MusicTheme.colors.textHigh, maxLines = 1, overflow = TextOverflow.Ellipsis)
            subtitle?.let {
                Text(it, style = MaterialTheme.typography.bodySmall, color = MusicTheme.colors.textLow, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        trailing?.invoke()
        if (actionLabel != null && onAction != null) {
            Text(
                actionLabel,
                style = MaterialTheme.typography.labelLarge,
                color = MusicTheme.colors.accentSecondary,
                modifier = Modifier
                    .clip(Shapes.pill)
                    .pressable(onClick = onAction, role = Role.Button)
                    .padding(horizontal = Spacing.md, vertical = Spacing.md),
            )
        }
    }
}
