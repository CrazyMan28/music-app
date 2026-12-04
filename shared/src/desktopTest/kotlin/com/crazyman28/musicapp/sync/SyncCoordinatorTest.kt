package com.crazyman28.musicapp.sync

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest

/** Counts passes and answers with whatever the test says; a gate lets a test hold a pass open. */
private class FakeRunner(var connected: Boolean = true) : SyncRunner {
    var runs = 0
    var outcomes = ArrayDeque<SyncOutcome>()
    var gate: CompletableDeferred<Unit>? = null
    var default: SyncOutcome = SyncOutcome.Success(SyncSummary())

    override val isConnected: Boolean get() = connected

    override suspend fun runOnce(): SyncOutcome {
        runs++
        gate?.await()
        return outcomes.removeFirstOrNull() ?: default
    }
}

@OptIn(ExperimentalCoroutinesApi::class)
class SyncCoordinatorTest {
    private val offline = SyncOutcome.Offline("host is asleep")

    private fun TestScope.coordinator(
        runner: SyncRunner,
        auto: MutableStateFlow<Boolean> = MutableStateFlow(true),
        changes: Flow<Unit> = emptyFlow(),
        poll: Long = 10 * 60_000,
        startDelay: Long = 2_000,
    ) = SyncCoordinator(runner, backgroundScope, auto, changes, debounceMs = 3_000, pollMs = poll, startDelayMs = startDelay).also { it.start() }

    @Test
    fun aChangeSyncsAfterTheDebounce_andABurstOfChangesSyncsOnce() = runTest {
        val runner = FakeRunner()
        val changes = MutableSharedFlow<Unit>()
        coordinator(runner, changes = changes, startDelay = 3_600_000L)
        runCurrent()
        repeat(5) {
            changes.emit(Unit)
            advanceTimeBy(500)
        }
        assertEquals(0, runner.runs, "still inside the debounce window")
        advanceTimeBy(3_100)
        runCurrent()
        assertEquals(1, runner.runs)
    }

    @Test
    fun theFirstPassRunsShortlyAfterStart_thenOnTheTimer() = runTest {
        val runner = FakeRunner()
        coordinator(runner, poll = 60_000)
        advanceTimeBy(1_900)
        assertEquals(0, runner.runs)
        advanceTimeBy(200)
        runCurrent()
        assertEquals(1, runner.runs)
        advanceTimeBy(60_000)
        runCurrent()
        assertEquals(2, runner.runs)
    }

    @Test
    fun withAutoSyncOff_onlySyncNowRuns() = runTest {
        val runner = FakeRunner()
        val changes = MutableSharedFlow<Unit>()
        val coordinator = coordinator(runner, auto = MutableStateFlow(false), changes = changes, poll = 60_000)
        runCurrent()
        changes.emit(Unit)
        advanceTimeBy(130_000)
        runCurrent()
        assertEquals(0, runner.runs, "neither changes nor the timer may sync with auto-sync off")
        coordinator.syncNow()
        runCurrent()
        assertEquals(1, runner.runs)
    }

    @Test
    fun turningAutoSyncOnCatchesUpAtOnce() = runTest {
        val runner = FakeRunner()
        val auto = MutableStateFlow(false)
        coordinator(runner, auto = auto, poll = 10 * 60_000)
        advanceTimeBy(5_000) // the start-up pass is skipped: auto-sync is off
        runCurrent()
        assertEquals(0, runner.runs)
        auto.value = true
        runCurrent()
        assertEquals(1, runner.runs)
    }

    @Test
    fun nothingRunsWhileNotConnected() = runTest {
        val runner = FakeRunner(connected = false)
        val coordinator = coordinator(runner, poll = 60_000)
        advanceTimeBy(200_000)
        coordinator.syncNow()
        runCurrent()
        assertEquals(0, runner.runs)
    }

    @Test
    fun anUnreachableHostIsRetriedWithGrowingDelays() = runTest {
        val runner = FakeRunner()
        runner.default = offline
        val changes = MutableSharedFlow<Unit>()
        coordinator(runner, changes = changes, poll = 24 * 3_600_000L)
        advanceTimeBy(2_100)
        runCurrent()
        assertEquals(1, runner.runs, "first attempt")

        // Changes during the back-off do not hammer the dead address.
        changes.emit(Unit)
        advanceTimeBy(10_000)
        runCurrent()
        assertEquals(1, runner.runs)

        advanceTimeBy(20_000) // 30 s after the failure
        runCurrent()
        assertEquals(2, runner.runs, "retry after 30 s")

        advanceTimeBy(59_000)
        runCurrent()
        assertEquals(2, runner.runs, "the second delay is a minute")
        advanceTimeBy(2_000)
        runCurrent()
        assertEquals(3, runner.runs)
    }

    @Test
    fun syncNowIgnoresTheBackoff_andSuccessEndsIt() = runTest {
        val runner = FakeRunner()
        runner.outcomes.add(offline)
        val changes = MutableSharedFlow<Unit>()
        val coordinator = coordinator(runner, changes = changes, poll = 24 * 3_600_000L)
        advanceTimeBy(2_100)
        runCurrent()
        assertEquals(1, runner.runs)

        coordinator.syncNow()
        runCurrent()
        assertEquals(2, runner.runs, "manual sync runs during the back-off")

        // That pass succeeded, so ordinary changes sync again straight away.
        changes.emit(Unit)
        advanceTimeBy(3_100)
        runCurrent()
        assertEquals(3, runner.runs)
        // ...and the pending retry from before was cancelled, so it does not add a pass.
        advanceTimeBy(60_000)
        runCurrent()
        assertEquals(3, runner.runs)
    }

    @Test
    fun aChangeDuringAPassTriggersAnotherAfterwards() = runTest {
        val runner = FakeRunner()
        val gate = CompletableDeferred<Unit>()
        runner.gate = gate
        val changes = MutableSharedFlow<Unit>()
        coordinator(runner, changes = changes, poll = 24 * 3_600_000L)
        advanceTimeBy(2_100)
        runCurrent()
        assertEquals(1, runner.runs, "the first pass is open")

        changes.emit(Unit)
        advanceTimeBy(3_100)
        runCurrent()
        assertEquals(1, runner.runs, "passes never overlap")

        runner.gate = null
        gate.complete(Unit)
        runCurrent() // advanceUntilIdle would not run background-scope work
        assertEquals(2, runner.runs, "the change made during the pass is picked up right after it")
    }

    @Test
    fun revokedStopsRetrying() = runTest {
        val runner = FakeRunner()
        runner.default = SyncOutcome.Revoked
        coordinator(runner, poll = 24 * 3_600_000L)
        advanceTimeBy(2_100)
        runCurrent()
        advanceTimeBy(30 * 60_000)
        runCurrent()
        assertEquals(1, runner.runs, "retrying cannot fix a revoked device")
    }

    @Test
    fun backoffDelaysDoubleAndCap() {
        val delays = (1..8).map { SyncCoordinator.backoffDelayMs(it) }
        assertEquals(listOf(30_000L, 60_000L, 120_000L, 240_000L, 480_000L, 900_000L, 900_000L, 900_000L), delays)
        assertEquals(900_000L, SyncCoordinator.backoffDelayMs(Int.MAX_VALUE))
        assertEquals(30_000L, SyncCoordinator.backoffDelayMs(0))
    }
}
