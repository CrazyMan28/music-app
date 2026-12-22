using System.Threading.Channels;

namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// Decides when the engine runs while the app is open (SyncCoordinator.kt): shortly after start, a
/// few seconds after the library or a synced preference changes, on a timer, when auto-sync is
/// switched on, and on "Sync now". Passes never overlap (one loop runs them), and a change made
/// during a pass leads to another afterwards. An unreachable hub is retried with growing pauses
/// (30 s doubling to 15 min); "Sync now" always tries at once.
/// </summary>
public sealed class SyncCoordinator : IAsyncDisposable
{
    public static readonly TimeSpan ChangeDebounce = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan BackoffMax = TimeSpan.FromMinutes(15);

    private readonly ISyncRunner _runner;
    private readonly Func<bool> _autoSync;
    private readonly TimeProvider _time;
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _poll;
    private readonly TimeSpan _startDelay;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private ITimer? _debounceTimer;
    private ITimer? _pollTimer;
    private ITimer? _retryTimer;
    private Task? _loop;
    private int _manual;
    private volatile bool _backingOff;
    private int _failures;
    private bool _disposed;

    public SyncCoordinator(ISyncRunner runner, Func<bool> autoSync, TimeProvider? time = null, TimeSpan? debounce = null, TimeSpan? poll = null, TimeSpan? startDelay = null)
    {
        _runner = runner;
        _autoSync = autoSync;
        _time = time ?? TimeProvider.System;
        _debounce = debounce ?? ChangeDebounce;
        _poll = poll ?? PollInterval;
        _startDelay = startDelay ?? StartDelay;
    }

    /// <summary>Raised after every pass the coordinator ran, with its outcome.</summary>
    public event EventHandler<SyncOutcome>? PassCompleted;

    /// <summary>Begins watching for reasons to sync. Safe to call more than once.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _loop != null) return;
            _pollTimer = _time.CreateTimer(_ => Wake(), null, _startDelay, _poll);
            _loop = Task.Run(LoopAsync);
        }
    }

    /// <summary>The library or a synced preference changed here: sync once things settle.</summary>
    public void NotifyLocalChange()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_debounceTimer == null) _debounceTimer = _time.CreateTimer(_ => Wake(), null, _debounce, Timeout.InfiniteTimeSpan);
            else _debounceTimer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The auto-sync setting changed; switching it on catches up at once.</summary>
    public void NotifyAutoSyncChanged()
    {
        if (_autoSync()) Wake();
    }

    /// <summary>"Sync now": a pass as soon as the loop is free, whatever the auto-sync setting or back-off.</summary>
    public void SyncNow()
    {
        if (_disposed) return;
        Interlocked.Exchange(ref _manual, 1);
        Wake();
    }

    /// <summary>30 s, 1 min, 2 min, ... at most 15 min; <paramref name="failures"/> counts consecutive failures from 1.</summary>
    public static TimeSpan BackoffDelay(int failures)
    {
        var doublings = Math.Clamp(failures - 1, 0, 20);
        var delay = BackoffBase * (1L << doublings);
        return delay < BackoffMax ? delay : BackoffMax;
    }

    private void Wake() => _wake.Writer.TryWrite(true);

    private async Task LoopAsync()
    {
        try
        {
            await foreach (var _ in _wake.Reader.ReadAllAsync(_stop.Token).ConfigureAwait(false))
            {
                var manual = Interlocked.Exchange(ref _manual, 0) == 1;
                if (!_runner.IsConnected) continue;
                if (!manual && (!_autoSync() || _backingOff)) continue;
                await RunAsync(manual).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
    }

    private async Task RunAsync(bool manual)
    {
        if (manual) CancelBackoff();
        SyncOutcome outcome;
        try
        {
            outcome = await _runner.RunOnceAsync(_stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            outcome = new SyncOutcome.Failed(e.Message);
        }
        if (outcome is SyncOutcome.Offline or SyncOutcome.Failed)
        {
            ScheduleRetry();
        }
        else
        {
            // Success, or nothing a retry could fix (revoked, no hub).
            _failures = 0;
            CancelBackoff();
        }
        PassCompleted?.Invoke(this, outcome);
    }

    private void ScheduleRetry()
    {
        _failures++;
        var wait = BackoffDelay(_failures);
        lock (_gate)
        {
            if (_disposed) return;
            _retryTimer?.Dispose();
            _backingOff = true;
            _retryTimer = _time.CreateTimer(_ =>
            {
                _backingOff = false;
                Wake();
            }, null, wait, Timeout.InfiniteTimeSpan);
        }
    }

    private void CancelBackoff()
    {
        lock (_gate)
        {
            _retryTimer?.Dispose();
            _retryTimer = null;
            _backingOff = false;
        }
    }

    /// <summary>Stops the timers and waits for a running pass to end (it is cancelled).</summary>
    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer?.Dispose();
            _pollTimer?.Dispose();
            _retryTimer?.Dispose();
            loop = _loop;
        }
        _wake.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (loop != null)
        {
            try { await loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _stop.Dispose();
    }
}
