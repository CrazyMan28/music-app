package com.crazyman28.musicapp.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import com.crazyman28.musicapp.data.settings.ThemeMode

private val LocalExtendedColors = staticCompositionLocalOf { extendedColorsFor(AccentOption.Mono) }
private val LocalAccentOption = staticCompositionLocalOf { AccentOption.Mono }

/** Entry point for design tokens that don't fit Material's color scheme. */
object MusicTheme {
    val colors: ExtendedColors
        @Composable
        @ReadOnlyComposable
        get() = LocalExtendedColors.current
}

/** Whether [mode] means a dark UI, given what the operating system currently asks for. */
fun ThemeMode.isDark(systemDark: Boolean): Boolean = when (this) {
    ThemeMode.SYSTEM -> systemDark
    ThemeMode.LIGHT -> false
    ThemeMode.DARK -> true
    ThemeMode.PURPLE -> true
}

/** The original violet-tinted dark look, kept as its own option next to the neutral Dark and Light. */
val ThemeMode.isPurple: Boolean get() = this == ThemeMode.PURPLE

/** Resolves [mode] against the system setting. Call from the platform entry points. */
@Composable
fun ThemeMode.isDarkTheme(): Boolean = isDark(isSystemInDarkTheme())

/**
 * The app theme. Dark is black and neutral grays, Light is white and neutral grays; both use the
 * chosen accent (Mono by default, so no color at all). [purple] is the original design: violet-tinted
 * near-blacks with the Violet accent. The now-playing screen and anything drawn over artwork stay
 * media-dark in every theme (see [MediaColors]).
 */
@Composable
fun MusicAppTheme(
    accent: AccentOption = AccentOption.Mono,
    darkTheme: Boolean = true,
    purple: Boolean = false,
    content: @Composable () -> Unit,
) {
    val extended = remember(accent, darkTheme, purple) { extendedColorsFor(accent, darkTheme || purple, purple) }
    val scheme = remember(extended) { colorSchemeFor(extended) }
    CompositionLocalProvider(LocalExtendedColors provides extended, LocalAccentOption provides accent) {
        MaterialTheme(
            colorScheme = scheme,
            typography = Typography,
            content = content,
        )
    }
}

internal fun colorSchemeFor(c: ExtendedColors): ColorScheme {
    val window = when {
        c.isPurple -> Palette.Ink0
        c.isDark -> NeutralDarkPalette.Ink0
        else -> LightPalette.Paper0
    }
    return if (c.isDark) {
        darkColorScheme(
            primary = c.accent,
            onPrimary = c.onAccent,
            primaryContainer = c.accent.copy(alpha = 0.22f),
            onPrimaryContainer = c.textHigh,
            secondary = c.accentSecondary,
            onSecondary = Color.Black,
            secondaryContainer = c.surfaceHighest,
            onSecondaryContainer = c.textHigh,
            tertiary = c.accentSecondary,
            background = c.background,
            onBackground = c.textHigh,
            surface = c.background,
            onSurface = c.textHigh,
            surfaceVariant = c.surfaceRaised,
            onSurfaceVariant = c.textMedium,
            surfaceContainerLowest = window,
            surfaceContainerLow = c.background,
            surfaceContainer = c.surface,
            surfaceContainerHigh = c.surfaceRaised,
            surfaceContainerHighest = c.surfaceHighest,
            surfaceTint = Color.Transparent,
            inverseSurface = c.inverseSurface,
            inverseOnSurface = c.onInverseSurface,
            outline = c.textLow,
            outlineVariant = c.hairline,
            error = c.danger,
            onError = Color.White,
            errorContainer = c.danger.copy(alpha = 0.18f),
            onErrorContainer = c.textHigh,
            scrim = Color.Black,
        )
    } else {
        lightColorScheme(
            primary = c.accent,
            onPrimary = c.onAccent,
            primaryContainer = c.accent.copy(alpha = 0.14f),
            onPrimaryContainer = c.textHigh,
            secondary = c.accentSecondary,
            onSecondary = Color.White,
            secondaryContainer = c.surfaceHighest,
            onSecondaryContainer = c.textHigh,
            tertiary = c.accentSecondary,
            background = c.background,
            onBackground = c.textHigh,
            surface = c.background,
            onSurface = c.textHigh,
            surfaceVariant = c.surfaceRaised,
            onSurfaceVariant = c.textMedium,
            surfaceContainerLowest = c.background,
            surfaceContainerLow = c.surface,
            surfaceContainer = c.surface,
            surfaceContainerHigh = c.surfaceRaised,
            surfaceContainerHighest = c.surfaceHighest,
            surfaceTint = Color.Transparent,
            inverseSurface = c.inverseSurface,
            inverseOnSurface = c.onInverseSurface,
            outline = c.textLow,
            outlineVariant = c.hairline,
            error = c.danger,
            onError = Color.White,
            errorContainer = c.danger.copy(alpha = 0.12f),
            onErrorContainer = c.textHigh,
            scrim = Color.Black,
        )
    }
}

/**
 * Re-themes [content] dark with the current accent, whatever the app theme is. For media surfaces
 * (the full player) whose look comes from the artwork rather than from the page.
 */
@Composable
fun MediaDarkTheme(content: @Composable () -> Unit) {
    MusicAppTheme(accent = LocalAccentOption.current, darkTheme = true, purple = LocalExtendedColors.current.isPurple, content = content)
}
