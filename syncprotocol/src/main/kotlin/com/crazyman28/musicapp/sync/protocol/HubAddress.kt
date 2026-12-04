package com.crazyman28.musicapp.sync.protocol

/** A `host:port` a hub can be reached on: a LAN IP, a Tailscale 100.x address, a MagicDNS or public name. */
data class HubAddress(val host: String, val port: Int) {
    init {
        require(port in 1..65535) { "Port out of range" }
        require(host.isNotEmpty()) { "Empty host" }
    }

    private val isIpv6 get() = ':' in host

    /** The base URL for this address. IPv6 literals are bracketed as URLs require. */
    val baseUrl: String get() = "https://${if (isIpv6) "[$host]" else host}:$port"

    override fun toString() = "${if (isIpv6) "[$host]" else host}:$port"

    companion object {
        private val HOSTNAME = Regex("[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?")
        private val IPV6 = Regex("[0-9A-Fa-f:.]{2,45}")

        fun parseOrNull(text: String): HubAddress? {
            val value = text.trim()
            if (value.startsWith("[")) {
                val close = value.indexOf(']')
                if (close < 0 || value.getOrNull(close + 1) != ':') return null
                val host = value.substring(1, close)
                val port = value.substring(close + 2).toIntOrNull() ?: return null
                if (!IPV6.matches(host) || ':' !in host) return null
                return runCatching { HubAddress(host, port) }.getOrNull()
            }
            val colon = value.lastIndexOf(':')
            if (colon <= 0) return null
            val host = value.substring(0, colon)
            val port = value.substring(colon + 1).toIntOrNull() ?: return null
            if (!HOSTNAME.matches(host)) return null
            return runCatching { HubAddress(host, port) }.getOrNull()
        }
    }
}
