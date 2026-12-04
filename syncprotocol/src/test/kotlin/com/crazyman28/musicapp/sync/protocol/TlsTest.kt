package com.crazyman28.musicapp.sync.protocol

import java.io.File
import java.math.BigInteger
import java.net.InetAddress
import java.nio.file.Files
import java.nio.file.attribute.PosixFileAttributeView
import java.nio.file.attribute.PosixFilePermission
import java.security.cert.CertificateException
import java.time.Duration
import java.time.Instant
import java.util.concurrent.TimeUnit
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLException
import javax.net.ssl.SSLServerSocket
import javax.net.ssl.SSLSocket
import kotlin.concurrent.thread
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNotEquals
import kotlin.test.assertTrue

class HubIdentityTest {
    @Test
    fun `a generated certificate is a valid self signed ECDSA certificate`() {
        val identity = HubIdentity.generate("Test Hub")
        val cert = identity.certificate

        cert.verify(cert.publicKey) // signed by its own key
        cert.checkValidity()
        assertEquals("EC", cert.publicKey.algorithm)
        assertEquals("SHA256withECDSA", cert.sigAlgName)
        assertEquals("CN=Test Hub", cert.subjectX500Principal.name)
        assertEquals(cert.subjectX500Principal, cert.issuerX500Principal)
        assertEquals(3, cert.version)
        assertTrue(cert.serialNumber > BigInteger.ZERO)
    }

    @Test
    fun `the certificate is valid for ten years`() {
        val now = Instant.now()
        val cert = HubIdentity.generate(now = now).certificate

        val validFor = Duration.between(cert.notBefore.toInstant(), cert.notAfter.toInstant())
        assertTrue(validFor.toDays() in 3649..3651, "valid for ${validFor.toDays()} days")
    }

    @Test
    fun `validity past 2049 uses GeneralizedTime and still parses`() {
        val cert = HubIdentity.generate(now = Instant.parse("2045-01-01T00:00:00Z"), validityDays = 3650).certificate

        assertEquals(2054, cert.notAfter.toInstant().atZone(java.time.ZoneOffset.UTC).year)
        cert.verify(cert.publicKey)
    }

    @Test
    fun `two identities have different fingerprints`() {
        assertNotEquals(HubIdentity.generate().fingerprint, HubIdentity.generate().fingerprint)
    }

    @Test
    fun `fingerprints are 43 character base64url strings`() {
        val fingerprint = HubIdentity.generate().fingerprint

        assertTrue(Regex("[A-Za-z0-9_-]{43}").matches(fingerprint), fingerprint)
    }

