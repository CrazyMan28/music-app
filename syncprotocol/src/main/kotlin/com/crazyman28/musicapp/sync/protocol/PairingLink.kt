package com.crazyman28.musicapp.sync.protocol

import java.net.URLDecoder
import java.net.URLEncoder
import java.nio.charset.StandardCharsets

/**
 * What the QR code on the host (and the copyable link) carries:
 * `musicapp://pair?v=1&hub=<id>&fp=<tls fingerprint>&t=<one-time token>&a=<host:port>...&n=<name>&k=pc|relay`
 *
 * It is a secret until it is used or expires: [token] pairs a new device. [fingerprint] is the
 * SHA-256 of the hub's TLS certificate, which is how the client knows it is talking to the right
 * hub with no certificate authority involved.
 */
data class PairingLink(
    val hubId: String,
    val fingerprint: String,
    val token: String,
    val addresses: List<HubAddress>,
    val name: String,
    val kind: String,
) {
    init {
        require(addresses.size in 1..Protocol.MAX_PAIRING_ADDRESSES) { "A link needs 1 to ${Protocol.MAX_PAIRING_ADDRESSES} addresses" }
    }

    fun encode(): String = buildString {
        append("musicapp://pair?v=").append(Protocol.PAIRING_LINK_VERSION)
        param("hub", hubId)
        param("fp", fingerprint)
        param("t", token)
        addresses.forEach { param("a", it.toString()) }
        param("n", name)
        param("k", kind)
    }

    /** The token is a credential, so it must never end up in a log line by accident. */
    override fun toString() =
        "PairingLink(hubId=$hubId, fingerprint=$fingerprint, token=<redacted>, addresses=$addresses, name=$name, kind=$kind)"

    private fun StringBuilder.param(key: String, value: String) {
        append('&').append(key).append('=').append(URLEncoder.encode(value, StandardCharsets.UTF_8))
    }

    /** Why a pasted or scanned code was rejected, in words fit to show the user. */
    class InvalidLinkException(message: String) : IllegalArgumentException(message)

    companion object {
        private const val PREFIX = "musicapp://pair?"
        private val HUB_ID = Regex("[A-Za-z0-9-]{8,64}")
        private val FINGERPRINT = Regex("[A-Za-z0-9_-]{43}") // base64url of a SHA-256
        private val TOKEN = Regex("[A-Za-z0-9_-]{16,128}")
        private const val MAX_NAME = 64

        fun parseOrNull(text: String): PairingLink? = runCatching { parse(text) }.getOrNull()

        @Throws(InvalidLinkException::class)
        fun parse(text: String): PairingLink {
            val trimmed = text.trim()
            if (!trimmed.startsWith(PREFIX, ignoreCase = true)) {
                throw InvalidLinkException("That is not a MusicApp pairing code.")
            }
            val params = HashMap<String, MutableList<String>>()
            for (pair in trimmed.substring(PREFIX.length).split('&')) {
                if (pair.isEmpty()) continue
                val eq = pair.indexOf('=')
                if (eq <= 0) throw InvalidLinkException("The pairing code is damaged.")
                val key = pair.substring(0, eq)
                val value = try {
                    URLDecoder.decode(pair.substring(eq + 1), StandardCharsets.UTF_8)
                } catch (e: IllegalArgumentException) {
                    throw InvalidLinkException("The pairing code is damaged.")
                }
                params.getOrPut(key) { mutableListOf() }.add(value)
            }

            fun single(key: String): String =
                params[key]?.singleOrNull() ?: throw InvalidLinkException("The pairing code is missing its \"$key\" part.")

            val version = single("v").toIntOrNull() ?: throw InvalidLinkException("The pairing code is damaged.")
            if (version > Protocol.PAIRING_LINK_VERSION) {
                throw InvalidLinkException("This code is from a newer version of MusicApp. Update the app and try again.")
            }
            if (version < 1) throw InvalidLinkException("The pairing code is damaged.")

            val hubId = single("hub").also { if (!HUB_ID.matches(it)) throw InvalidLinkException("The pairing code is damaged.") }
            val fingerprint = single("fp").also { if (!FINGERPRINT.matches(it)) throw InvalidLinkException("The pairing code is damaged.") }
            val token = single("t").also { if (!TOKEN.matches(it)) throw InvalidLinkException("The pairing code is damaged.") }
            val kind = single("k").also { if (!HubKind.isValid(it)) throw InvalidLinkException("The pairing code is damaged.") }
            val name = single("n").trim().take(MAX_NAME).ifEmpty { throw InvalidLinkException("The pairing code is damaged.") }

            val rawAddresses = params["a"].orEmpty()
            if (rawAddresses.isEmpty() || rawAddresses.size > Protocol.MAX_PAIRING_ADDRESSES) {
                throw InvalidLinkException("The pairing code has no usable address.")
            }
            val addresses = rawAddresses.map {
                HubAddress.parseOrNull(it) ?: throw InvalidLinkException("The pairing code has an invalid address.")
            }
            return PairingLink(hubId, fingerprint, token, addresses, name, kind)
        }
    }
}
