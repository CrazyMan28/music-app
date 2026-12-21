package com.crazyman28.musicapp.sync.protocol

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class HubAddressTest {
    @Test
    fun `ipv4, hostnames and magic dns names parse`() {
        assertEquals(HubAddress("192.168.1.20", 8443), HubAddress.parseOrNull("192.168.1.20:8443"))
        assertEquals(HubAddress("100.101.102.103", 8443), HubAddress.parseOrNull("100.101.102.103:8443"))
        assertEquals(HubAddress("pc.tail1234.ts.net", 443), HubAddress.parseOrNull("pc.tail1234.ts.net:443"))
        assertEquals(HubAddress("relay", 8443), HubAddress.parseOrNull("  relay:8443 "))
    }

    @Test
    fun `ipv6 literals must be bracketed and round trip`() {
        val address = HubAddress.parseOrNull("[fd7a:115c:a1e0::1]:8443")

        assertEquals(HubAddress("fd7a:115c:a1e0::1", 8443), address)
        assertEquals("[fd7a:115c:a1e0::1]:8443", address.toString())
        assertEquals("https://[fd7a:115c:a1e0::1]:8443", address!!.baseUrl)
        assertNull(HubAddress.parseOrNull("fd7a:115c:a1e0::1:8443"))
    }

    @Test
    fun `base url is https with the port`() {
        assertEquals("https://192.168.1.20:8443", HubAddress("192.168.1.20", 8443).baseUrl)
    }

    @Test
    fun `garbage is rejected`() {
        listOf(
            "", "host", "host:", ":8443", "host:0", "host:65536", "host:abc", "ho st:1", "host/x:1",
            "http://host:1", "[::1]", "[::1]8443", "[zz]:1", "-host:1", "host-:1",
        ).forEach { assertNull(HubAddress.parseOrNull(it), "should reject '$it'") }
    }
}

class PairingLinkTest {
    private val fingerprint = "A".repeat(43)
    private val token = "tok_" + "x".repeat(24)

    private fun link(
        addresses: List<HubAddress> = listOf(HubAddress("192.168.1.20", 8443), HubAddress("100.101.102.103", 8443)),
        name: String = "Living-room PC",
    ) = PairingLink("3f2b6b2e-6c1a-4e7a-9c3a-2a1e6f7d9b10", fingerprint, token, addresses, name, HubKind.PC)

    @Test
    fun `a link survives encoding and parsing`() {
        val original = link()

        assertEquals(original, PairingLink.parse(original.encode()))
    }

    @Test
    fun `names with spaces, symbols and unicode survive`() {
        val original = link(name = "Zoë's PC & laptop = 🎵")

        assertEquals("Zoë's PC & laptop = 🎵", PairingLink.parse(original.encode()).name)
    }

    @Test
    fun `an encoded link has no whitespace so it can be pasted anywhere`() {
        assertFalse(link().encode().any { it.isWhitespace() })
        assertTrue(link().encode().startsWith("musicapp://pair?v=1&"))
    }

    @Test
    fun `surrounding whitespace from a paste is ignored`() {
        val original = link()

        assertEquals(original, PairingLink.parse("  \n${original.encode()}\n "))
    }

    @Test
    fun `the token never appears in the string form`() {
        assertFalse(token in link().toString())
        assertFalse(token in link().copy(addresses = listOf(HubAddress("h", 1))).toString())
    }

    @Test
    fun `things that are not pairing links are rejected with a readable reason`() {
        listOf("", "hello", "https://example.com/pair?v=1", "musicapp://other?v=1", "musicapp://pair").forEach {
            val error = assertFailsWith<PairingLink.InvalidLinkException>("should reject '$it'") { PairingLink.parse(it) }
            assertTrue(error.message!!.isNotBlank())
        }
        assertNull(PairingLink.parseOrNull("nope"))
        assertNotNull(PairingLink.parseOrNull(link().encode()))
    }

    @Test
    fun `a link from a newer protocol asks the user to update`() {
        val error = assertFailsWith<PairingLink.InvalidLinkException> {
            PairingLink.parse(link().encode().replace("v=1", "v=2"))
        }

        assertTrue("newer version" in error.message!!, error.message)
    }

    @Test
    fun `a protocol 2 hub still hands out links a protocol 1 app accepts`() {
        // A 1.x app rejects any v above 1, so the link version must not follow Protocol.VERSION.
        assertTrue(Protocol.VERSION >= 2)
        assertEquals(1, Protocol.PAIRING_LINK_VERSION)
        assertTrue(link().encode().startsWith("musicapp://pair?v=1&"))
    }

    @Test
    fun `a link made by a protocol 1 hub still pairs`() {
        val fromOldHub = link().encode() // byte-for-byte what 1.x encoded
        assertEquals(link(), PairingLink.parse(fromOldHub))
        assertFailsWith<PairingLink.InvalidLinkException> { PairingLink.parse(fromOldHub.replace("v=1", "v=0")) }
    }

    @Test
    fun `missing or duplicated parts are rejected`() {
        val good = link().encode()
        fun without(key: String) = good.split('&').filterNot { it.startsWith("$key=") }.joinToString("&")

        listOf("hub", "fp", "t", "n", "k", "a").forEach {
            assertFailsWith<PairingLink.InvalidLinkException>("without $it") { PairingLink.parse(without(it)) }
        }
        assertFailsWith<PairingLink.InvalidLinkException> { PairingLink.parse("$good&t=${"y".repeat(24)}") }
    }

    @Test
    fun `malformed values are rejected`() {
        val good = link().encode()

        listOf(
            good.replace("fp=$fingerprint", "fp=short"),
            good.replace("fp=$fingerprint", "fp=${"A".repeat(44)}"),
            good.replace("t=$token", "t=tiny"),
            good.replace("k=pc", "k=laptop"),
            good.replace("a=192.168.1.20%3A8443", "a=192.168.1.20%3A99999"),
            good.replace("hub=3f2b6b2e-6c1a-4e7a-9c3a-2a1e6f7d9b10", "hub=a%2Fb"),
            good + "&bad",
            good.replace("n=Living-room+PC", "n=+++"),
        ).forEach { assertFailsWith<PairingLink.InvalidLinkException>("should reject $it") { PairingLink.parse(it) } }
    }

    @Test
    fun `more than four addresses are rejected`() {
        val extra = (1..5).joinToString("") { "&a=10.0.0.$it%3A8443" }
        val base = link().encode().split('&').filterNot { it.startsWith("a=") }.joinToString("&")

        assertFailsWith<PairingLink.InvalidLinkException> { PairingLink.parse(base + extra) }
        assertFailsWith<IllegalArgumentException> { link(addresses = (1..5).map { HubAddress("10.0.0.$it", 1) }) }
        assertFailsWith<IllegalArgumentException> { link(addresses = emptyList()) }
    }
}
