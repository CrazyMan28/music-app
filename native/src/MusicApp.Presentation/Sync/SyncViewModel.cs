using CommunityToolkit.Mvvm.ComponentModel;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Presentation.Sync;

/// <summary>
/// The "Phone sync" screen (SyncScreen.kt and the old PC app's SyncHostSection.kt): either set up, with the hub's
/// name, how sync is doing, "Sync now", auto-sync and unpair; or not set up, with the two ways in (host sync on this
/// PC and show a pairing code, or paste a pairing link from a hub). Status changes arrive on a background thread;
/// they are coalesced and applied on the UI thread through the dispatcher.
/// </summary>
public sealed partial class SyncViewModel : ObservableObject
{
    private readonly ISyncService _sync;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private SyncStatus _status;
    private int _applyPending;

    public SyncViewModel(ISyncService sync, IUiDispatcher ui, TimeProvider? time = null)
    {
        _sync = sync;
        _ui = ui;
        _time = time ?? TimeProvider.System;
        _status = sync.Status;
        Apply(_status);
        _sync.Changed += OnSyncChanged;
    }

    // Which parts of the screen show

    [ObservableProperty]
    public partial bool IsUnavailable { get; private set; }

    [ObservableProperty]
    public partial string UnavailableReason { get; private set; } = "";

    /// <summary>Paired with a hub (this PC's own, when it hosts).</summary>
    [ObservableProperty]
    public partial bool IsSetUp { get; private set; }

    /// <summary>Sync works here but no hub yet: offer hosting and pairing.</summary>
    [ObservableProperty]
    public partial bool IsNotSetUp { get; private set; }

    /// <summary>"Host sync on this PC": while not set up, and while this PC is the host.</summary>
    [ObservableProperty]
    public partial bool ShowHostSection { get; private set; }

    [ObservableProperty]
    public partial bool ShowOptions { get; private set; }

    // The hub and how sync is doing

    [ObservableProperty]
    public partial string HubName { get; private set; } = "";

    [ObservableProperty]
    public partial string HubDescription { get; private set; } = "";

    /// <summary>Unpairing is for someone else's hub; this PC's own hub is stopped with the hosting switch.</summary>
    [ObservableProperty]
    public partial bool CanUnpair { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSyncNow), nameof(SyncNowLabel))]
    public partial bool IsRunning { get; private set; }

    public bool CanSyncNow => IsSetUp && !IsRunning;

    public string SyncNowLabel => IsRunning ? "Syncing…" : "Sync now";

    [ObservableProperty]
    public partial string StatusLine { get; private set; } = "";

    /// <summary>"Up to date", "Needs attention", or empty.</summary>
    [ObservableProperty]
    public partial string Badge { get; private set; } = "";

    // Host

    [ObservableProperty]
    public partial bool IsHosting { get; set; }

    /// <summary>Re-reads what changes with the clock ("5 min ago"); the page calls this every second while it is visible.</summary>
    public Task TickAsync()
    {
        StatusLine = DescribeStatusLine(_status);
        return Task.CompletedTask;
    }

    /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago"; a time in the future (clock skew) reads as just now.</summary>
    public static string RelativeTime(long then, long now)
    {
        var seconds = Math.Max(0, (now - then) / 1000);
        return seconds switch
        {
            < 45 => "just now",
            < 90 * 60 => $"{Math.Max(1, (seconds + 30) / 60)} min ago",
            < 36 * 3600 => $"{(seconds + 1800) / 3600} h ago",
            _ => $"{(seconds + 43200) / 86400} days ago",
        };
    }

    private long NowMs => _time.GetUtcNow().ToUnixTimeMilliseconds();

    private void OnSyncChanged(object? sender, SyncStatus e)
    {
        // A pass raises many changes in a row: post once, and read the newest status when it runs.
        if (Interlocked.Exchange(ref _applyPending, 1) == 1) return;
        _ui.Post(() =>
        {
            Volatile.Write(ref _applyPending, 0);
            Apply(_sync.Status);
        });
    }

    private void Apply(SyncStatus s)
    {
        _status = s;
        var hub = s.Hub;
        IsUnavailable = !s.Available;
        UnavailableReason = s.UnavailableReason ?? "";
        IsSetUp = s.Available && hub is not null;
        IsNotSetUp = s.Available && hub is null;
        ShowHostSection = s.Available && (hub is null || hub.IsThisComputer);
        ShowOptions = s.Available;

        HubName = hub?.Name ?? "";
        HubDescription = hub switch
        {
            null => "",
            { IsThisComputer: true } => "This PC is hosting sync",
            { Kind: HubKind.Pc } => "A computer running MusicApp",
            _ => "A relay server",
        };
        CanUnpair = hub is { IsThisComputer: false };
        IsRunning = s.Running;
        OnPropertyChanged(nameof(CanSyncNow));
        StatusLine = DescribeStatusLine(s);
        Badge = hub is null || s.Running ? "" : Problem(s.LastOutcome) ? "Needs attention" : s.LastSuccessAt is not null ? "Up to date" : "";

        IsHosting = s.Host.Enabled;
    }

    private static bool Problem(SyncOutcome? outcome) => outcome is SyncOutcome.Offline or SyncOutcome.Revoked or SyncOutcome.Failed;

    private string DescribeStatusLine(SyncStatus s)
    {
        if (s.Hub is null) return "";
        if (s.Running) return s.Phase ?? "Syncing…";
        if (s.LastSuccessAt is { } at) return $"Last synced {RelativeTime(at, NowMs)}";
        return Problem(s.LastOutcome) ? "Hasn't synced yet" : "Waiting for the first sync";
    }
}
