package com.crazyman28.musicapp.sync.protocol

import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Base64
import javax.net.ssl.HostnameVerifier
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLEngine
import javax.net.ssl.TrustManager
import javax.net.ssl.X509ExtendedTrustManager

/**
 * Trust by pinning instead of by certificate authority. A hub on a LAN or Tailscale address has no
 * public name, so there is nothing a CA could vouch for; instead the pairing link carries the
 * SHA-256 of the hub's certificate and the client accepts that certificate and nothing else.
 *
 * Because the pin identifies the certificate itself, the host name is deliberately not checked
 * ([hostnameVerifier]): the same hub is reachable by IP, MagicDNS name or public name. Never use
 * either piece without the other, and never for any server other than a paired hub.
 */
object PinnedTls {
    private val encoder = Base64.getUrlEncoder().withoutPadding()
    private val decoder = Base64.getUrlDecoder()

    /** base64url (no padding) of the SHA-256 of the DER-encoded certificate. */
    fun fingerprintOf(certificate: X509Certificate): String = fingerprintOf(certificate.encoded)

    fun fingerprintOf(der: ByteArray): String = encoder.encodeToString(MessageDigest.getInstance("SHA-256").digest(der))

    fun trustManager(expectedFingerprint: String): X509ExtendedTrustManager = PinnedTrustManager(expectedFingerprint)

    fun sslContext(expectedFingerprint: String): SSLContext =
        SSLContext.getInstance("TLS").apply {
            init(null, arrayOf<TrustManager>(trustManager(expectedFingerprint)), SecureRandom())
        }

    /** Safe only together with [trustManager]; see the class comment. */
    val hostnameVerifier: HostnameVerifier = HostnameVerifier { _, _ -> true }

    // Extends X509ExtendedTrustManager rather than X509TrustManager on purpose: the JDK wraps a plain
    // X509TrustManager with extra algorithm-constraint and host-name checks that would reject a
    // self-signed certificate, and pinning makes those checks pointless.
    private class PinnedTrustManager(expectedFingerprint: String) : X509ExtendedTrustManager() {
        private val expected: ByteArray = try {
            decoder.decode(expectedFingerprint).also { require(it.size == 32) { "A SHA-256 fingerprint is 32 bytes" } }
        } catch (e: IllegalArgumentException) {
            throw IllegalArgumentException("Invalid certificate fingerprint", e)
        }

        private fun verify(chain: Array<out X509Certificate>?) {
            val leaf = chain?.firstOrNull() ?: throw CertificateException("The hub sent no certificate")
            val actual = MessageDigest.getInstance("SHA-256").digest(leaf.encoded)
            if (!MessageDigest.isEqual(expected, actual)) {
                throw CertificateException("The hub's certificate does not match the one this device was paired with")
            }
        }

        override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) = verify(chain)
        override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?, socket: Socket?) = verify(chain)
        override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?, engine: SSLEngine?) = verify(chain)

        override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) =
            throw CertificateException("Client certificates are not used")
        override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?, socket: Socket?) =
            throw CertificateException("Client certificates are not used")
        override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?, engine: SSLEngine?) =
            throw CertificateException("Client certificates are not used")

        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
    }
}
