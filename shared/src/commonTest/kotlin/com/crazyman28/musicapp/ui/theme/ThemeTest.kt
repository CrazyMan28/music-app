package com.crazyman28.musicapp.ui.theme

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.graphics.luminance
import com.crazyman28.musicapp.data.settings.ThemeMode
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class ThemeTest {

    @Test
    fun systemFollowsTheDeviceAndExplicitModesIgnoreIt() {
        assertTrue(ThemeMode.SYSTEM.isDark(systemDark = true))
        assertFalse(ThemeMode.SYSTEM.isDark(systemDark = false))
        assertFalse(ThemeMode.LIGHT.isDark(systemDark = true))
        assertTrue(ThemeMode.DARK.isDark(systemDark = false))
    }

    @Test
    fun eachThemeBuildsTheMatchingSchemes() {
        val light = extendedColorsFor(AccentOption.Violet, dark = false)
        val dark = extendedColorsFor(AccentOption.Violet, dark = true)
        assertFalse(light.isDark)
        assertTrue(dark.isDark)
        assertEquals(LightPalette.Paper1, light.background)
        assertEquals(Palette.Ink1, dark.background)
        assertEquals(light.background, colorSchemeFor(light).background)
        assertEquals(dark.background, colorSchemeFor(dark).background)
        assertEquals(light.textHigh, colorSchemeFor(light).onSurface)
    }

    /** WCAG 2.x: 4.5 for body text, 3.0 for large text, icons and the low-emphasis hint tier. */
    @Test
    fun textAndAccentsAreReadableInBothThemesWithEveryAccent() {
        for (dark in listOf(false, true)) {
            for (accent in AccentOption.entries) {
                val c = extendedColorsFor(accent, dark)
                val where = "${if (dark) "dark" else "light"} / ${accent.label}"
                for ((name, bg) in listOf("background" to c.background, "surface" to c.surface, "raised" to c.surfaceRaised)) {
                    assertAtLeast(4.5, c.textHigh, bg, "$where: textHigh on $name")
                    assertAtLeast(4.5, c.textMedium, bg, "$where: textMedium on $name")
                    assertAtLeast(3.0, c.textLow, bg, "$where: textLow on $name")
                    assertAtLeast(3.0, c.accent, bg, "$where: accent on $name")
                    assertAtLeast(3.0, c.danger, bg, "$where: danger on $name")
                }
                // accentSecondary is used for small labels ("Turn on", "NOW") on the page.
                assertAtLeast(4.5, c.accentSecondary, c.background, "$where: accentSecondary on background")
                assertAtLeast(3.0, c.onAccent, c.accent, "$where: onAccent on accent")
                assertAtLeast(4.5, c.onInverseSurface, c.inverseSurface, "$where: play button glyph")
                assertAtLeast(3.0, c.textLow, c.surfaceHighest, "$where: textLow on highest surface")
            }
        }
    }

    @Test
    fun textOnMediaScrimsIsReadableOverAnyArtwork() {
        // The lightest artwork there is: pure white under the scrims the UI draws.
        for (alpha in listOf(0.45f, 0.55f, 0.6f)) {
            val scrimOverWhite = MediaColors.Scrim.copy(alpha = alpha).compositeOver(Color.White)
            assertAtLeast(3.0, MediaColors.OnMedia, scrimOverWhite, "onMedia over a ${alpha} scrim")
        }
    }

    private fun assertAtLeast(min: Double, fg: Color, bg: Color, what: String) {
        val ratio = contrast(fg.compositeOver(bg), bg)
        assertTrue(ratio >= min, "$what: contrast ${"%.2f".format(ratio)} < $min")
    }

    private fun contrast(a: Color, b: Color): Double {
        val la = a.luminance().toDouble()
        val lb = b.luminance().toDouble()
        return (maxOf(la, lb) + 0.05) / (minOf(la, lb) + 0.05)
    }
}
