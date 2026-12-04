package com.crazyman28.musicapp.desktop.sync

import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.relay.HubConfig
import com.crazyman28.musicapp.relay.HubHost
import com.crazyman28.musicapp.relay.NetworkAddresses
import com.crazyman28.musicapp.sync.HubConnection
import com.crazyman28.musicapp.sync.SyncConnectionManager
import com.crazyman28.musicapp.sync.SyncCoordinator
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.QrCode
import com.crazyman28.musicapp.sync.protocol.QrMatrix
import java.io.File
import java.net.BindException
import java.net.ServerSocket
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

/** A one-time pairing code on screen: the link (what a paste-only device needs) and its QR code. */
class PairingOffer(val link: String, val qr: QrMatrix, val expiresAt: Long, val token: String)

data class PairedDevice(
    val id: String,
    val name: String,
    val platform: String,
    val lastSeenAt: Long,
    /** The computer's own client of its hub: it cannot be revoked from here. */
    val isThisComputer: Boolean,
)

data class HostState(
    /** The user's choice, remembered across launches. */
    val enabled: Boolean = false,
    /** Starting or stopping. */
    val busy: Boolean = false,
    val running: Boolean = false,
    val port: Int? = null,
    /** Where other devices can reach this computer, as `host:port`. */
    val addresses: List<String> = emptyList(),
    val devices: List<PairedDevice> = emptyList(),
    val offer: PairingOffer? = null,
    /** The name of the device that just used a code, shown once. */
    val justPaired: String? = null,
    val error: String? = null,
)

/**
 * "Host sync on this computer": runs the sync hub inside the desktop app and makes this computer a
 * client of it, so the computer syncs through exactly the same code as the phones that join.
 *
 * The hub only runs while the app is open; for sync that is always available, the standalone relay
 * on a server is the answer, and the screen says so.
 *
 * A computer is either a host or a client of someone else's hub, never both: pairing with a relay
 * while hosting would have it syncing with two hubs at once.
 */