    @Test
    fun `the identity persists across restarts and keeps its fingerprint`() {
        val dir = Files.createTempDirectory("hub-identity").toFile()
        try {
            val first = HubIdentity.loadOrCreate(File(dir, "hub"))
            val second = HubIdentity.loadOrCreate(File(dir, "hub"))

            assertEquals(first.fingerprint, second.fingerprint)
            assertEquals(first.certificate, second.certificate)
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `identity files are readable only by the owner on POSIX`() {
        val dir = Files.createTempDirectory("hub-identity").toFile()
        try {
            val hubDir = File(dir, "hub")
            HubIdentity.loadOrCreate(hubDir)

            if (Files.getFileAttributeView(hubDir.toPath(), PosixFileAttributeView::class.java) != null) {
                val ownerOnly = setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE)
                assertEquals(ownerOnly, Files.getPosixFilePermissions(File(hubDir, "identity.p12").toPath()))
                assertEquals(ownerOnly, Files.getPosixFilePermissions(File(hubDir, "identity.pass").toPath()))
                assertEquals(
                    setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE, PosixFilePermission.OWNER_EXECUTE),
                    Files.getPosixFilePermissions(hubDir.toPath()),
                )
            }
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `a damaged identity is an error and is never silently replaced`() {
        val dir = Files.createTempDirectory("hub-identity").toFile()
        try {
            val hubDir = File(dir, "hub")
            HubIdentity.loadOrCreate(hubDir)
            File(hubDir, "identity.p12").writeBytes(byteArrayOf(1, 2, 3))

            assertFailsWith<Exception> { HubIdentity.loadOrCreate(hubDir) }
            assertContentEquals(byteArrayOf(1, 2, 3), File(hubDir, "identity.p12").readBytes())
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `half an identity is reported rather than papered over`() {
        val dir = Files.createTempDirectory("hub-identity").toFile()
        try {
            val hubDir = File(dir, "hub")
            HubIdentity.loadOrCreate(hubDir)
            File(hubDir, "identity.pass").delete()

            assertFailsWith<IllegalStateException> { HubIdentity.loadOrCreate(hubDir) }
        } finally {
            dir.deleteRecursively()
        }
    }
}

class PinnedTlsTest {
    private fun serverContext(identity: HubIdentity): SSLContext {
        val keyManagers = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
            .apply { init(identity.keyStore, identity.keyStorePassword) }
            .keyManagers
        return SSLContext.getInstance("TLS").apply { init(keyManagers, null, null) }
    }

    /** Runs a one-shot TLS server that answers with "hello" and returns its port. */
    private fun startServer(identity: HubIdentity): Pair<SSLServerSocket, Int> {
        val server = serverContext(identity).serverSocketFactory.createServerSocket(0, 5, InetAddress.getLoopbackAddress()) as SSLServerSocket
        thread(isDaemon = true) {
            runCatching {
                (server.accept() as SSLSocket).use { socket ->
                    socket.startHandshake()
                    socket.getOutputStream().apply { write("hello".toByteArray()); flush() }
                }
            }
        }
        return server to server.localPort
    }

    private fun connect(port: Int, pinnedFingerprint: String, host: String = "127.0.0.1"): String {
        val socket = PinnedTls.sslContext(pinnedFingerprint).socketFactory.createSocket(host, port) as SSLSocket
        socket.soTimeout = TimeUnit.SECONDS.toMillis(10).toInt()
        socket.use {
            it.startHandshake()
            return it.getInputStream().readNBytes(5).decodeToString()
        }
    }

    @Test
    fun `a client connects to the hub whose certificate it pinned`() {
        val identity = HubIdentity.generate()
        val (server, port) = startServer(identity)
        server.use {
            assertEquals("hello", connect(port, identity.fingerprint))
        }
    }

    @Test
    fun `the host name does not matter because the pin identifies the hub`() {
        val identity = HubIdentity.generate("some other name")
        val (server, port) = startServer(identity)
        server.use {
            assertEquals("hello", connect(port, identity.fingerprint, host = "localhost"))
        }
    }

    @Test
    fun `a different certificate is refused even though it is also well formed`() {
        val real = HubIdentity.generate()
        val impostor = HubIdentity.generate()
        val (server, port) = startServer(impostor)
        server.use {
            assertFailsWith<SSLException> { connect(port, real.fingerprint) }
        }
    }

    @Test
    fun `the trust manager rejects a mismatch and accepts the match directly`() {
        val identity = HubIdentity.generate()
        val other = HubIdentity.generate()
        val trust = PinnedTls.trustManager(identity.fingerprint)

        trust.checkServerTrusted(arrayOf(identity.certificate), "ECDHE_ECDSA")
        assertFailsWith<CertificateException> { trust.checkServerTrusted(arrayOf(other.certificate), "ECDHE_ECDSA") }
        assertFailsWith<CertificateException> { trust.checkServerTrusted(emptyArray(), "ECDHE_ECDSA") }
        assertFailsWith<CertificateException> { trust.checkServerTrusted(null, "ECDHE_ECDSA") }
    }

    @Test
    fun `only the leaf certificate counts`() {
        val identity = HubIdentity.generate()
        val other = HubIdentity.generate()
        val trust = PinnedTls.trustManager(other.fingerprint)

        // Pinned fingerprint appears later in the chain, not as the leaf: must still be rejected.
        assertFailsWith<CertificateException> {
            trust.checkServerTrusted(arrayOf(identity.certificate, other.certificate), "ECDHE_ECDSA")
        }
    }

    @Test
    fun `client certificates are never accepted`() {
        val identity = HubIdentity.generate()

        assertFailsWith<CertificateException> {
            PinnedTls.trustManager(identity.fingerprint).checkClientTrusted(arrayOf(identity.certificate), "ECDHE_ECDSA")
        }
    }

    @Test
    fun `a malformed pin is rejected up front`() {
        listOf("", "short", "!!!!", "A".repeat(44), "A".repeat(42)).forEach {
            assertFailsWith<IllegalArgumentException>("should reject '$it'") { PinnedTls.trustManager(it) }
        }
    }
}
