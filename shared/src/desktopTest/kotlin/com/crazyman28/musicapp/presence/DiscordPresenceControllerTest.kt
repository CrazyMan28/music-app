package com.crazyman28.musicapp.presence

import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.MemoryStore
import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Records what would have been sent to Discord. */
private class FakeTransport(var failing: Boolean = false, val signInNeverEnds: Boolean = false) : DiscordPresenceTransport {
    override val status = MutableStateFlow<DiscordStatus>(DiscordStatus.Disconnected)
    override val connectSignsIn = false
    val log = mutableListOf<String>()
    val shown = mutableListOf<ListeningActivity>()
    /** How many of the next updates Discord turns down (a rate limit, a dropped request). */
    var rejectSets = 0
    /** Discord refuses the next update for good (an invalid field): sending it again can't help. */
    var rejectPermanently = 0

    override suspend fun connect(interactive: Boolean) {
        log += "connect(interactive=$interactive)"
        if (failing) error("Discord exploded")
        if (interactive && signInNeverEnds) kotlinx.coroutines.awaitCancellation() // the user is still in the browser
        status.value = DiscordStatus.Connected("tester")
    }

    override suspend fun setActivity(activity: ListeningActivity) {
        if (failing) error("Discord exploded")
        if (rejectPermanently > 0) {
            rejectPermanently--
            log += "refused:${activity.title}"
            throw PresenceUpdateRejected("invalid activity", retryable = false)
        }
        if (rejectSets > 0) {
            rejectSets--
            log += "rejected:${activity.title}"
            throw PresenceUpdateRejected("rate limited", retryable = true)
        }
        log += "set:${activity.title}:${if (activity.paused) "paused" else "playing"}"
        shown += activity
    }

    override suspend fun clearActivity() {
        if (failing) error("Discord exploded")
        log += "clear"
    }

    override suspend fun stop() {
        log += "stop"
        status.value = DiscordStatus.Disconnected
    }

    override suspend fun unlink() {
        log += "unlink"
        status.value = DiscordStatus.Disconnected
    }

    override fun shutdown() {
        log += "shutdown"
    }
}

@OptIn(ExperimentalCoroutinesApi::class)
class DiscordPresenceControllerTest {
    private val song = PlaybackUiState(
        connected = true, songId = 1L, title = "Song One", artist = "Artist",
        isPlaying = true, positionMs = 0L, durationMs = 180_000L,
    )

    /** Owns the controller's coroutines; [close] cancels them at the end of each test. */
    private class Rig(scope: TestScope, enabled: Boolean, linked: Boolean, failing: Boolean = false, signInNeverEnds: Boolean = false) : AutoCloseable {
        private val dispatcher = StandardTestDispatcher(scope.testScheduler)
        private val job = SupervisorJob()
        var clock = 1_000_000L
        val playback = MutableStateFlow(PlaybackUiState(connected = true))
        val prefs = AppPreferences(MemoryStore()).apply {
            setDiscordPresenceEnabled(enabled)
            setDiscordLinked(linked)
        }
        val transport = FakeTransport(failing, signInNeverEnds)
        val controller = DiscordPresenceController(
            playback = playback as StateFlow<PlaybackUiState>,
            preferences = prefs,
            transport = transport,
            scope = CoroutineScope(dispatcher + job),
            dispatcher = dispatcher,
            now = { clock },
        ).also { it.start() }

        override fun close() = job.cancel()
    }

    @Test
    fun followsPlayPauseSeekTrackChangeAndStop() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            advanceUntilIdle()
            rig.playback.value = song
            advanceUntilIdle()
            rig.clock += 5_000
            rig.playback.value = song.copy(positionMs = 5_000) // normal progress: nothing new to send
            advanceUntilIdle()
            rig.playback.value = song.copy(positionMs = 5_000, isPlaying = false)
            advanceUntilIdle()
            rig.playback.value = song.copy(positionMs = 90_000) // resumed after seeking
            advanceUntilIdle()
            rig.playback.value = song.copy(songId = 2L, title = "Song Two", positionMs = 0)
            advanceUntilIdle()
            rig.playback.value = PlaybackUiState(connected = true) // stop
            advanceUntilIdle()

