using MusicApp.Core.Presence;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Records what would have been sent to Discord (port of FakeTransport in DiscordPresenceControllerTest.kt).</summary>
public sealed class FakeDiscordPresence : IDiscordPresence
{
    private readonly Lock _gate = new();
    private readonly List<string> _log = [];
    private DiscordStatus _status = new(DiscordState.Off);

    public volatile bool Failing;
    /// <summary>When false, Connect leaves the status alone (Discord not running).</summary>
    public bool ConnectSucceeds { get; set; } = true;

    public event EventHandler<DiscordStatus>? StatusChanged;
    public List<ListeningActivity> Shown { get; } = [];
    public IReadOnlyList<string> Log { get { lock (_gate) return _log.ToList(); } }
    public bool HasListeners => StatusChanged is not null;

    public DiscordStatus Status { get { lock (_gate) return _status; } }

    public void SetStatus(DiscordStatus status)
    {
        lock (_gate) _status = status;
        StatusChanged?.Invoke(this, status);
    }

    private void Add(string entry) { lock (_gate) _log.Add(entry); }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        Add("connect");
        if (Failing) throw new InvalidOperationException("Discord exploded");
        if (ConnectSucceeds) SetStatus(new DiscordStatus(DiscordState.Connected, "tester"));
        return Task.CompletedTask;
    }

    /// <summary>The next SetActivity is lost: the connection drops under it and is back at once (a quick reconnect).</summary>
    public volatile bool LoseNextActivity;

    public Task SetActivityAsync(ListeningActivity activity, CancellationToken ct = default)
    {
        if (Failing) throw new InvalidOperationException("Discord exploded");
        if (LoseNextActivity)
        {
            LoseNextActivity = false;
            Add($"lost:{activity.Title}");
            SetStatus(new DiscordStatus(DiscordState.Problem, Message: "Lost the connection to Discord. Reconnecting…"));
            SetStatus(new DiscordStatus(DiscordState.Connected, "tester"));
            return Task.CompletedTask;
        }
        Add($"set:{activity.Title}:{(activity.Paused ? "paused" : "playing")}");
        lock (_gate) Shown.Add(activity);
        return Task.CompletedTask;
    }

    public Task ClearActivityAsync(CancellationToken ct = default)
    {
        if (Failing) throw new InvalidOperationException("Discord exploded");
        Add("clear");
        return Task.CompletedTask;
    }

    public Task DisconnectAsync()
    {
        Add("disconnect");
        SetStatus(new DiscordStatus(DiscordState.Off));
        return Task.CompletedTask;
    }

    /// <summary>Runs when the app closes Discord (to see what was already done by then).</summary>
    public Action? Disposing { get; set; }

    public ValueTask DisposeAsync()
    {
        Disposing?.Invoke();
        Add("dispose");
        return ValueTask.CompletedTask;
    }
}