class SyncHostController(
    private val connections: SyncConnectionManager,
    private val coordinator: SyncCoordinator,
    private val settings: KeyValueStore,
    private val hubDir: () -> File,
    private val musicDir: () -> File,
    private val scope: CoroutineScope,
    private val hostName: () -> String,
    private val now: () -> Long = System::currentTimeMillis,
    private val defaultPort: Int = HubConfig.DEFAULT_PORT,
    private val hubFactory: (HubConfig) -> HubHost = { HubHost(it) },
) {
    private val mutex = Mutex()
    private val _state = MutableStateFlow(HostState(enabled = settings.getBoolean(KEY_ENABLED, false)))
    val state: StateFlow<HostState> = _state.asStateFlow()

    private var host: HubHost? = null
    private var deviceIdsWhenOffered: Set<String> = emptySet()

    /** Called once at launch: hosting the user switched on stays on. */
    fun startIfEnabled() {
        if (_state.value.enabled) scope.launch { mutex.withLock { start() } }
    }

    fun setEnabled(enabled: Boolean) {
        scope.launch {
            mutex.withLock {
                settings.putBoolean(KEY_ENABLED, enabled)
                _state.update { it.copy(enabled = enabled, error = null, justPaired = null) }
                if (enabled) start() else stop(forgetLocalDevice = true)
            }
        }
    }

    /** Called when the app exits: stops serving but keeps the setting, so hosting resumes next launch. */
    fun shutdown() {
        // A code that was on screen must not outlive the app: it could still be used when hosting resumes.
        runCatching { host?.cancelAllPairingCodes() }
        runCatching { host?.close() }
        host = null
    }

    fun showPairingCode() {
        scope.launch {
            mutex.withLock {
                val running = host ?: return@withLock
                val (link, knownDevices) = withContext(Dispatchers.IO) {
                    // One live code at a time: showing a new one withdraws the one still on screen.
                    _state.value.offer?.let { running.cancelPairingCode(it.token) }
                    running.createPairingLink() to running.devices().filterNot { it.isRevoked }.map { it.id }.toSet()
                }
                deviceIdsWhenOffered = knownDevices
                val text = link.encode()
                _state.update {
                    it.copy(offer = PairingOffer(text, QrCode.encode(text), now() + Protocol.PAIRING_TOKEN_TTL_MS, link.token), justPaired = null)
                }
            }
        }
    }

    /**
     * Withdraws the code on screen, not just the picture of it: someone who photographed the QR code must not
     * be able to pair after the owner has pressed "Hide code".
     */
    fun hidePairingCode() {
        scope.launch {
            mutex.withLock {
                val offer = _state.value.offer ?: return@withLock
                withContext(Dispatchers.IO) { runCatching { host?.cancelPairingCode(offer.token) } }
                _state.update { it.copy(offer = null) }
            }
        }
    }

    fun revoke(deviceId: String) {
        scope.launch {
            mutex.withLock {
                if (deviceId == connections.connection()?.deviceId) return@withLock
                withContext(Dispatchers.IO) { host?.revoke(deviceId) }
                refreshLocked()
            }
        }
    }

    /** Re-reads the device list and notices a code being used or expiring. The screen calls this every few seconds while it is visible. */
    fun refresh() {
        scope.launch { mutex.withLock { refreshLocked() } }
    }

    // ---- internals (the mutex is held) ----------------------------------------------------------

    private suspend fun start() {
        if (host != null) return
        val existing = connections.connection()
        if (existing != null && !existing.isThisComputer()) {
            _state.update {
                it.copy(
                    running = false,
                    error = "This computer is already syncing with \"${existing.name}\". Disconnect from it first, then host sync here.",
                )
            }
            return
        }
        _state.update { it.copy(busy = true, error = null) }
        var hosted: HubHost? = null
        try {
            hosted = withContext(Dispatchers.IO) { openHub() }
            host = hosted
            adoptAsLocalClient(hosted)
            _state.update { it.copy(port = hosted.port, addresses = addressesFor(hosted.port)) }
            // Fill in the device list before reporting "running", so the screen never shows a running host with no devices.
            refreshLocked()
            _state.update { it.copy(running = true) }
            coordinator.syncNow()
        } catch (e: Exception) {
            host = null
            // Anything that failed after the hub opened must not leave it bound to the port: a retry would
            // then be refused by this very app.
            hosted?.let { leaked -> withContext(NonCancellable) { runCatching { leaked.close() } } }
            _state.update { it.copy(running = false, port = null, addresses = emptyList(), error = describeStartFailure(e)) }
        } finally {
            _state.update { it.copy(busy = false) }
        }
    }

    /** Opens the hub on the port it used before (paired devices remember it), or 8443 the first time, or any free port if that is taken. */
    private fun openHub(): HubHost {
        val directory = hubDir()
        val firstRun = !File(directory, "hub.db").isFile
        val defaults = HubConfig(dataDir = directory, name = hostName(), kind = HubKind.PC, port = defaultPort, blobDir = musicDir())
        val config = HubHost.storedConfig(directory, defaults) { it.copy(name = hostName(), blobDir = musicDir()) }
        return try {
            startHub(config)
        } catch (e: Exception) {
            // Only a hub that has never been paired may move: a stored port is part of every paired device's link.
            if (firstRun && isAddressInUse(e)) startHub(config.copy(port = freePort())) else throw e
        }
    }

    private fun startHub(config: HubConfig): HubHost {
        val hub = hubFactory(config)
        return try {
            hub.start()
            hub
        } catch (e: Exception) {
            runCatching { hub.close() }
            throw e
        }
    }

    /** Registers this computer in its own hub, unless it already is, and tells the engine to use that. */
    private suspend fun adoptAsLocalClient(hub: HubHost) {
        val address = "127.0.0.1:${hub.port}"
        val current = connections.connection()
        val reusable = current != null &&
            current.hubId == hub.hubId &&
            current.fingerprint == hub.fingerprint &&
            current.addresses == listOf(address)
        if (reusable) return
        val registered = withContext(Dispatchers.IO) { hub.registerLocalDevice(hostName()) }
        connections.adopt(
            HubConnection(
                hubId = hub.hubId,
                kind = HubKind.PC,
                name = hostName(),
                fingerprint = hub.fingerprint,
                addresses = listOf(address),
                deviceId = registered.deviceId,
                deviceToken = registered.deviceToken,
                isLocalHost = true,
            ),
        )
    }

    private suspend fun stop(forgetLocalDevice: Boolean) {
        val running = host
        host = null
        if (running != null) {
            withContext(Dispatchers.IO) {
                runCatching { running.cancelAllPairingCodes() }
                if (forgetLocalDevice) connections.connection()?.takeIf { it.isThisComputer() }?.let { runCatching { running.revoke(it.deviceId) } }
                runCatching { running.close() }
            }
        }
        // The library stays; only the link to a hub that is no longer there goes.
        if (forgetLocalDevice && connections.connection()?.isThisComputer() == true) connections.disconnect(tellHub = false)
        _state.update { it.copy(running = false, port = null, addresses = emptyList(), devices = emptyList(), offer = null) }
    }

    private suspend fun refreshLocked() {
        val running = host ?: return
        val devices = withContext(Dispatchers.IO) { runCatching { running.devices() }.getOrNull() } ?: return
        val own = connections.connection()?.deviceId
        val active = devices.filterNot { it.isRevoked }
        val offer = _state.value.offer
        val newcomer = if (offer != null) active.firstOrNull { it.id !in deviceIdsWhenOffered } else null
        _state.update { current ->
            current.copy(
                devices = active.map { PairedDevice(it.id, it.name, it.platform, it.lastSeenAt, isThisComputer = it.id == own) },
                // A code is single-use: once a device has used it, or it has expired, it must not stay on screen.
                offer = if (newcomer != null || (offer != null && now() >= offer.expiresAt)) null else current.offer,
                justPaired = newcomer?.name ?: current.justPaired,
            )
        }
    }

    private fun addressesFor(port: Int): List<String> = NetworkAddresses.detect(port).map { it.toString() }

    private fun HubConnection.isThisComputer(): Boolean = isLocalHost

    private fun isAddressInUse(e: Throwable): Boolean = generateSequence(e) { it.cause }.any { it is BindException }

    private fun freePort(): Int = ServerSocket(0).use { it.localPort }

    private fun describeStartFailure(e: Exception): String =
        if (isAddressInUse(e)) {
            "Another program is already using this computer's sync port (${storedPortHint()}). Close it, then try again."
        } else {
            "Couldn't start sync hosting: ${e.message ?: e::class.simpleName}"
        }

    private fun storedPortHint(): String = runCatching {
        HubHost.storedConfig(hubDir(), HubConfig(dataDir = hubDir(), name = hostName(), port = defaultPort)).port
    }.getOrDefault(defaultPort).toString()

    companion object {
        const val KEY_ENABLED = "sync_host_enabled"
    }
}
