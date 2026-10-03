package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.HubIdentity
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.PairResponse
import com.crazyman28.musicapp.sync.protocol.PairingLink
import com.crazyman28.musicapp.sync.protocol.Protocol
import java.io.Closeable
import java.io.File

/** Where a hub keeps its data and how it presents itself. */
data class HubConfig(
    val dataDir: File,
    val name: String,
    val kind: String = HubKind.RELAY,
    val port: Int = DEFAULT_PORT,
    val bindHost: String = "0.0.0.0",
    /** Where audio files live. A PC host points this at the app's own music folder. */
    val blobDir: File = File(dataDir, "blobs"),
    /** Addresses to put in pairing links. Empty means "work them out from the network interfaces". */
    val publicAddresses: List<HubAddress> = emptyList(),
) {
    companion object {
        const val DEFAULT_PORT = 8443
    }
}

/**
 * A sync hub: TLS identity, record store, audio store and the HTTPS server, plus what the host needs
 * to pair devices. The standalone relay and the desktop app's "host sync on this computer" both use
 * this class, so they cannot drift apart.
 *
 * The server does not have to be running to manage the hub: the `pair` and `devices` commands open
 * it, make a change in the shared database file and close it, while `serve` runs in another process.
 */
class HubHost(val config: HubConfig, now: () -> Long = System::currentTimeMillis) : Closeable {
    val identity: HubIdentity = HubIdentity.loadOrCreate(File(config.dataDir, "identity"))
    val store: HubStore = HubStore(File(config.dataDir, "hub.db"), now)
    val blobs: BlobStore = BlobStore(config.blobDir, store)

    private val server = HubServer(store, blobs, identity, config.kind, { config.name }, config.port, config.bindHost, now)
    private var running = false

    val fingerprint: String get() = identity.fingerprint
    val hubId: String get() = store.hubId

    /** The port in use: the real bound port while running (it can differ from the configured one when that is 0). */
    val port: Int get() = if (running) server.boundPort else config.port

    @Synchronized
    fun start() {
        // Remember how this hub presents itself, so `pair` run from another process builds the same links.
        store.metaPut(HubStore.META_NAME, config.name)
        store.metaPut(HubStore.META_PORT, config.port.toString())
        store.metaPut(HubStore.META_ADDRESSES, config.publicAddresses.joinToString(",") { it.toString() })
        server.start()
        running = true
    }

    @Synchronized
    fun stop() {
        if (running) server.stop()
        running = false
    }

    /**
     * A new one-time pairing link, valid for [ttlMs]. It is a secret until used or expired: it lets a
     * device join and read the whole library.
     */
    fun createPairingLink(ttlMs: Long = Protocol.PAIRING_TOKEN_TTL_MS): PairingLink {
        val addresses = config.publicAddresses.ifEmpty { NetworkAddresses.detect(port) }
            // No network at all (or a test): loopback keeps the link well formed.
            .ifEmpty { listOf(HubAddress("127.0.0.1", port)) }
        return PairingLink(
            hubId = hubId,
            fingerprint = fingerprint,
            token = store.createPairingToken(ttlMs),
            addresses = addresses,
            name = config.name,
            kind = config.kind,
        )
    }

    /** Withdraws one pairing code before it is used or expires (the host's "Hide code"). */
    fun cancelPairingCode(token: String): Boolean = store.cancelPairingToken(token)

    /** Withdraws every unused pairing code. */
    fun cancelAllPairingCodes(): Int = store.cancelAllPairingTokens()

    /** Pairs the computer hosting the hub with itself, so it syncs through the same code path as every other device. */
    fun registerLocalDevice(name: String): PairResponse = store.registerLocalDevice(name)

    fun devices(): List<DeviceInfo> = store.devices()

    fun revoke(idOrPrefix: String): Boolean = store.revokeDevice(idOrPrefix)

    override fun close() {
        stop()
        store.close()
    }

    companion object {
        /**
         * Reads back what a previous `serve` stored, so `pair` can be run without repeating the
         * flags. Anything in [overrides] wins.
         */
        fun storedConfig(dataDir: File, defaults: HubConfig, overrides: (HubConfig) -> HubConfig = { it }): HubConfig {
            val dbFile = File(dataDir, "hub.db")
            if (!dbFile.isFile) return overrides(defaults)
            val stored = HubStore(dbFile).use { store ->
                defaults.copy(
                    name = store.metaGet(HubStore.META_NAME) ?: defaults.name,
                    port = store.metaGet(HubStore.META_PORT)?.toIntOrNull() ?: defaults.port,
                    publicAddresses = store.metaGet(HubStore.META_ADDRESSES)
                        ?.split(',')
                        ?.mapNotNull(HubAddress::parseOrNull)
                        .orEmpty(),
                )
            }
            return overrides(stored)
        }
    }
}
