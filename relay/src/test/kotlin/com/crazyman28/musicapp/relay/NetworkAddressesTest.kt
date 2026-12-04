package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.HubAddress
import java.net.InetAddress
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class NetworkAddressesTest {
    private fun nic(name: String, vararg ips: String, up: Boolean = true, loopback: Boolean = false) =
        NetInterface(name, up, loopback, ips.map { InetAddress.getByName(it) })

    private fun select(vararg interfaces: NetInterface, magicDns: String? = null, port: Int = 8443) =
        NetworkAddresses.select(interfaces.toList(), magicDns, port).map { it.toString() }

    @Test
    fun `tailscale comes before the lan because it works from anywhere`() {
        val result = select(
            nic("eth0", "192.168.1.20"),
            nic("tailscale0", "100.101.102.103"),
            magicDns = "pc.tail1234.ts.net",
        )

        assertEquals(listOf("pc.tail1234.ts.net:8443", "100.101.102.103:8443", "192.168.1.20:8443"), result)
    }

    @Test
    fun `the tailscale range is exactly 100_64_0_0 to 100_127_255_255`() {
        assertTrue(NetworkAddresses.isTailscale("100.64.0.1"))
        assertTrue(NetworkAddresses.isTailscale("100.127.255.254"))
        assertFalse(NetworkAddresses.isTailscale("100.63.255.255"))
        assertFalse(NetworkAddresses.isTailscale("100.128.0.1"))
        assertFalse(NetworkAddresses.isTailscale("101.64.0.1"))
        assertFalse(NetworkAddresses.isTailscale("not an ip"))
    }

    @Test
    fun `private lan ranges are recognised and public addresses are not`() {
        listOf("10.0.0.5", "10.255.255.255", "172.16.0.1", "172.31.255.255", "192.168.0.1").forEach {
            assertTrue(NetworkAddresses.isPrivateLan(it), it)
        }
        listOf("172.15.0.1", "172.32.0.1", "192.167.0.1", "8.8.8.8", "100.100.100.100", "169.254.1.1", "garbage").forEach {
            assertFalse(NetworkAddresses.isPrivateLan(it), it)
        }
    }

    @Test
    fun `container and vm bridges are ignored because no other device can reach them`() {
        val result = select(
            nic("docker0", "172.17.0.1"),
            nic("br-1a2b3c", "172.18.0.1"),
            nic("veth123", "172.19.0.1"),
            nic("virbr0", "192.168.122.1"),
            nic("vboxnet0", "192.168.56.1"),
            nic("wlan0", "192.168.1.20"),
        )

        assertEquals(listOf("192.168.1.20:8443"), result)
    }

    @Test
    fun `loopback, link local and down interfaces are skipped`() {
        val result = select(
            nic("lo", "127.0.0.1", loopback = true),
            nic("eth1", "169.254.10.10"),
            nic("eth2", "192.168.5.5", up = false),
            nic("eth0", "10.0.0.7"),
        )

        assertEquals(listOf("10.0.0.7:8443"), result)
    }

    @Test
    fun `the list is capped at four because it ends up in a qr code`() {
        val result = select(
            nic("eth0", "192.168.1.1", "192.168.1.2", "192.168.1.3"),
            nic("eth1", "10.0.0.1", "10.0.0.2"),
            nic("tailscale0", "100.100.100.1"),
            magicDns = "pc.ts.net",
        )

        assertEquals(4, result.size)
        assertEquals("pc.ts.net:8443", result[0])
        assertEquals("100.100.100.1:8443", result[1])
    }

    @Test
    fun `duplicates are removed and the port is applied`() {
        val result = select(nic("eth0", "192.168.1.20"), nic("eth0:1", "192.168.1.20"), port = 9000)

        assertEquals(listOf("192.168.1.20:9000"), result)
    }

    @Test
    fun `no usable network gives an empty list`() {
        assertEquals(emptyList(), select(nic("lo", "127.0.0.1", loopback = true)))
        assertEquals(emptyList(), select())
    }

    @Test
    fun `a blank magic dns name is ignored`() {
        assertEquals(listOf("10.0.0.7:8443"), select(nic("eth0", "10.0.0.7"), magicDns = "  "))
    }

    @Test
    fun `every produced address is a valid hub address`() {
        val addresses = NetworkAddresses.select(listOf(nic("eth0", "192.168.1.20")), "pc.tail.ts.net", 8443)

        assertEquals(listOf(HubAddress("pc.tail.ts.net", 8443), HubAddress("192.168.1.20", 8443)), addresses)
    }

    @Test
    fun `the magic dns name is read from tailscale status json`() {
        val json = """{"Version":"1.80","Self":{"HostName":"laptop","DNSName":"laptop.tailnet-1234.ts.net.","TailscaleIPs":["100.1.2.3"]}}"""

        assertEquals("laptop.tailnet-1234.ts.net", NetworkAddresses.parseTailscaleDnsName(json))
    }

    @Test
    fun `unexpected tailscale output yields no name rather than an error`() {
        assertNull(NetworkAddresses.parseTailscaleDnsName(""))
        assertNull(NetworkAddresses.parseTailscaleDnsName("not json"))
        assertNull(NetworkAddresses.parseTailscaleDnsName("""{"Self":{}}"""))
        assertNull(NetworkAddresses.parseTailscaleDnsName("""{"Self":{"DNSName":""}}"""))
        assertNull(NetworkAddresses.parseTailscaleDnsName("""{"Self":{"DNSName":"."}}"""))
    }
}
