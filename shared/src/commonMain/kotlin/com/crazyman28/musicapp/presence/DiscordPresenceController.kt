package com.crazyman28.musicapp.presence

import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.util.currentTimeMillis
import com.crazyman28.musicapp.util.logError
import kotlin.concurrent.Volatile
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.IO
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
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
 * Stopping playback clears it too, and nothing is shown until playback first starts after launch (a
 * queue restored paused at launch stays private). Every Discord call runs on [dispatcher], one at a
 * time, inside a guard that logs and swallows failures: Discord being missing, logged out or broken never reaches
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
    /** After Discord turned an update down (rate limit, dropped request), try it again this much later. */
    private val retryDelayMs: Long = 5_000L,
) {
    val status: StateFlow<DiscordStatus> get() = transport.status
    val connectSignsIn: Boolean get() = transport.connectSignsIn

    private val decider = PresenceDecider()
    private val calls = Mutex()
    private var started = false
    @Volatile private var signIn: Job? = null

    /** Bumped to re-run the update after a failure, even when the player has nothing new to say. */
    private val retryTick = MutableStateFlow(0)
    private var failedAttempts = 0

    /**
     * False until playback first starts in this process. The queue restored at launch sits paused,
     * and like Spotify that must not show on Discord until the user presses play.
     */
    private var playedSinceLaunch = false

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
                        decider.forget()
                        transport.clearActivity()
                        transport.stop()
                    }
                }
            }
        }

        val connected = transport.status.map { it is DiscordStatus.Connected }.distinctUntilChanged()
        scope.launch(dispatcher) {
            var wasConnected = false
            combine(active, connected, playback, retryTick) { on, isConnected, state, _ -> Triple(on, isConnected, state) }
                .conflate()
                .collect { (on, isConnected, state) ->
                    val fresh = isConnected && !wasConnected
                    wasConnected = isConnected
                    if (!isConnected) return@collect
                    var acted = false
                    // The decider is only ever touched under the lock, so a stop or disconnect can't race it.
                    val ok = guarded("update") {
                        if (fresh) decider.forget() // a fresh connection shows nothing yet
                        if (state.isPlaying || state.isBuffering) playedSinceLaunch = true
                        val desired = if (on && playedSinceLaunch) PresenceMapper.map(state, now()) else null
                        val action = decider.next(desired)
                        if (action == PresenceAction.Nothing) return@guarded
                        acted = true
                        when (action) {
                            is PresenceAction.Show -> transport.setActivity(action.activity)
                            PresenceAction.Clear -> transport.clearActivity()
                            PresenceAction.Nothing -> Unit
                        }
                        decider.applied(action)
                    }
                    if (ok) {
                        failedAttempts = 0
                    } else if (++failedAttempts <= MAX_RETRIES) {
                        // Not applied, so the decider still wants it; ask again once Discord may take it.
                        // Bounded: a Discord that keeps refusing waits for the next real change instead.
                        scope.launch(dispatcher) {
                            delay(retryDelayMs)
                            retryTick.value++
                        }
                    }
                    if (acted) delay(minIntervalMs)
                }
        }
    }

    /**
     * The Connect Discord button: links this device and signs in if needed. On Android the sign-in can
     * take minutes (the user is in Discord or a browser), so it runs outside the lock: switching sharing
     * off or pressing Disconnect meanwhile still works, and Disconnect cancels the sign-in.
     */
    fun connect() {
        preferences.setDiscordLinked(true)
        if (signIn?.isActive == true) return
        signIn = scope.launch(dispatcher) {
            try {
                transport.connect(interactive = true)
            } catch (e: CancellationException) {
                throw e
            } catch (t: Throwable) {
                logError(TAG, "Discord connect failed; playback is unaffected", t)
            }
        }
    }

    /** The Disconnect button: clears the status and forgets the link. */
    fun disconnect() {
        preferences.setDiscordLinked(false)
        val pending = signIn
        signIn = null
        scope.launch(dispatcher) {
            pending?.cancelAndJoin()
            guarded("unlink") {
                decider.forget()
                transport.unlink()
            }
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
        const val MAX_RETRIES = 3
    }
}
