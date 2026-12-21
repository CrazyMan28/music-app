package com.crazyman28.musicapp.presence

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class SystemIpcConnectorTest {
    @Test
    fun windowsUsesTheTenNamedPipes() {
        val c = SystemIpcConnector(osName = "Windows 11", env = { null }).candidates()
        assertEquals(10, c.size)
        assertEquals("\\\\.\\pipe\\discord-ipc-0", c.first())
        assertEquals("\\\\.\\pipe\\discord-ipc-9", c.last())
    }

    @Test
    fun linuxLooksInTheRuntimeDirThenTmpIncludingFlatpakAndSnap() {
        val env = mapOf("XDG_RUNTIME_DIR" to "/run/user/1000")
        val c = SystemIpcConnector(osName = "Linux", env = env::get).candidates()
        assertEquals("/run/user/1000/discord-ipc-0", c.first())
        assertTrue("/run/user/1000/app/com.discordapp.Discord/discord-ipc-0" in c)
        assertTrue("/run/user/1000/snap.discord/discord-ipc-0" in c)
        assertTrue("/tmp/discord-ipc-9" in c)
    }
}
