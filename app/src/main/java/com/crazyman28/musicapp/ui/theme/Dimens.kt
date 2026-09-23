package com.crazyman28.musicapp.ui.theme

import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp

/** 4dp-based spacing scale. Screens use these instead of ad-hoc numbers. */
object Spacing {
    val xxs = 2.dp
    val xs = 4.dp
    val sm = 8.dp
    val md = 12.dp
    val lg = 16.dp
    val xl = 20.dp
    val xxl = 24.dp
    val xxxl = 32.dp
    val huge = 48.dp

    /** Horizontal gutter for screen content. */
    val gutter = 20.dp
}

object Radii {
    val xs = 6.dp
    val sm = 10.dp
    val md = 14.dp
    val lg = 20.dp
    val xl = 28.dp
    val pill = 999.dp
}

object Shapes {
    val artworkSmall = RoundedCornerShape(Radii.sm)
    val artworkMedium = RoundedCornerShape(Radii.md)
    val artworkLarge = RoundedCornerShape(Radii.lg)
    val card = RoundedCornerShape(Radii.lg)
    val sheet = RoundedCornerShape(topStart = Radii.xl, topEnd = Radii.xl)
    val pill = RoundedCornerShape(Radii.pill)
    val input = RoundedCornerShape(Radii.md)
}

object Sizes {
    val minTouch = 48.dp
    val rowArtwork = 52.dp
    val miniPlayerArtwork = 44.dp
    val miniPlayerHeight = 64.dp
    val navBarHeight = 64.dp
    val playlistTile = 148.dp
    val downloadCardWidth = 280.dp
    val iconSmall = 18.dp
    val icon = 24.dp
}

/** Motion tokens: short, decisive durations with an "emphasized" decelerate curve. */
object Motion {
    const val fast = 150
    const val medium = 250
    const val slow = 400

    val emphasized = CubicBezierEasing(0.2f, 0f, 0f, 1f)
    val emphasizedDecelerate = CubicBezierEasing(0.05f, 0.7f, 0.1f, 1f)
    val emphasizedAccelerate = CubicBezierEasing(0.3f, 0f, 0.8f, 0.15f)

    fun <T> snappy() = spring<T>(dampingRatio = 0.85f, stiffness = Spring.StiffnessMediumLow)
    fun <T> bouncy() = spring<T>(dampingRatio = 0.6f, stiffness = Spring.StiffnessMedium)
    val offsetSpring = spring(dampingRatio = 0.9f, stiffness = Spring.StiffnessMediumLow, visibilityThreshold = IntOffset(1, 1))
}
