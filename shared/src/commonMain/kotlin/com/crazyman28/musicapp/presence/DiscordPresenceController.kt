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

    /** The update Discord turned down last, how often, and whether its backed-off retry is due. */
    private class BackOff(val key: Any, val attempts: Int, @Volatile var due: Boolean = false)

    /** Only touched under [calls]. */
    private var backOff: BackOff? = null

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
                    // Before the connection check: playing while Discord is still connecting counts too.
                    if (state.isPlaying || state.isBuffering) playedSinceLaunch = true
                    if (!isConnected) return@collect
                    var acted = false
                    var rejected: Any? = null
                    // The decider is only ever touched under the lock, so a stop or disconnect can't race it.
                    guarded("update") {
                        if (fresh) {
                            decider.forget() // a fresh connection shows nothing yet
                            backOff = null
                        }
                        val desired = if (on && playedSinceLaunch) PresenceMapper.map(state, now()) else null
                        val action = decider.next(desired)
                        if (action == PresenceAction.Nothing) return@guarded
                        val key = keyOf(action)
                        val waiting = backOff
                        if (waiting != null) {
                            // Discord turned this down: position ticks must not re-send it before the backed-off
                            // retry is due. A different song, play/pause or clear goes out straight away.
                            if (waiting.key == key && !waiting.due) return@guarded
                            if (waiting.key != key) backOff = null
                        }
                        acted = true
                        try {
                            when (action) {
                                is PresenceAction.Show -> transport.setActivity(action.activity)
                                PresenceAction.Clear -> transport.clearActivity()
                                PresenceAction.Nothing -> Unit
                            }
                        } catch (e: PresenceUpdateRejected) {
                            if (e.retryable) {
                                rejected = key
                                logError(TAG, "Discord turned the presence update down (${e.message}); retrying later")
                                return@guarded
                            }
                            // Sending the same thing again can't help: count it as done until something changes.
                            logError(TAG, "Discord refused the presence update for good: ${e.message}")
                        }
                        backOff = null
                        decider.applied(action)
                    }
                    rejected?.let { key -> scheduleRetry(key) }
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

    /** What a retry is about: the same song in the same play/pause state, or clearing. */
    private fun keyOf(action: PresenceAction): Any = when (action) {
        is PresenceAction.Show -> action.activity.trackKey to action.activity.paused
        else -> action
    }

    /**
     * Retries [key] after [retryDelayMs], doubling each time, at most [MAX_RETRIES] times; after that a
     * Discord that keeps refusing waits for the next real change instead.
     */
    private suspend fun scheduleRetry(key: Any) {
        val next = calls.withLock {
            val previous = backOff?.takeIf { it.key == key }
            BackOff(key, (previous?.attempts ?: 0) + 1).also { backOff = it }
        }
        if (next.attempts > MAX_RETRIES) return
        scope.launch(dispatcher) {
            delay(retryDelayMs shl (next.attempts - 1))
            next.due = true
            retryTick.value++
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
