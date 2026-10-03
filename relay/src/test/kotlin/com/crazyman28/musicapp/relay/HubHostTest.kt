package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.PairingLink
import com.crazyman28.musicapp.sync.protocol.QrCode
import java.io.File
import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertTrue

class HubHostTest {
    private fun withDir(block: (File) -> Unit) {
        val dir = Files.createTempDirectory("hub-host").toFile()
        try {
            block(dir)
        } finally {
            dir.deleteRecursively()
        }
    }

    private fun config(dir: File, addresses: List<HubAddress> = emptyList(), port: Int = 0) =
        HubConfig(dataDir = dir, name = "Home relay", kind = HubKind.RELAY, port = port, bindHost = "127.0.0.1", publicAddresses = addresses)

    @Test
    fun `a pairing link carries everything a device needs and survives the qr round trip`() = withDir { dir ->
        HubHost(config(dir, listOf(HubAddress("relay.example.net", 8443)))).use { host ->
            host.start()

            val link = host.createPairingLink()

            assertEquals(host.fingerprint, link.fingerprint)
            assertEquals(host.hubId, link.hubId)
            assertEquals("Home relay", link.name)
            assertEquals(HubKind.RELAY, link.kind)
            assertEquals(listOf(HubAddress("relay.example.net", 8443)), link.addresses)
            assertEquals(link, PairingLink.parse(link.encode()))
            assertTrue(QrCode.encode(link.encode()).size > 0)
        }
    }

    @Test
    fun `a new data directory and everything the hub keeps in it are private to its owner`() = withDir { parent ->
        val posix = Files.getFileStore(parent.toPath()).supportsFileAttributeView("posix")
        if (!posix) return@withDir // Windows has no permission bits to check
        val dir = File(parent, "relay-data") // does not exist yet: the hub creates it
        HubHost(config(dir)).use { host ->
            host.start()
            host.registerLocalDevice("this pc")
            host.createPairingLink()
        }

        fun mode(file: File) = java.nio.file.attribute.PosixFilePermissions.toString(Files.getPosixFilePermissions(file.toPath()))
        assertEquals("rwx------", mode(dir), "the data directory")
        assertEquals("rw-------", mode(File(dir, "hub.db")), "the library database (records, AI chats, device token hashes)")
        // SQLite's write-ahead files copy the main file's permissions; they can hold recent writes.
        for (name in listOf("hub.db-wal", "hub.db-shm")) {
            File(dir, name).takeIf { it.exists() }?.let { assertEquals("rw-------", mode(it), name) }
        }
        assertEquals("rwx------", mode(File(dir, "blobs")), "the audio folder")
        assertEquals("rwx------", mode(File(dir, "identity")), "the private key's folder")
    }

    @Test
    fun `every link has its own one time code`() = withDir { dir ->
        HubHost(config(dir)).use { host ->
            host.start()

            assertNotEquals(host.createPairingLink().token, host.createPairingLink().token)
        }
    }

    @Test
    fun `without explicit addresses a link still has a usable address`() = withDir { dir ->
        HubHost(config(dir)).use { host ->
            host.start()

            val link = host.createPairingLink()

            assertTrue(link.addresses.isNotEmpty())
            assertTrue(link.addresses.all { it.port == host.port })
        }
    }

    @Test
    fun `the port in links is the port really bound, not the requested zero`() = withDir { dir ->
        HubHost(config(dir)).use { host ->
            host.start()

            assertNotEquals(0, host.port)
            assertEquals(host.port, host.createPairingLink().addresses.first().port)
        }
    }

    @Test
    fun `the identity and hub id are stable across restarts so paired devices stay paired`() = withDir { dir ->
        val first = HubHost(config(dir)).use { it.start(); it.fingerprint to it.hubId }
        val second = HubHost(config(dir)).use { it.start(); it.fingerprint to it.hubId }

        assertEquals(first, second)
    }

    @Test
    fun `a device paired before a restart still works after it`() = withDir { dir ->
        val token = HubHost(config(dir)).use { host ->
            host.start()
            host.registerLocalDevice("Phone").deviceToken
        }

        HubHost(config(dir)).use { host ->
            assertEquals("Phone", host.store.authenticate(token)?.name)
        }
    }

    @Test
    fun `the host can pair itself`() = withDir { dir ->
        HubHost(config(dir)).use { host ->
            val local = host.registerLocalDevice("This PC")

            assertEquals("This PC", host.devices().single().name)
            assertEquals(host.hubId, local.hubId)
        }
    }

    @Test
    fun `revoking removes the device from the active list`() = withDir { dir ->
        HubHost(config(dir)).use { host ->
            val device = host.registerLocalDevice("Old phone")

            assertTrue(host.revoke(device.deviceId))

            assertTrue(host.devices().single().isRevoked)
            assertFalse(host.revoke(device.deviceId))
        }
    }

    @Test
    fun `the pair command run from another process builds the same links`() = withDir { dir ->
        val addresses = listOf(HubAddress("100.64.0.9", 9443), HubAddress("relay.lan", 9443))
        val servedFingerprint = HubHost(config(dir, addresses).copy(name = "Basement server")).use { host ->
            host.start() // `serve` stores how the hub presents itself
            host.fingerprint
        }

        // The `pair` command is a separate process that only knows the data directory.
        val recovered = HubHost.storedConfig(dir, defaults = HubConfig(dataDir = dir, name = "default"))

        assertEquals("Basement server", recovered.name)
        assertEquals(addresses, recovered.publicAddresses)
        HubHost(recovered).use { admin ->
            val link = admin.createPairingLink()
            assertEquals(servedFingerprint, link.fingerprint)
            assertEquals(addresses, link.addresses)
            assertEquals("Basement server", link.name)
        }
    }

    @Test
    fun `stored settings fall back to defaults for a hub that was never started`() = withDir { dir ->
        val defaults = HubConfig(dataDir = dir, name = "fallback", port = 1234)

        val recovered = HubHost.storedConfig(dir, defaults)

        assertEquals("fallback", recovered.name)
        assertEquals(1234, recovered.port)
    }

    @Test
    fun `explicit overrides win over what was stored`() = withDir { dir ->
        HubHost(config(dir, port = 0)).use { it.start() }

        val recovered = HubHost.storedConfig(dir, HubConfig(dataDir = dir, name = "d")) { it.copy(name = "from flag") }

        assertEquals("from flag", recovered.name)
    }

    @Test
    fun `starting twice is refused and stopping is idempotent`() = withDir { dir ->
        HubHost(config(dir)).use { host ->
            host.start()
            org.junit.Assert.assertThrows(IllegalStateException::class.java) { host.start() }
            host.stop()
            host.stop()
        }
    }
}
