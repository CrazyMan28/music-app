package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.PairRequest
import com.crazyman28.musicapp.sync.protocol.PairingLink
import com.crazyman28.musicapp.sync.protocol.PinnedTls
import com.crazyman28.musicapp.sync.protocol.SyncJson
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.PrintStream
import java.net.ProxySelector
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.nio.file.Files
import kotlinx.serialization.encodeToString
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertNotNull
import kotlin.test.assertTrue

private class CliRun(val exit: Int, val out: String, val err: String)

class CliTest {
    private fun withDir(block: (File) -> Unit) {
        val dir = Files.createTempDirectory("relay-cli").toFile()
        try {
            block(dir)
        } finally {
            dir.deleteRecursively()
        }
    }

    private fun run(vararg args: String, env: Map<String, String> = emptyMap(), awaitShutdown: (HubHost) -> Unit = {}): CliRun {
        val out = ByteArrayOutputStream()
        val err = ByteArrayOutputStream()
        val cli = Cli(PrintStream(out, true), PrintStream(err, true), env::get, version = "9.9.9")
        val exit = cli.run(args.toList(), awaitShutdown)
        return CliRun(exit, out.toString(), err.toString())
    }

    private fun linkIn(output: String): PairingLink {
        val line = output.lines().firstOrNull { it.startsWith("musicapp://") }
        assertNotNull(line, "no pairing link in:\n$output")
        return PairingLink.parse(line)
    }

    @Test
    fun `help lists the commands and a missing command is a usage error`() {
        val help = run("help")
        assertEquals(0, help.exit)
        listOf("serve", "pair", "devices", "revoke", "--public-address", "MUSICAPP_RELAY_DATA").forEach {
            assertTrue(it in help.out, "help should mention $it")
        }
        assertEquals(2, run().exit)
    }

    @Test
    fun `version names the protocol too`() {
        val result = run("version")

        assertEquals(0, result.exit)
        assertTrue("9.9.9" in result.out && "protocol" in result.out, result.out)
    }

    @Test
    fun `unknown commands and options are usage errors that say what was wrong`() {
        val unknownCommand = run("frobnicate")
        val unknownOption = run("pair", "--bogus")
        val missingValue = run("pair", "--port")
        val badPort = run("serve", "--port", "99999")

        listOf(unknownCommand, unknownOption, missingValue, badPort).forEach { assertEquals(2, it.exit, it.err) }
        assertTrue("frobnicate" in unknownCommand.err)
        assertTrue("--bogus" in unknownOption.err)
        assertTrue("--port" in missingValue.err)
        assertTrue("0 to 65535" in badPort.err)
    }

    @Test
    fun `pair prints a link that parses, a qr code and the addresses`() = withDir { dir ->
        val result = run("pair", "--data-dir", dir.path, "--name", "Home relay", "--public-address", "relay.example.net:8443")

        assertEquals(0, result.exit, result.err)
        val link = linkIn(result.out)
        assertEquals("Home relay", link.name)
        assertEquals("relay.example.net:8443", link.addresses.single().toString())
        assertTrue("\u001B[47;30m" in result.out, "the QR code is drawn with explicit colours")
        assertTrue('█' in result.out || '▀' in result.out)
        assertTrue("works once" in result.out && "do not share" in result.out)
    }

    @Test
    fun `every pair run is a new one time code for the same hub`() = withDir { dir ->
        val first = linkIn(run("pair", "--data-dir", dir.path, "--public-address", "h:1").out)
        val second = linkIn(run("pair", "--data-dir", dir.path, "--public-address", "h:1").out)

        assertNotEquals(first.token, second.token)
        assertEquals(first.hubId, second.hubId)
        assertEquals(first.fingerprint, second.fingerprint)
    }

    @Test
    fun `the code printed by pair really pairs a device with a running relay`() = withDir { dir ->
        run("serve", "--data-dir", dir.path, "--port", "0", "--bind", "127.0.0.1", "--public-address", "127.0.0.1:1") { host ->
            // `pair` is a separate invocation, as it is when run next to a `serve` in another process.
            val link = linkIn(run("pair", "--data-dir", dir.path, "--public-address", "127.0.0.1:${host.port}").out)
            val client = HttpClient.newBuilder().sslContext(PinnedTls.sslContext(link.fingerprint)).proxy(ProxySelector.of(null)).build()

            val response = client.send(
                HttpRequest.newBuilder(URI.create("https://127.0.0.1:${host.port}/v1/pair"))
                    .POST(HttpRequest.BodyPublishers.ofString(SyncJson.encodeToString(PairRequest(link.token, "Phone", "android"))))
                    .build(),
                HttpResponse.BodyHandlers.ofString(),
            )

            assertEquals(200, response.statusCode(), response.body())
            assertEquals("Phone", host.devices().single().name)
        }
    }

