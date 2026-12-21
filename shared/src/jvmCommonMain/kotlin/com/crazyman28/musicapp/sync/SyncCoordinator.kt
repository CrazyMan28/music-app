package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.settings.AppPreferences
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.min
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.merge
import kotlinx.coroutines.launch

/**
 * Decides *when* the engine runs, while the app is open: shortly after the library changes, on a
 * timer, when auto-sync is switched on, and when the user presses "Sync now". Passes never overlap
 * (they go through one loop), and a change made during a pass triggers another one afterwards.
 *
 * When the hub is unreachable (a laptop host that is asleep, a phone away from home) the next
 * automatic attempts back off from [BACKOFF_BASE_MS] to [BACKOFF_MAX_MS] so a phone is not left
 * knocking on a dead address. "Sync now" always tries immediately.
 *
 * Android also runs the engine from WorkManager while the app is closed; that goes straight to the
 * engine, whose own lock keeps it from overlapping with this loop.
 */
class SyncCoordinator(
    private val runner: SyncRunner,
    private val scope: CoroutineScope,
    private val autoSync: StateFlow<Boolean>,
    private val localChanges: Flow<Unit>,
    private val debounceMs: Long = CHANGE_DEBOUNCE_MS,
    private val pollMs: Long = POLL_INTERVAL_MS,
    private val startDelayMs: Long = START_DELAY_MS,
) {
    private val wake = Channel<Unit>(Channel.CONFLATED)
    private val manualRequested = AtomicBoolean(false)
    private val started = AtomicBoolean(false)

    @Volatile private var backingOff = false
    private var retryJob: Job? = null
    private var failures = 0

    /** Begins watching for reasons to sync. Safe to call more than once. */
    @OptIn(FlowPreview::class)
    fun start() {
        if (!started.compareAndSet(false, true)) return
        scope.launch {
            localChanges.debounce(debounceMs).collect { wake.trySend(Unit) }
        }
        scope.launch {
            // Turning auto-sync on is a reason to catch up right away.
            autoSync.drop(1).filter { it }.collect { wake.trySend(Unit) }
        }
        scope.launch {
            delay(startDelayMs)
            while (true) {
                wake.trySend(Unit)
                delay(pollMs)
            }
        }
        scope.launch {
            for (ignored in wake) {
                val manual = manualRequested.getAndSet(false)
                if (!runner.isConnected) continue
                if (!manual && (!autoSync.value || backingOff)) continue
                run(manual)
            }
        }
    }

    /** "Sync now": runs a pass as soon as the loop is free, whatever the auto-sync setting or back-off. */
    fun syncNow() {
        manualRequested.set(true)
        wake.trySend(Unit)
    }

    private suspend fun run(manual: Boolean) {
        if (manual) cancelBackoff()
        when (runner.runOnce()) {
            is SyncOutcome.Success -> {
                failures = 0
                cancelBackoff()
            }
            is SyncOutcome.Offline, is SyncOutcome.Failed -> scheduleRetry()
            // Nothing to retry: the user has to pair again (revoked) or there is no hub.
            SyncOutcome.Revoked, SyncOutcome.NotConnected -> {
                failures = 0
                cancelBackoff()
            }
        }
    }

    private fun scheduleRetry() {
        failures++
        val wait = backoffDelayMs(failures)
        retryJob?.cancel()
        backingOff = true
        retryJob = scope.launch {
            delay(wait)
            backingOff = false
            wake.trySend(Unit)
        }
    }

    private fun cancelBackoff() {
        retryJob?.cancel()
        retryJob = null
        backingOff = false
    }

    companion object {
        const val CHANGE_DEBOUNCE_MS = 3_000L
        const val POLL_INTERVAL_MS = 5 * 60_000L
        const val START_DELAY_MS = 2_000L
        const val BACKOFF_BASE_MS = 30_000L
        const val BACKOFF_MAX_MS = 15 * 60_000L

        /** 30 s, 1 min, 2 min, ... capped at 15 min. [failures] counts consecutive failures, starting at 1. */
        fun backoffDelayMs(failures: Int): Long {
            val doublings = (failures - 1).coerceIn(0, 20)
            return min(BACKOFF_MAX_MS, BACKOFF_BASE_MS shl doublings)
        }

        /** The tables whose changes are worth a sync. The sync bookkeeping tables are deliberately absent. */
        private val SYNCED_TABLES = arrayOf(
            "songs",
            "playlists",
            "playlist_song_cross_ref",
            "chat_sessions",
            "chat_messages",
            "labels",
            "song_labels",
        )

        /** Emits when the library or a synced preference changes. Preferences emit their current value on collection, so those are skipped. */
        fun localChanges(db: AppDatabase, preferences: AppPreferences): Flow<Unit> = merge(
            db.invalidationTracker.createFlow(*SYNCED_TABLES, emitInitialState = false).map { },
            preferences.accent.drop(1).map { },
            preferences.librarySort.drop(1).map { },
            preferences.artworkBackdrop.drop(1).map { },
            preferences.recentSearches.drop(1).map { },
            preferences.recentPrompts.drop(1).map { },
            preferences.themeMode.drop(1).map { },
            preferences.discordPresenceEnabled.drop(1).map { },
        )
    }
}
