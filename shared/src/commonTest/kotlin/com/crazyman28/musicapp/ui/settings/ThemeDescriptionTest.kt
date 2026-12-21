package com.crazyman28.musicapp.ui.settings

import com.crazyman28.musicapp.data.settings.ThemeMode
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class ThemeDescriptionTest {
    @Test
    fun `every theme says plainly what it looks like`() {
        assertEquals("Follows your device: Light by day, Dark at night", themeDescription(ThemeMode.SYSTEM))
        assertEquals("White and gray, with your accent color", themeDescription(ThemeMode.LIGHT))
        assertEquals("Black and gray, with your accent color", themeDescription(ThemeMode.DARK))
        assertEquals("The original look: dark with a purple tint and violet accents", themeDescription(ThemeMode.PURPLE))
    }

    @Test
    fun `the accent picker explains itself, and says Purple has its own`() {
        assertTrue("Purple theme" in accentDescription(ThemeMode.PURPLE, "Violet"))
        assertEquals("Mono - no color, just black, white and gray", accentDescription(ThemeMode.DARK, "Mono"))
        assertEquals("Aqua - used for buttons, switches and highlights", accentDescription(ThemeMode.LIGHT, "Aqua"))
    }
}
