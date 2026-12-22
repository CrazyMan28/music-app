using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Presentation.Tests.Fakes;

/// <summary>An <see cref="ISyncService"/> whose status the test sets; it records every call.</summary>
internal sealed class FakeSync : ISyncService
{
    private SyncStatus _status = new();

    public event EventHandler<SyncStatus>? Changed;

    public List<string> Calls { get; } = [];

    public SyncStatus Status
    {
        get => _status;
        set
        {
            _status = value;
            Changed?.Invoke(this, value);
        }
    }

    /// <summary>Changes the status without raising <see cref="Changed"/>.</summary>
    public void SetQuietly(SyncStatus status) => _status = status;

    public Func<string, Task<PairResult>> Pair { get; set; } = _ => Task.FromResult<PairResult>(new PairResult.Failure("no"));

    public Func<Task> Refresh { get; set; } = () => Task.CompletedTask;

    public Task<PairResult> PairAsync(string linkText, CancellationToken ct = default)
    {
        Calls.Add($"Pair({linkText})");
        return Pair(linkText);
    }

    public Task UnpairAsync(CancellationToken ct = default)
    {
        Calls.Add("Unpair");
        return Task.CompletedTask;
    }

    public void SyncNow() => Calls.Add("SyncNow");

    public Task<SyncOutcome> SyncNowAsync(CancellationToken ct = default)
    {
        Calls.Add("SyncNowAsync");
        return Task.FromResult<SyncOutcome>(new SyncOutcome.NotConnected());
    }

    public void SetAutoSync(bool enabled) => Calls.Add($"SetAutoSync({enabled})");

    public Func<bool, Task> Hosting { get; set; } = _ => Task.CompletedTask;

    public Task SetHostingAsync(bool enabled)
    {
        Calls.Add($"SetHosting({enabled})");
        return Hosting(enabled);
    }

    public Task ShowPairingCodeAsync()
    {
        Calls.Add("ShowPairingCode");
        return Task.CompletedTask;
    }

    public Task HidePairingCodeAsync()
    {
        Calls.Add("HidePairingCode");
        return Task.CompletedTask;
    }

    public Task RevokeDeviceAsync(string deviceId)
    {
        Calls.Add($"Revoke({deviceId})");
        return Task.CompletedTask;
    }

    public Task RefreshHostAsync()
    {
        Calls.Add("RefreshHost");
        return Refresh();
    }

    public Task WhenStartedAsync() => Task.CompletedTask;

    public static SyncHubInfo Hub(string name = "Den PC", string kind = HubKind.Pc, bool here = false) => new(name, kind, here);

    public static HubConnection Connection(string name = "Den PC") =>
        new("hub-1", HubKind.Pc, name, "fp", ["10.0.0.2:8443"], "device-1", "token");
}
