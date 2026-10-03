package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.data.sync.ConnectResult
import com.crazyman28.musicapp.data.sync.SyncConnectionInfo
import com.crazyman28.musicapp.data.sync.SyncController
import com.crazyman28.musicapp.data.sync.SyncHostKind
import com.crazyman28.musicapp.data.sync.SyncProblem
import com.crazyman28.musicapp.data.sync.SyncStatus
import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.PairingLink
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn

/** Keeps the connection and cursor in the secure preferences, where API keys already live. */
class SecurePrefsSyncCredentialStore(private val prefs: SecurePrefs) : SyncCredentialStore {
    override var connectionJson: String?
        get() = prefs.syncConnectionJson
        set(value) {
            prefs.syncConnectionJson = value
        }

    override var cursorJson: String?
        get() = prefs.syncCursorJson
        set(value) {
            prefs.syncCursorJson = value
        }
}

/** Connects the sync screen to the engine and the coordinator. */
class DefaultSyncController(
    private val engine: SyncEngine,
    private val coordinator: SyncCoordinator,
    scope: CoroutineScope,
    /** Shown on the hub's device list, so the owner can tell their devices apart. */
    private val deviceName: () -> String,
    private val platform: String,
) : SyncController {

    override val connection: StateFlow<SyncConnectionInfo?> =
        engine.connectionState
            .map { it?.toInfo() }
            .stateIn(scope, SharingStarted.Eagerly, engine.connectionState.value?.toInfo())

    override val status: StateFlow<SyncStatus> =
        engine.state
            .map { it.toStatus() }
            .stateIn(scope, SharingStarted.Eagerly, engine.state.value.toStatus())

    override suspend fun connect(linkText: String): ConnectResult {
        val current = engine.connection()
        if (current != null) {
            return ConnectResult.Failed("This device is already connected to \"${current.name}\". Disconnect from it first.")
        }
        val link = try {
            PairingLink.parse(linkText.trim())
        } catch (e: PairingLink.InvalidLinkException) {
            return ConnectResult.Failed("That doesn't look like a MusicApp pairing link. Scan the QR code on the host again, or copy the whole link.")
        }
        return when (val result = engine.pair(link, deviceName(), platform)) {
            is PairResult.Success -> {
                coordinator.syncNow()
                ConnectResult.Connected(result.connection.toInfo())
            }
            is PairResult.Failure -> ConnectResult.Failed(result.message)
        }
    }

    override suspend fun disconnect() = engine.disconnect(tellHub = true)

    override fun syncNow() = coordinator.syncNow()
}

/**
 * A connection whose every address is this machine is the computer hosting the hub and syncing with
 * it; a link scanned from another device never contains loopback addresses.
 */
internal fun HubConnection.toInfo() = SyncConnectionInfo(
    hubName = name,
    kind = if (kind == HubKind.PC) SyncHostKind.PC else SyncHostKind.RELAY,
    isLocalHost = addresses.isNotEmpty() && addresses.all { isLoopback(it) },
)

private fun isLoopback(address: String): Boolean {
    val host = HubAddress.parseOrNull(address)?.host ?: return false
    return host == "localhost" || host == "::1" || host.startsWith("127.")
}

internal fun SyncState.toStatus(): SyncStatus {
    val summary = (lastOutcome as? SyncOutcome.Success)?.summary
    val problem = when (val outcome = lastOutcome) {
        is SyncOutcome.Offline -> SyncProblem.Offline(outcome.message)
        SyncOutcome.Revoked -> SyncProblem.Revoked
        is SyncOutcome.Failed -> SyncProblem.Failed(outcome.message)
        else -> null
    }
    return SyncStatus(running, phase, lastSuccessAt, problem, summary?.waitingForAudio ?: 0)
}
