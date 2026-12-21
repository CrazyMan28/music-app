package com.crazyman28.musicapp.presence

import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.util.currentTimeMillis
import com.crazyman28.musicapp.util.logError
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.IO
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * Mirrors what is playing to Discord while the user allows it.
 *
 * Sharing happens only when the "Share what I'm listening to" switch is on AND this device is
 * linked (Connect Discord). Turning either off clears the status and closes the connection.
 * Stopping playback clears it too. Every Discord call runs on [dispatcher], one at a time, inside a
 * guard that logs and swallows failures: Discord being missing, logged out or broken never reaches
 * the player, and the player never waits for Discord.
 */
class DiscordPresenceController(
    private val playback: StateFlow<PlaybackUiState>,
    private val preferences: AppPreferences,
    private val transport: DiscordPresenceTransport,
    private val scope: CoroutineScope,
    private val dispatcher: CoroutineDispatcher = Dispatchers.IO,
    private val now: () -> Long = ::currentTimeMillis,
    /** Discord allows a handful of presence updates per 20 seconds; never send faster than this. */
    private val minIntervalMs: Long = 1_000L,
) {
    val status: StateFlow<DiscordStatus> get() = transport.status
    val connectSignsIn: Boolean get() = transport.connectSignsIn

    private val decider = PresenceDecider()
    private val calls = Mutex()
    private var started = false

    fun start() {
        if (started) return
        started = true
        val active = combine(preferences.discordPresenceEnabled, preferences.discordLinked) { enabled, linked -> enabled && linked }
            .distinctUntilChanged()

        scope.launch(dispatcher) {
            active.collect { on ->
                if (on) {
                    guarded("connect") { transport.connect(interactive = false) }
                } else {
                    guarded("stop") {
                        transport.clearActivity()
                        transport.stop()
                    }
                    decider.forget()
                }
            }
        }

        val connected = transport.status.map { it is DiscordStatus.Connected }.distinctUntilChanged()
        scope.launch(dispatcher) {
            var wasConnected = false
            combine(active, connected, playback) { on, isConnected, state -> Triple(on, isConnected, state) }
                .conflate()
                .collect { (on, isConnected, state) ->
                    if (isConnected && !wasConnected) decider.forget() // a fresh connection shows nothing yet
                    wasConnected = isConnected
                    if (!isConnected) return@collect
                    val desired = if (on) PresenceMapper.map(state, now()) else null
                    val action = decider.next(desired)
                    if (action == PresenceAction.Nothing) return@collect
                    val sent = guarded("update") {
                        when (action) {
                            is PresenceAction.Show -> transport.setActivity(action.activity)
                            PresenceAction.Clear -> transport.clearActivity()
                            PresenceAction.Nothing -> Unit
                        }
                    }
                    if (sent) decider.applied(action)
                    delay(minIntervalMs)
                }
        }
    }

    /** The Connect Discord button: links this device and signs in if needed. */
    fun connect() {
        preferences.setDiscordLinked(true)
        scope.launch(dispatcher) { guarded("connect") { transport.connect(interactive = true) } }
    }

    /** The Disconnect button: clears the status and forgets the link. */
    fun disconnect() {
        preferences.setDiscordLinked(false)
        scope.launch(dispatcher) {
            guarded("unlink") { transport.unlink() }
            decider.forget()
        }
    }

    /** App exit. Clears what is showing; bounded inside the transport, never throws. */
    fun shutdown() {
        try {
            transport.shutdown()
        } catch (t: Throwable) {
            logError(TAG, "Discord shutdown failed", t)
        }
    }

    private suspend fun guarded(what: String, block: suspend () -> Unit): Boolean = calls.withLock {
        try {
            block()
            true
        } catch (e: CancellationException) {
            throw e
        } catch (t: Throwable) {
            logError(TAG, "Discord $what failed; playback is unaffected", t)
            false
        }
    }

    private companion object {
        const val TAG = "DiscordPresence"
    }
}
