using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Core.Tests.Sync.Engine;

/// <summary>When passes run (SyncCoordinatorTest.kt), on a fake clock.</summary>
public sealed class SyncCoordinatorTests : IAsyncDisposable
{
    private sealed class FakeRunner : ISyncRunner
    {
        private int _runs;
        public bool IsConnected { get; set; } = true;
        public Queue<SyncOutcome> Outcomes { get; } = new();
        public Func<Task>? During { get; set; }
        public int Runs => Volatile.Read(ref _runs);

        public async Task<SyncOutcome> RunOnceAsync(CancellationToken ct = default)
        {
            if (During is { } d) await d();
            Interlocked.Increment(ref _runs);
            SyncOutcome outcome;
            lock (Outcomes) outcome = Outcomes.Count > 0 ? Outcomes.Dequeue() : new SyncOutcome.Success(new SyncSummary());
            return outcome;
        }
    }

    private readonly FakeTimeProvider _time = new();
    private readonly FakeRunner _runner = new();
    private bool _auto = true;
    private SyncCoordinator? _coordinator;

    private readonly SemaphoreSlim _passed = new(0);
    private int _passes;

    private SyncCoordinator Start()
    {
        _coordinator = new SyncCoordinator(_runner, () => _auto, _time);
        _coordinator.PassCompleted += (_, _) =>
        {
            Interlocked.Increment(ref _passes);
            _passed.Release();
        };
        _coordinator.Start();
        return _coordinator;
    }

    /// <summary>
    /// Waits until the coordinator has finished <paramref name="total"/> passes, including what it does
    /// after one (arming the retry timer). Waiting on the runner alone races: the fake clock could be moved
    /// on before the timer exists, and that timer would then never fire.
    /// </summary>
    private async Task WaitForPassesAsync(int total)
    {
        while (Volatile.Read(ref _passes) < total)
            if (!await _passed.WaitAsync(TimeSpan.FromSeconds(10))) throw new TimeoutException($"expected {total} passes, saw {Volatile.Read(ref _passes)}");
    }

    public async ValueTask DisposeAsync()
    {
        if (_coordinator != null) await _coordinator.DisposeAsync();
    }

    /// <summary>Lets the loop react to what just happened, then checks nothing more ran.</summary>
    private async Task AssertRunsStayAsync(int expected)
    {
        await Task.Delay(150);
        Assert.Equal(expected, _runner.Runs);
    }

    [Fact]
    public async Task It_syncs_shortly_after_start_and_then_on_a_timer()
    {
        Start();
        await AssertRunsStayAsync(0);
        _time.Advance(TimeSpan.FromSeconds(2));
        await WaitForPassesAsync(1);
        _time.Advance(TimeSpan.FromMinutes(4));
        await AssertRunsStayAsync(1);
        _time.Advance(TimeSpan.FromMinutes(1));
        await WaitForPassesAsync(2);
    }

    [Fact]
    public async Task A_burst_of_changes_becomes_one_pass_after_they_settle()
    {
        Start();
        _time.Advance(TimeSpan.FromSeconds(2));
        await WaitForPassesAsync(1);

        _coordinator!.NotifyLocalChange();
        _time.Advance(TimeSpan.FromSeconds(1));
        _coordinator.NotifyLocalChange();
        _time.Advance(TimeSpan.FromSeconds(2));
        await AssertRunsStayAsync(1);
        _coordinator.NotifyLocalChange();
        _time.Advance(TimeSpan.FromSeconds(3));
        await WaitForPassesAsync(2);
        await AssertRunsStayAsync(2);
    }

    [Fact]
    public async Task With_auto_sync_off_only_sync_now_runs_and_turning_it_on_catches_up()
    {
        _auto = false;
        Start();
        _time.Advance(TimeSpan.FromSeconds(2));
        _coordinator!.NotifyLocalChange();
        _time.Advance(TimeSpan.FromSeconds(5));
        await AssertRunsStayAsync(0);

        _coordinator.SyncNow();
        await WaitForPassesAsync(1);

        _auto = true;
        _coordinator.NotifyAutoSyncChanged();
        await WaitForPassesAsync(2);
    }

    [Fact]
    public async Task Nothing_runs_without_a_hub()
    {
        _runner.IsConnected = false;
        Start();
        _time.Advance(TimeSpan.FromSeconds(2));
        _coordinator!.SyncNow();
        await AssertRunsStayAsync(0);
    }

    [Fact]
    public async Task An_unreachable_hub_is_retried_with_growing_pauses_but_sync_now_always_tries()
    {
        _runner.Outcomes.Enqueue(new SyncOutcome.Offline("away"));
        _runner.Outcomes.Enqueue(new SyncOutcome.Offline("away"));
        _runner.Outcomes.Enqueue(new SyncOutcome.Failed("boom"));
        Start();
        _time.Advance(TimeSpan.FromSeconds(2));
        await WaitForPassesAsync(1);

        // Backing off: changes and the timer do not knock on a dead address.
        _coordinator!.NotifyLocalChange();
        _time.Advance(TimeSpan.FromSeconds(3));
        await AssertRunsStayAsync(1);
        _time.Advance(TimeSpan.FromSeconds(27));
        await WaitForPassesAsync(2);
        _time.Advance(TimeSpan.FromSeconds(59));
        await AssertRunsStayAsync(2);
        _coordinator.SyncNow();
        await WaitForPassesAsync(3);
        // The manual pass failed too, but its success would have reset; it starts over from 30 s... after 3 failures 2 min.
        _time.Advance(TimeSpan.FromMinutes(2));
        await WaitForPassesAsync(4);
    }

    [Fact]
    public void Back_off_doubles_from_30_seconds_to_at_most_15_minutes()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), SyncCoordinator.BackoffDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(60), SyncCoordinator.BackoffDelay(2));
        Assert.Equal(TimeSpan.FromMinutes(8), SyncCoordinator.BackoffDelay(5));
        Assert.Equal(TimeSpan.FromMinutes(15), SyncCoordinator.BackoffDelay(6));
        Assert.Equal(TimeSpan.FromMinutes(15), SyncCoordinator.BackoffDelay(1000));
        Assert.Equal(TimeSpan.FromSeconds(30), SyncCoordinator.BackoffDelay(0));
    }

    [Fact]
    public async Task A_change_during_a_pass_leads_to_another_pass_and_passes_never_overlap()
    {
        var running = 0;
        var overlapped = false;
        var gate = new TaskCompletionSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.During = async () =>
        {
            if (Interlocked.Increment(ref running) > 1) overlapped = true;
            if (_runner.Runs == 0)
            {
                started.TrySetResult();
                await gate.Task;
            }
            Interlocked.Decrement(ref running);
        };
        Start();
        _coordinator!.SyncNow();
        // Not a fixed delay: on a busy machine the first pass may not have begun yet, and two requests
        // before any pass starts are rightly one pass.
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _coordinator.SyncNow(); // while the first is still running
        gate.SetResult();
        await WaitForPassesAsync(2);
        Assert.False(overlapped);
    }

    [Fact]
    public async Task After_dispose_nothing_runs()
    {
        var coordinator = Start();
        await coordinator.DisposeAsync();
        coordinator.SyncNow();
        coordinator.NotifyLocalChange();
        _time.Advance(TimeSpan.FromMinutes(10));
        await AssertRunsStayAsync(0);
        await coordinator.DisposeAsync();
    }
}
