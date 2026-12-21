package com.crazyman28.musicapp.desktop

import androidx.compose.ui.geometry.Size
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull

class AppIdentityTest {
    @Test
    fun windowIconIsBundledAndDecodes() {
        val icon = assertNotNull(AppIdentity.windowIcon, "icons/musicapp.png is missing from the desktop resources")
        assertEquals(Size(256f, 256f), icon.intrinsicSize)
    }

    @Test
    fun taskbarIdentityNeverThrows() {
        // A no-op off Windows; on the Windows CI runner it makes the real Shell32 call.
        AppIdentity.applyWindowsAppUserModelId()
    }
}