            assertEquals(
                listOf(
                    "connect(interactive=false)",
                    "clear", // anything left from a previous run
                    "set:Song One:playing",
                    "set:Song One:paused",
                    "set:Song One:playing",
                    "set:Song Two:playing",
                    "clear",
                ),
                rig.transport.log,
            )
            assertEquals(rig.clock - 90_000, rig.transport.shown[2].startedAtMs)
        }
    }

    @Test
    fun sendsNothingWhileTheSwitchIsOff() = runTest {
        Rig(this, enabled = false, linked = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            assertTrue(rig.transport.shown.isEmpty())
            assertTrue("connect(interactive=false)" !in rig.transport.log)
        }
    }

    @Test
    fun turningTheSwitchOffClearsAndCloses() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            rig.prefs.setDiscordPresenceEnabled(false)
            advanceUntilIdle()
            val afterOff = rig.transport.log.dropWhile { it != "set:Song One:playing" }.drop(1)
            assertEquals(listOf("clear", "stop"), afterOff)
            rig.playback.value = song.copy(songId = 3L, title = "Song Three")
            advanceUntilIdle()
            assertTrue(rig.transport.shown.none { it.title == "Song Three" })
        }
    }

    @Test
    fun disconnectUnlinksAndForgets() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            rig.controller.disconnect()
            advanceUntilIdle()
            assertTrue("unlink" in rig.transport.log)
            assertEquals(false, rig.prefs.discordLinked.value)
        }
    }

    @Test
    fun connectButtonLinksAndSignsInInteractively() = runTest {
        Rig(this, enabled = true, linked = false).use { rig ->
            advanceUntilIdle()
            rig.controller.connect()
            advanceUntilIdle()
            assertEquals(true, rig.prefs.discordLinked.value)
            assertTrue("connect(interactive=true)" in rig.transport.log)
        }
    }

    @Test
    fun disconnectStillWorksWhileASignInIsOpen() = runTest {
        Rig(this, enabled = true, linked = false, signInNeverEnds = true).use { rig ->
            advanceUntilIdle()
            rig.controller.connect()
            advanceUntilIdle()
            rig.controller.connect() // a second press doesn't start a second sign-in
            advanceUntilIdle()
            rig.controller.disconnect()
            advanceUntilIdle()

            assertEquals(1, rig.transport.log.count { it == "connect(interactive=true)" })
            assertTrue("unlink" in rig.transport.log, rig.transport.log.toString())
            assertFalse(rig.prefs.discordLinked.value)
        }
    }

    @Test
    fun aQueueRestoredAtLaunchStaysOffDiscordUntilTheUserPressesPlay() = runTest {
        // Like Spotify: yesterday's paused song must not pop up on the profile just because the app opened.
        Rig(this, enabled = true, linked = true).use { rig ->
            advanceUntilIdle()
            rig.playback.value = song.copy(isPlaying = false, positionMs = 42_000)
            advanceUntilIdle()
            assertTrue(rig.transport.shown.isEmpty(), rig.transport.log.toString())

            rig.playback.value = song.copy(isPlaying = false, isBuffering = true, positionMs = 42_000) // play pressed
            advanceUntilIdle()
            rig.playback.value = song.copy(positionMs = 42_000)
            advanceUntilIdle()
            assertEquals("set:Song One:playing", rig.transport.log.last { it.startsWith("set:") })

            rig.playback.value = song.copy(isPlaying = false, positionMs = 50_000) // a later pause is shown
            advanceUntilIdle()
            assertEquals("set:Song One:paused", rig.transport.log.last())
        }
    }

    @Test
    fun anUpdateDiscordTurnedDownIsSentAgainEvenWhenNothingElseChanges() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            rig.transport.rejectSets = 1
            // Paused: the player sends no more position ticks, so nothing else would trigger a resend.
            rig.playback.value = song.copy(isPlaying = false, positionMs = 10_000)
            advanceUntilIdle()

            assertEquals(
                listOf("set:Song One:playing", "rejected:Song One", "set:Song One:paused"),
                rig.transport.log.filter { it.contains("Song One") },
            )
        }
    }

    @Test
    fun whileDiscordRateLimitsThePositionTicksDoNotHammerIt() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            advanceUntilIdle()
            rig.transport.rejectSets = 100
            // 30 s of playing: the player ticks its position every 500 ms.
            for (i in 0 until 60) {
                rig.clock += 500
                rig.playback.value = song.copy(positionMs = i * 500L)
                advanceTimeBy(500)
            }
            val attempts = rig.transport.log.count { it == "rejected:Song One" }
            assertTrue(attempts <= 4, "one try plus a few backed-off retries, not one per tick: $attempts")
        }
    }

    @Test
    fun anUpdateDiscordRefusesForGoodIsNotRetried() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            rig.transport.rejectPermanently = 1
            rig.playback.value = song.copy(isPlaying = false, positionMs = 10_000)
            advanceUntilIdle()
            rig.playback.value = song.copy(isPlaying = false, positionMs = 10_000, durationMs = 180_001L)
            advanceUntilIdle()
            assertEquals(1, rig.transport.log.count { it.startsWith("refused:") || it == "set:Song One:paused" }, rig.transport.log.toString())
        }
    }

    @Test
    fun playingBeforeDiscordConnectsStillCountsAsPlayed() = runTest {
        Rig(this, enabled = true, linked = false).use { rig ->
            advanceUntilIdle()
            rig.playback.value = song // played while Discord isn't connected yet
            advanceUntilIdle()
            rig.playback.value = song.copy(isPlaying = false, positionMs = 20_000)
            advanceUntilIdle()
            rig.controller.connect()
            advanceUntilIdle()
            assertEquals("set:Song One:paused", rig.transport.log.lastOrNull { it.startsWith("set:") }, rig.transport.log.toString())
        }
    }

    @Test
    fun anUpdateDiscordKeepsTurningDownIsGivenUpUntilTheNextChange() = runTest {
        Rig(this, enabled = true, linked = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            rig.transport.rejectSets = 100
            rig.playback.value = song.copy(isPlaying = false)
            advanceUntilIdle() // must finish: no endless retry loop
            val attempts = rig.transport.log.count { it == "rejected:Song One" }
            assertTrue(attempts in 2..5, "retried a few times, not forever: $attempts")

            rig.transport.rejectSets = 0
            rig.playback.value = song.copy(songId = 2L, title = "Song Two")
            advanceUntilIdle()
            assertTrue("set:Song Two:playing" in rig.transport.log)
        }
    }

    @Test
    fun aBrokenDiscordNeverReachesThePlayer() = runTest {
        Rig(this, enabled = true, linked = true, failing = true).use { rig ->
            rig.playback.value = song
            advanceUntilIdle()
            rig.transport.status.value = DiscordStatus.Connected(null) // pretend it came up, then every call fails
            rig.playback.value = song.copy(isPlaying = false)
            advanceUntilIdle()
            rig.controller.shutdown()
            // No exception escaped; the player state is untouched.
            assertEquals(false, rig.playback.value.isPlaying)
        }
    }
}
