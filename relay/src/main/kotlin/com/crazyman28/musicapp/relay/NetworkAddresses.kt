package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.Protocol
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.util.concurrent.TimeUnit
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/** What the host knows about one network interface; a plain value so selection can be tested. */
data class NetInterface(
    val name: String,
    val isUp: Boolean,
    val isLoopback: Boolean,
    val addresses: List<InetAddress>,
)

/**
 * Works out the addresses a phone could reach this computer on, for the pairing link: the Tailscale
 * name and address first (they work from anywhere), then ordinary LAN addresses. The client tries
 * them all, so listing a few is fine; the list is capped because the link ends up in a QR code and
 * a denser code is harder to scan.
 */
object NetworkAddresses {
    /** Interfaces that exist for containers and VMs; their addresses mean nothing to another device. */
    private val VIRTUAL_PREFIXES = listOf("docker", "br-", "veth", "virbr", "vmnet", "vboxnet", "podman", "cni", "flannel", "cali", "lxc", "lxd")

    fun detect(port: Int): List<HubAddress> = select(systemInterfaces(), tailscaleDnsName(), port)

    fun select(interfaces: List<NetInterface>, magicDnsName: String?, port: Int): List<HubAddress> {
        val ips = interfaces
            .filter { it.isUp && !it.isLoopback && VIRTUAL_PREFIXES.none { prefix -> it.name.startsWith(prefix, ignoreCase = true) } }
            .flatMap { it.addresses }
            .filterIsInstance<Inet4Address>()
            .filter { !it.isLoopbackAddress && !it.isLinkLocalAddress && !it.isAnyLocalAddress && !it.isMulticastAddress }
            .map { it.hostAddress }
            .distinct()

        val tailscale = ips.filter(::isTailscale)
        val lan = ips.filter(::isPrivateLan)
        return buildList {
            magicDnsName?.takeIf { it.isNotBlank() }?.let { add(it) }
            addAll(tailscale)
            addAll(lan)
        }.distinct()
            .take(Protocol.MAX_PAIRING_ADDRESSES)
            .mapNotNull { HubAddress.parseOrNull("$it:$port") }
    }

    /** 100.64.0.0/10, the carrier-grade NAT range Tailscale hands out. */
    fun isTailscale(ip: String): Boolean {
        val parts = ip.split('.').mapNotNull { it.toIntOrNull() }
        return parts.size == 4 && parts[0] == 100 && parts[1] in 64..127
    }

    /** RFC 1918: 10/8, 172.16/12, 192.168/16. */
    fun isPrivateLan(ip: String): Boolean {
        val parts = ip.split('.').mapNotNull { it.toIntOrNull() }
        if (parts.size != 4) return false
        return parts[0] == 10 || (parts[0] == 172 && parts[1] in 16..31) || (parts[0] == 192 && parts[1] == 168)
    }

    private fun systemInterfaces(): List<NetInterface> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList().map { nic ->
            NetInterface(nic.name, nic.isUp, nic.isLoopback, nic.inetAddresses.toList())
        }
    }.getOrDefault(emptyList())

    /**
     * This machine's MagicDNS name (e.g. `laptop.tailnet-1234.ts.net`) if Tailscale is installed and
     * running. Best effort with a short timeout: a missing or stuck `tailscale` must never delay or
     * break showing a pairing code.
     */
    fun tailscaleDnsName(): String? = runCatching {
        val process = ProcessBuilder("tailscale", "status", "--json").redirectErrorStream(false).start()
        process.outputStream.close()
        if (!process.waitFor(1500, TimeUnit.MILLISECONDS)) {
            process.destroyForcibly()
            return null
        }
        if (process.exitValue() != 0) return null
        parseTailscaleDnsName(process.inputStream.readBytes().decodeToString())
    }.getOrNull()

    internal fun parseTailscaleDnsName(statusJson: String): String? = runCatching {
        val root: JsonObject = Json.parseToJsonElement(statusJson).jsonObject
        root["Self"]?.jsonObject?.get("DNSName")?.jsonPrimitive?.content?.trimEnd('.')?.takeIf { it.isNotBlank() }
    }.getOrNull()
}