    @Test
    fun `serve prints where it listens and its identity`() = withDir { dir ->
        val result = run("serve", "--data-dir", dir.path, "--port", "0", "--bind", "127.0.0.1", "--name", "Basement")

        assertEquals(0, result.exit, result.err)
        assertTrue("Basement" in result.out)
        assertTrue("TLS only" in result.out)
        assertTrue(Regex("identity:\\s+[A-Za-z0-9_-]{43}").containsMatchIn(result.out), result.out)
        assertTrue("musicapp-relay pair" in result.out)
    }

    @Test
    fun `settings can come from environment variables`() = withDir { dir ->
        val env = mapOf(
            "MUSICAPP_RELAY_DATA" to dir.path,
            "MUSICAPP_RELAY_NAME" to "From env",
            "MUSICAPP_RELAY_ADDRESSES" to "a.example.net:8443, 100.64.0.9:8443",
        )

        val result = run("pair", env = env)

        assertEquals(0, result.exit, result.err)
        val link = linkIn(result.out)
        assertEquals("From env", link.name)
        assertEquals(listOf("a.example.net:8443", "100.64.0.9:8443"), link.addresses.map { it.toString() })
    }

    @Test
    fun `a flag beats the environment`() = withDir { dir ->
        val result = run("pair", "--name", "From flag", "--public-address", "flag.example.net:1", env = mapOf("MUSICAPP_RELAY_DATA" to dir.path, "MUSICAPP_RELAY_NAME" to "From env", "MUSICAPP_RELAY_ADDRESSES" to "env.example.net:1"))

        val link = linkIn(result.out)
        assertEquals("From flag", link.name)
        assertEquals("flag.example.net:1", link.addresses.single().toString())
    }

    @Test
    fun `an invalid public address is reported clearly`() = withDir { dir ->
        val result = run("pair", "--data-dir", dir.path, "--public-address", "no-port-here")

        assertEquals(2, result.exit)
        assertTrue("no-port-here" in result.err && "host:port" in result.err, result.err)
    }

    @Test
    fun `the code lifetime is bounded`() = withDir { dir ->
        listOf("0", "61", "abc").forEach {
            assertEquals(2, run("pair", "--data-dir", dir.path, "--ttl-minutes", it, "--public-address", "h:1").exit, "ttl $it")
        }
        assertEquals(0, run("pair", "--data-dir", dir.path, "--ttl-minutes", "5", "--public-address", "h:1").exit)
    }

    @Test
    fun `devices lists what is paired and revoke removes one`() = withDir { dir ->
        assertTrue("No devices" in run("devices", "--data-dir", dir.path).out)
        val id = HubHost(HubConfig(dataDir = dir, name = "n")).use { it.registerLocalDevice("Old phone").deviceId }

        val listed = run("devices", "--data-dir", dir.path)
        assertTrue("Old phone" in listed.out && "active" in listed.out && id.take(12) in listed.out, listed.out)

        val revoked = run("revoke", id.take(12), "--data-dir", dir.path)
        assertEquals(0, revoked.exit, revoked.err)
        assertTrue("revoked" in run("devices", "--data-dir", dir.path).out)
    }

    @Test
    fun `revoke refuses a missing, unknown or too short id`() = withDir { dir ->
        HubHost(HubConfig(dataDir = dir, name = "n")).use { it.registerLocalDevice("Only device") }

        assertEquals(2, run("revoke", "--data-dir", dir.path).exit, "no id at all")
        assertEquals(1, run("revoke", "zzzzzzzzzz", "--data-dir", dir.path).exit)
        val tiny = run("revoke", "a", "--data-dir", dir.path)
        assertEquals(1, tiny.exit)
        assertTrue("at least" in tiny.err, tiny.err)
        assertFalse(HubHost(HubConfig(dataDir = dir, name = "n")).use { it.devices().single().isRevoked }, "the device must be untouched")
    }
}
