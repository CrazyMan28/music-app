package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.HubInfo
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Finds which of a hub's addresses answers right now. A pairing code lists several (LAN, Tailscale,
 * a public name) because the phone may be at home, out and about, or on another network entirely;
 * rather than guess, all of them are tried at once and the first that answers as the right hub wins.
 *
 * "The right hub" means the hub id matches: an address that now belongs to some other hub (a changed
 * DHCP lease, say) is not accepted. The TLS pin makes an impostor fail earlier still.
 */
class ConnectionSelector(
    private val timeoutMs: Long = 2_500,
    private val probe: suspend (HubAddress) -> HubInfo?,
) {
    /** Returns the address to use, or null if none answered. The last good address gets a head start. */
    suspend fun select(addresses: List<HubAddress>, expectedHubId: String, lastGood: HubAddress? = null): HubAddress? {
        val candidates = addresses.distinct()
        if (candidates.isEmpty()) return null
        if (lastGood != null && lastGood in candidates && reaches(lastGood, expectedHubId)) return lastGood
        return firstReachable(candidates.filter { it != lastGood }, expectedHubId)
    }

    private suspend fun reaches(address: HubAddress, expectedHubId: String): Boolean = probeSafely(address)?.hubId == expectedHubId

    private suspend fun probeSafely(address: HubAddress): HubInfo? = try {
        withTimeoutOrNull(timeoutMs) { probe(address) }
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        null // unreachable, wrong certificate, refused: all just mean "not this address"
    }

    /** Probes every candidate at once and returns the first that answers as the right hub. */
    private suspend fun firstReachable(candidates: List<HubAddress>, expectedHubId: String): HubAddress? {
        if (candidates.isEmpty()) return null
        return coroutineScope {
            val results = Channel<HubAddress?>(candidates.size)
            val jobs = candidates.map { address ->
                launch { results.send(address.takeIf { reaches(it, expectedHubId) }) }
            }
            var remaining = candidates.size
            var winner: HubAddress? = null
            // Stop as soon as there is a winner: the others are cancelled and will never report.
            while (remaining > 0 && winner == null) {
                winner = results.receive()
                remaining--
            }
            jobs.forEach { it.cancel() }
            winner
        }
    }
}
