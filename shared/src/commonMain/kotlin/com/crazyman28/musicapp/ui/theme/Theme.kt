package com.crazyman28.musicapp.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color

private val LocalExtendedColors = staticCompositionLocalOf { extendedColorsFor(AccentOption.Violet) }

/** Entry point for design tokens that don't fit Material's color scheme. */
object MusicTheme {
    val colors: ExtendedColors
        @Composable
        @ReadOnlyComposable
        get() = LocalExtendedColors.current
}

/**
 * The app is intentionally dark-only: a music player lives around artwork, and near-black
 * surfaces make that artwork (and the accent glow) carry the visual weight.
 */
@Composable
fun MusicAppTheme(
    accent: AccentOption = AccentOption.Violet,
    content: @Composable () -> Unit,
) {
    val extended = remember(accent) { extendedColorsFor(accent) }
    val scheme = remember(accent) {
        darkColorScheme(
            primary = accent.primary,
            onPrimary = Color.White,
            primaryContainer = accent.primary.copy(alpha = 0.22f),
            onPrimaryContainer = Palette.TextHigh,
            secondary = accent.secondary,
            onSecondary = Color.Black,
            secondaryContainer = Palette.Ink4,
            onSecondaryContainer = Palette.TextHigh,
            tertiary = accent.secondary,
            background = Palette.Ink1,
            onBackground = Palette.TextHigh,
            surface = Palette.Ink1,
            onSurface = Palette.TextHigh,
            surfaceVariant = Palette.Ink3,
            onSurfaceVariant = Palette.TextMedium,
            surfaceContainerLowest = Palette.Ink0,
            surfaceContainerLow = Palette.Ink1,
            surfaceContainer = Palette.Ink2,
            surfaceContainerHigh = Palette.Ink3,
            surfaceContainerHighest = Palette.Ink4,
            surfaceTint = Color.Transparent,
            inverseSurface = Palette.TextHigh,
            inverseOnSurface = Palette.Ink1,
            outline = Palette.TextLow,
            outlineVariant = Palette.Hairline,
            error = Palette.Danger,
            onError = Color.White,
            errorContainer = Palette.Danger.copy(alpha = 0.18f),
            onErrorContainer = Palette.TextHigh,
            scrim = Color.Black,
        )
    }
    CompositionLocalProvider(LocalExtendedColors provides extended) {
        MaterialTheme(
            colorScheme = scheme,
            typography = Typography,
            content = content,
        )
    }
}
