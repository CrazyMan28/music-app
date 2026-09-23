package com.crazyman28.musicapp.ui.components

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.material3.ripple
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.Role
import com.crazyman28.musicapp.ui.theme.MusicTheme

/**
 * Clickable with a subtle spring "press-in" scale and a ripple. The standard press state for
 * cards, tiles, and rows across the app.
 */
@OptIn(ExperimentalFoundationApi::class)
fun Modifier.pressable(
    onClick: () -> Unit,
    onLongClick: (() -> Unit)? = null,
    enabled: Boolean = true,
    pressedScale: Float = 0.97f,
    role: Role = Role.Button,
    onClickLabel: String? = null,
    showRipple: Boolean = true,
): Modifier = composed {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val scale by animateFloatAsState(
        targetValue = if (pressed && enabled) pressedScale else 1f,
        animationSpec = tween(durationMillis = if (pressed) 90 else 220),
        label = "pressScale",
    )
    this
        .graphicsLayer {
            scaleX = scale
            scaleY = scale
        }
        .combinedClickable(
            interactionSource = interaction,
            indication = if (showRipple) ripple() else null,
            enabled = enabled,
            role = role,
            onClickLabel = onClickLabel,
            onLongClick = onLongClick,
            onClick = onClick,
        )
}

/** Animated shimmer used by loading skeletons. */
fun Modifier.shimmer(shape: Shape): Modifier = composed {
    val base = MusicTheme.colors.surfaceRaised
    val highlight = MusicTheme.colors.surfaceHighest
    val transition = rememberInfiniteTransition(label = "shimmer")
    val progress by transition.animateFloat(
        initialValue = -1f,
        targetValue = 2f,
        animationSpec = infiniteRepeatable(tween(1300, easing = LinearEasing), RepeatMode.Restart),
        label = "shimmerProgress",
    )
    background(
        brush = Brush.linearGradient(
            colors = listOf(base, highlight, base),
            start = Offset(progress * 600f - 300f, 0f),
            end = Offset(progress * 600f + 300f, 200f),
        ),
        shape = shape,
    )
}

/**
 * Soft radial accent glow painted behind content (hero headers, player backdrop). [centerFraction]
 * positions the glow; its horizontal radius scales with width, and the vertical radius is clamped
 * so the gradient always fades to nothing before the element's bottom edge (no visible seam).
 */
fun Modifier.accentGlow(
    color: Color,
    centerFraction: Offset = Offset(0.5f, 0f),
    radiusFraction: Float = 0.9f,
): Modifier = drawBehind {
    val center = Offset(size.width * centerFraction.x, size.height * centerFraction.y)
    val rx = (size.width * radiusFraction).coerceAtLeast(1f)
    val ry = minOf(rx, size.height * (1f - centerFraction.y)).coerceAtLeast(1f)
    withTransform({ scale(scaleX = rx / ry, scaleY = 1f, pivot = center) }) {
        drawCircle(Brush.radialGradient(listOf(color, Color.Transparent), center = center, radius = ry), radius = ry, center = center)
    }
}

/**
 * Fades the left/right edges of the content (for scrolling marquee text) so it dissolves at the
 * bounds instead of being hard-clipped mid-letter.
 */
fun Modifier.fadingEdges(edge: Float = 0.06f): Modifier = this
    .graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }
    .drawWithContent {
        drawContent()
        drawRect(
            brush = Brush.horizontalGradient(
                0f to Color.Transparent,
                edge to Color.Black,
                1f - edge to Color.Black,
                1f to Color.Transparent,
            ),
            blendMode = BlendMode.DstIn,
        )
    }
