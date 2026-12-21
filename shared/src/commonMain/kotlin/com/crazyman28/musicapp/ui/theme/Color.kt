package com.crazyman28.musicapp.ui.theme

import androidx.compose.runtime.Immutable
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance

// ---- Raw palettes ------------------------------------------------------------------------------
// Dark: layered near-blacks with a faint violet undertone so surfaces read as "ink", not flat gray.
// Light: white paper with the same violet undertone in the raised tiers, so both themes feel like
// the same app. Each tier keeps its role (background < surface < raised < highest) in both.

object Palette {
    val Ink0 = Color(0xFF060509) // window / deepest background
    val Ink1 = Color(0xFF0C0B12) // app background
    val Ink2 = Color(0xFF13111B) // raised surface (cards, sheets)
    val Ink3 = Color(0xFF1B1826) // higher surface (inputs, chips)
    val Ink4 = Color(0xFF252135) // highest surface (pressed / selected)
    val Hairline = Color(0x14FFFFFF) // 8% white - the only divider we use

    val TextHigh = Color(0xFFF6F4FB)
    val TextMedium = Color(0xFFB4AFC4)
    val TextLow = Color(0xFF77728A)

    val Success = Color(0xFF3DDC97)
    val Warning = Color(0xFFFFB547)
    val Danger = Color(0xFFFF5C7A)
}

object LightPalette {
    val Paper0 = Color(0xFFF1EFF7) // window / behind the app
    val Paper1 = Color(0xFFFFFFFF) // app background
    val Paper2 = Color(0xFFF6F5FA) // raised surface (cards, sheets)
    val Paper3 = Color(0xFFEEECF4) // higher surface (inputs, chips)
    val Paper4 = Color(0xFFE4E1EC) // highest surface (pressed / selected)
    val Hairline = Color(0x1A15131C) // 10% ink

    val TextHigh = Color(0xFF15131C)
    val TextMedium = Color(0xFF524D61)
    val TextLow = Color(0xFF6E6981)

    val Success = Color(0xFF047857)
    val Warning = Color(0xFFB45309)
    val Danger = Color(0xFFBE123C)
}

/** Colors for things drawn over artwork, genre gradients and media scrims: the same in both themes. */
object MediaColors {
    val OnMedia = Color.White
    val Scrim = Color.Black

    /** Second stop of the "Liked songs" tile gradient. */
    val LikedPink = Color(0xFFEC4899)
}

/**
 * User-selectable accent. Violet is the brand default; the others are tuned to the same luminance.
 * Each option has a deeper pair for the light theme, so accent text and icons stay readable on white.
 */
enum class AccentOption(
    val label: String,
    val primary: Color,
    val secondary: Color,
    val lightPrimary: Color,
    val lightSecondary: Color,
) {
    Violet("Violet", Color(0xFF8B5CF6), Color(0xFFC084FC), Color(0xFF7C3AED), Color(0xFF9333EA)),
    Indigo("Indigo", Color(0xFF6366F1), Color(0xFF38BDF8), Color(0xFF4F46E5), Color(0xFF0369A1)),
    Magenta("Magenta", Color(0xFFD946EF), Color(0xFFFB7185), Color(0xFFA21CAF), Color(0xFFBE123C)),
    Aqua("Aqua", Color(0xFF14B8A6), Color(0xFF22D3EE), Color(0xFF0F766E), Color(0xFF0E7490)),
    ;

    fun primaryFor(dark: Boolean): Color = if (dark) primary else lightPrimary
    fun secondaryFor(dark: Boolean): Color = if (dark) secondary else lightSecondary

    companion object {
        fun fromName(name: String?): AccentOption = entries.firstOrNull { it.name == name } ?: Violet
    }
}

/**
 * Semantic colors that Material's scheme has no slot for (gradients, glows, text tiers).
 * Read via `MusicTheme.colors`.
 */
@Immutable
data class ExtendedColors(
    val isDark: Boolean,
    val accent: Color,
    val accentSecondary: Color,
    val onAccent: Color,
    val accentSoft: Color, // accent @ ~16% for tonal fills
    val accentGlow: Color, // accent @ ~35% for ambient glows
    val background: Color,
    val surface: Color,
    val surfaceRaised: Color,
    val surfaceHighest: Color,
    val hairline: Color,
    val textHigh: Color,
    val textMedium: Color,
    val textLow: Color,
    val success: Color,
    val warning: Color,
    val danger: Color,
    /** The emphasized control (the big play button): the color with the most contrast to the background. */
    val inverseSurface: Color,
    val onInverseSurface: Color,
    /** Shadows under floating chrome (the mini player). */
    val shadow: Color,
) {
    /** Text and icons over artwork, genre gradients or a media scrim. Those are dark in both themes. */
    val onMedia: Color get() = MediaColors.OnMedia

    /** Base for the translucent overlays on artwork (index badges, the playing indicator). */
    val mediaScrim: Color get() = MediaColors.Scrim

    val accentGradient: Brush get() = Brush.linearGradient(listOf(accent, accentSecondary))
    val accentHorizontalGradient: Brush get() = Brush.horizontalGradient(listOf(accent, accentSecondary))
}

fun extendedColorsFor(accent: AccentOption, dark: Boolean = true): ExtendedColors {
    val primary = accent.primaryFor(dark)
    return if (dark) {
        ExtendedColors(
            isDark = true,
            accent = primary,
            accentSecondary = accent.secondary,
            onAccent = onColorFor(primary),
            accentSoft = primary.copy(alpha = 0.16f),
            accentGlow = primary.copy(alpha = 0.35f),
            background = Palette.Ink1,
            surface = Palette.Ink2,
            surfaceRaised = Palette.Ink3,
            surfaceHighest = Palette.Ink4,
            hairline = Palette.Hairline,
            textHigh = Palette.TextHigh,
            textMedium = Palette.TextMedium,
            textLow = Palette.TextLow,
            success = Palette.Success,
            warning = Palette.Warning,
            danger = Palette.Danger,
            inverseSurface = Palette.TextHigh,
            onInverseSurface = Palette.Ink1,
            shadow = Color.Black,
        )
    } else {
        ExtendedColors(
            isDark = false,
            accent = primary,
            accentSecondary = accent.lightSecondary,
            onAccent = onColorFor(primary),
            accentSoft = primary.copy(alpha = 0.12f),
            accentGlow = primary.copy(alpha = 0.22f),
            background = LightPalette.Paper1,
            surface = LightPalette.Paper2,
            surfaceRaised = LightPalette.Paper3,
            surfaceHighest = LightPalette.Paper4,
            hairline = LightPalette.Hairline,
            textHigh = LightPalette.TextHigh,
            textMedium = LightPalette.TextMedium,
            textLow = LightPalette.TextLow,
            success = LightPalette.Success,
            warning = LightPalette.Warning,
            danger = LightPalette.Danger,
            inverseSurface = LightPalette.TextHigh,
            onInverseSurface = LightPalette.Paper1,
            shadow = Color(0x33241F3A),
        )
    }
}

/**
 * White, unless the accent is so light that white text on it falls below 3:1 (bright aqua), in
 * which case near-black ink reads better.
 */
internal fun onColorFor(fill: Color): Color {
    val whiteContrast = 1.05 / (fill.luminance() + 0.05)
    return if (whiteContrast >= 3.0) Color.White else Palette.Ink1
}
