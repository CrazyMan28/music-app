package com.crazyman28.musicapp.ui.theme

import androidx.compose.runtime.Immutable
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color

// ---- Raw palette -------------------------------------------------------------------------------
// Layered near-blacks with a faint violet undertone so surfaces read as "ink", not flat gray.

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

/** User-selectable accent. Violet is the brand default; the others are tuned to the same luminance. */
enum class AccentOption(val label: String, val primary: Color, val secondary: Color) {
    Violet("Violet", Color(0xFF8B5CF6), Color(0xFFC084FC)),
    Indigo("Indigo", Color(0xFF6366F1), Color(0xFF38BDF8)),
    Magenta("Magenta", Color(0xFFD946EF), Color(0xFFFB7185)),
    Aqua("Aqua", Color(0xFF14B8A6), Color(0xFF22D3EE)),
    ;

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
) {
    val accentGradient: Brush get() = Brush.linearGradient(listOf(accent, accentSecondary))
    val accentHorizontalGradient: Brush get() = Brush.horizontalGradient(listOf(accent, accentSecondary))
}

fun extendedColorsFor(accent: AccentOption) = ExtendedColors(
    accent = accent.primary,
    accentSecondary = accent.secondary,
    onAccent = Color.White,
    accentSoft = accent.primary.copy(alpha = 0.16f),
    accentGlow = accent.primary.copy(alpha = 0.35f),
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
)
