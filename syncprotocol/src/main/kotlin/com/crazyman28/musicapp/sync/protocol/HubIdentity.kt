package com.crazyman28.musicapp.sync.protocol

import java.io.ByteArrayInputStream
import java.io.File
import java.math.BigInteger
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.SecureRandom
import java.security.Signature
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.Base64

/**
 * A hub's TLS identity: a self-signed ECDSA P-256 certificate and its key, generated once and kept
 * in a PKCS#12 file. Clients pin [fingerprint], so replacing the identity (deleting the files) means
 * every device has to be paired again; that is the intended way to rotate it.
 *
 * Generated with plain JDK APIs: the app's jlink runtime ships no `keytool`, and the hub runs
 * inside the desktop app as well as in the standalone relay.
 */
class HubIdentity(
    val keyStore: KeyStore,
    val keyStorePassword: CharArray,
    val certificate: X509Certificate,
) {
    val fingerprint: String get() = PinnedTls.fingerprintOf(certificate)

    companion object {
        const val ALIAS = "musicapp-hub"
        private const val KEYSTORE_FILE = "identity.p12"
        private const val PASSWORD_FILE = "identity.pass"
        private const val TEN_YEARS_DAYS = 3650L

        fun generate(commonName: String = "MusicApp Hub", now: Instant = Instant.now(), validityDays: Long = TEN_YEARS_DAYS): HubIdentity {
            val random = SecureRandom()
            val keyPair = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1"), random) }.generateKeyPair()
            val certificate = selfSign(commonName, keyPair.public.encoded, keyPair.private, now, now.plusSeconds(validityDays * 86_400), random)

            val password = ByteArray(24).also(random::nextBytes).let { Base64.getUrlEncoder().withoutPadding().encodeToString(it) }.toCharArray()
            val keyStore = KeyStore.getInstance("PKCS12").apply {
                load(null, null)
                setKeyEntry(ALIAS, keyPair.private, password, arrayOf(certificate))
            }
            return HubIdentity(keyStore, password, certificate)
        }

        /**
         * Loads the identity stored in [directory], creating and saving a new one the first time. A
         * damaged identity is an error rather than something to silently replace: replacing it would
         * quietly unpair every device.
         */
        fun loadOrCreate(directory: File, commonName: String = "MusicApp Hub"): HubIdentity {
            val keyStoreFile = File(directory, KEYSTORE_FILE)
            val passwordFile = File(directory, PASSWORD_FILE)
            if (keyStoreFile.isFile && passwordFile.isFile) {
                val password = passwordFile.readText().trim().toCharArray()
                val keyStore = KeyStore.getInstance("PKCS12").apply { keyStoreFile.inputStream().use { load(it, password) } }
                val certificate = keyStore.getCertificate(ALIAS) as? X509Certificate
                    ?: error("The hub identity in ${keyStoreFile.path} has no certificate")
                return HubIdentity(keyStore, password, certificate)
            }
            check(!keyStoreFile.exists() && !passwordFile.exists()) {
                "The hub identity in ${directory.path} is incomplete; restore both $KEYSTORE_FILE and $PASSWORD_FILE or delete both to start over"
            }
            val identity = generate(commonName)
            OwnerOnlyFiles.createDirectory(directory)
            // The password file goes first so a crash never leaves a keystore nobody can open.
            OwnerOnlyFiles.write(passwordFile, String(identity.keyStorePassword).toByteArray())
            val bytes = java.io.ByteArrayOutputStream().also { identity.keyStore.store(it, identity.keyStorePassword) }.toByteArray()
            OwnerOnlyFiles.write(keyStoreFile, bytes)
            return identity
        }

        /** Builds and signs an X.509 v3 certificate (ecdsa-with-SHA256) by hand; see [Der]. */
        private fun selfSign(
            commonName: String,
            subjectPublicKeyInfo: ByteArray,
            privateKey: PrivateKey,
            notBefore: Instant,
            notAfter: Instant,
            random: SecureRandom,
        ): X509Certificate {
            val signatureAlgorithm = Der.sequence(Der.oid("1.2.840.10045.4.3.2"))
            val name = Der.sequence(Der.set(Der.sequence(Der.oid("2.5.4.3"), Der.utf8String(commonName))))
            val serial = BigInteger(127, random).add(BigInteger.ONE)
            val tbs = Der.sequence(
                Der.explicit(0, Der.integer(BigInteger.valueOf(2))), // version: v3
                Der.integer(serial),
                signatureAlgorithm,
                name, // issuer
                Der.sequence(Der.time(notBefore), Der.time(notAfter)),
                name, // subject
                subjectPublicKeyInfo,
            )
            val signature = Signature.getInstance("SHA256withECDSA").apply {
                initSign(privateKey, random)
                update(tbs)
            }.sign()
            val der = Der.sequence(tbs, signatureAlgorithm, Der.bitString(signature))
            return CertificateFactory.getInstance("X.509").generateCertificate(ByteArrayInputStream(der)) as X509Certificate
        }
    }
}

/** Just enough ASN.1 DER to write a certificate. */
internal object Der {
    fun tlv(tag: Int, content: ByteArray): ByteArray {
        val length = when {
            content.size < 0x80 -> byteArrayOf(content.size.toByte())
            content.size < 0x100 -> byteArrayOf(0x81.toByte(), content.size.toByte())
            content.size < 0x10000 -> byteArrayOf(0x82.toByte(), (content.size shr 8).toByte(), content.size.toByte())
            else -> error("DER content too long for this encoder")
        }
        return byteArrayOf(tag.toByte()) + length + content
    }

    private fun concat(parts: Array<out ByteArray>): ByteArray = parts.fold(ByteArray(0)) { acc, part -> acc + part }

    fun sequence(vararg parts: ByteArray) = tlv(0x30, concat(parts))
    fun set(vararg parts: ByteArray) = tlv(0x31, concat(parts))
    fun explicit(tagNumber: Int, content: ByteArray) = tlv(0xA0 or tagNumber, content)
    fun integer(value: BigInteger) = tlv(0x02, value.toByteArray())
    fun utf8String(value: String) = tlv(0x0C, value.toByteArray(Charsets.UTF_8))
    fun bitString(bytes: ByteArray) = tlv(0x03, byteArrayOf(0) + bytes)

    fun oid(dotted: String): ByteArray {
        val arcs = dotted.split('.').map { it.toLong() }
        require(arcs.size >= 2) { "An OID has at least two arcs" }
        val out = java.io.ByteArrayOutputStream()
        out.write((arcs[0] * 40 + arcs[1]).toInt())
        for (arc in arcs.drop(2)) {
            val groups = ArrayList<Int>()
            var rest = arc
            do {
                groups.add((rest and 0x7F).toInt())
                rest = rest shr 7
            } while (rest > 0)
            groups.reversed().forEachIndexed { index, group -> out.write(if (index < groups.size - 1) group or 0x80 else group) }
        }
        return tlv(0x06, out.toByteArray())
    }

    private val utcFormat = DateTimeFormatter.ofPattern("yyMMddHHmmss'Z'").withZone(ZoneOffset.UTC)
    private val generalizedFormat = DateTimeFormatter.ofPattern("yyyyMMddHHmmss'Z'").withZone(ZoneOffset.UTC)

    /** DER uses UTCTime up to the year 2049 and GeneralizedTime after that. */
    fun time(instant: Instant): ByteArray {
        val year = instant.atZone(ZoneOffset.UTC).year
        return if (year < 2050) tlv(0x17, utcFormat.format(instant).toByteArray()) else tlv(0x18, generalizedFormat.format(instant).toByteArray())
    }
}
