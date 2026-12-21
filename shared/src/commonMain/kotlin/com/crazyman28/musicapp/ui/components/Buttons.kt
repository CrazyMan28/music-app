package com.crazyman28.musicapp.ui.components

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.ui.theme.MusicTheme
import com.crazyman28.musicapp.ui.theme.Shapes
import com.crazyman28.musicapp.ui.theme.Sizes
import com.crazyman28.musicapp.ui.theme.Spacing

/** Primary call to action: accent-gradient pill with a soft colored shadow. */
@Composable
fun GradientButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    enabled: Boolean = true,
    loading: Boolean = false,
    contentPadding: PaddingValues = PaddingValues(horizontal = Spacing.xl, vertical = Spacing.md),
) {
    val colors = MusicTheme.colors
    Box(
        modifier = modifier
            .defaultMinSize(minHeight = Sizes.minTouch)
            .shadow(if (enabled) 16.dp else 0.dp, Shapes.pill, ambientColor = colors.accent, spotColor = colors.accent)
            .clip(Shapes.pill)
            .background(if (enabled) colors.accentHorizontalGradient else androidx.compose.ui.graphics.SolidColor(colors.surfaceHighest))
            .pressable(onClick = onClick, enabled = enabled && !loading)
            .padding(contentPadding),
        contentAlignment = Alignment.Center,
    ) {
        ButtonContent(text, icon, loading, if (enabled) colors.onAccent else colors.textLow)
    }
}

/** Secondary action: tonal surface pill. */
@Composable
fun TonalButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    enabled: Boolean = true,
    loading: Boolean = false,
    container: Color = MusicTheme.colors.surfaceRaised,
    content: Color = MusicTheme.colors.textHigh,
    contentPadding: PaddingValues = PaddingValues(horizontal = Spacing.xl, vertical = Spacing.md),
) {
    Box(
        modifier = modifier
            .defaultMinSize(minHeight = Sizes.minTouch)
            .clip(Shapes.pill)
            .background(container)
            .pressable(onClick = onClick, enabled = enabled && !loading)
            .alpha(if (enabled) 1f else 0.5f)
            .padding(contentPadding),
        contentAlignment = Alignment.Center,
    ) {
        ButtonContent(text, icon, loading, content)
    }
}

@Composable
private fun ButtonContent(text: String, icon: ImageVector?, loading: Boolean, color: Color) {
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(Spacing.sm)) {
        when {
            loading -> CircularProgressIndicator(modifier = Modifier.size(18.dp), color = color, strokeWidth = 2.dp)
            icon != null -> Icon(icon, contentDescription = null, tint = color, modifier = Modifier.size(20.dp))
        }
        Text(text, color = color, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

/**
 * Round icon button with a guaranteed 48dp touch target. [filled] draws a surface disc behind
 * the icon; otherwise the icon floats (for toolbars).
 */
@Composable
fun CircleIconButton(
    icon: ImageVector,
    contentDescription: String?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    size: Dp = Sizes.minTouch,
    iconSize: Dp = Sizes.icon,
    filled: Boolean = false,
    container: Color = MusicTheme.colors.surfaceRaised,
    tint: Color = MusicTheme.colors.textHigh,
    enabled: Boolean = true,
) {
    Box(
        modifier = modifier
            .size(size)
            .clip(Shapes.pill)
            .then(if (filled) Modifier.background(container) else Modifier)
            .pressable(onClick = onClick, enabled = enabled, pressedScale = 0.9f)
            .semantics { if (contentDescription != null) this.contentDescription = contentDescription }
            .alpha(if (enabled) 1f else 0.4f),
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(iconSize))
    }
}

/** Play/pause with a morphing crossfade+scale between the two glyphs. */
@Composable
fun PlayPauseButton(
    isPlaying: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    size: Dp = 64.dp,
    container: Color = MusicTheme.colors.inverseSurface,
    tint: Color = MusicTheme.colors.onInverseSurface,
    elevated: Boolean = true,
) {
    Box(
        modifier = modifier
            .size(size)
            .then(if (elevated) Modifier.shadow(20.dp, Shapes.pill, spotColor = MusicTheme.colors.accent) else Modifier)
            .clip(Shapes.pill)
            .background(container)
            .pressable(onClick = onClick, pressedScale = 0.9f)
            .semantics { contentDescription = if (isPlaying) "Pause" else "Play" },
        contentAlignment = Alignment.Center,
    ) {
        AnimatedContent(
            targetState = isPlaying,
            transitionSpec = {
                (scaleIn(tween(180), initialScale = 0.6f) + fadeIn(tween(180))) togetherWith
                    (scaleOut(tween(140), targetScale = 0.6f) + fadeOut(tween(140)))
            },
            label = "playPause",
        ) { playing ->
            Icon(
                imageVector = if (playing) Icons.Rounded.Pause else Icons.Rounded.PlayArrow,
                contentDescription = null,
                tint = tint,
                modifier = Modifier.size(size * 0.5f),
            )
        }
    }
}
