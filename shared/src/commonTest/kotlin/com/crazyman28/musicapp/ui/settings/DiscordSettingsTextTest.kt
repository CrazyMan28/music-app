package com.crazyman28.musicapp.ui.settings

import com.crazyman28.musicapp.presence.DiscordStatus
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class DiscordSettingsTextTest {
    @Test
    fun `the row only says connected when Discord really is`() {
        assertEquals("Connect Discord", connectionTitle(DiscordStatus.Disconnected, linked = false))
        assertEquals("Discord connected", connectionTitle(DiscordStatus.Connected("Hans"), linked = true))
        assertEquals("Connecting to Discord", connectionTitle(DiscordStatus.Connecting, linked = true))
        assertEquals("Discord linked", connectionTitle(DiscordStatus.Problem("Discord isn't running"), linked = true))
    }

    @Test
    fun `status text explains what is going on`() {
        assertEquals("Signed in as Hans", statusText(DiscordStatus.Connected("Hans"), linked = true, enabled = true, signsIn = true))
        assertTrue("sharing is off" in statusText(DiscordStatus.Connected(null), linked = true, enabled = false, signsIn = false))
        assertTrue("Sign in" in statusText(DiscordStatus.Disconnected, linked = false, enabled = true, signsIn = true))
        assertTrue("Discord app on this computer" in statusText(DiscordStatus.Disconnected, linked = false, enabled = true, signsIn = false))
        assertEquals("no SDK", statusText(DiscordStatus.Unavailable("no SDK"), linked = false, enabled = true, signsIn = true))
        assertTrue("App ID" in statusText(DiscordStatus.NotConfigured, linked = false, enabled = false, signsIn = false))
    }
}
