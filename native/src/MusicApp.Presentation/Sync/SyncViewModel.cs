using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    private bool _applying;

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
    [NotifyPropertyChangedFor(nameof(CanSyncNow))]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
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
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    public partial bool IsRunning { get; private set; }

    public bool CanSyncNow => IsSetUp && !IsRunning;

    public string SyncNowLabel => IsRunning ? "Syncing…" : "Sync now";

    [ObservableProperty]
    public partial string StatusLine { get; private set; } = "";

    /// <summary>"Up to date", "Needs attention", or empty.</summary>
    [ObservableProperty]
    public partial string Badge { get; private set; } = "";

    /// <summary>How the last pass went wrong (offline, removed from the hub, failed).</summary>
    [ObservableProperty]
    public partial bool HasProblem { get; private set; }

    /// <summary>Removed from the hub or failed (an error); offline is only a warning.</summary>
    [ObservableProperty]
    public partial bool ProblemIsError { get; private set; }

    [ObservableProperty]
    public partial string ProblemTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string ProblemMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasWaitingForAudio { get; private set; }

    [ObservableProperty]
    public partial string WaitingForAudioText { get; private set; } = "";

    /// <summary>This PC's clock is more than <see cref="ClockWarningMs"/> away from the hub's.</summary>
    [ObservableProperty]
    public partial bool ClockLooksWrong { get; private set; }

    [ObservableProperty]
    public partial string ClockText { get; private set; } = "";

    public const long ClockWarningMs = 2 * 60 * 1000;

    [ObservableProperty]
    public partial bool AutoSync { get; set; }

    partial void OnAutoSyncChanged(bool value)
    {
        if (!_applying) _sync.SetAutoSync(value);
    }

    /// <summary>Starts a pass soon; the status line follows it.</summary>
    [RelayCommand(CanExecute = nameof(CanSyncNow))]
    private void SyncNow() => _sync.SyncNow();

    // Pair with a hub

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPair))]
    public partial string PairLink { get; set; } = "";

    partial void OnPairLinkChanged(string value) => PairError = null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPair))]
    public partial bool IsPairing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPairError))]
    public partial string? PairError { get; private set; }

    public bool HasPairError => PairError is not null;

    public bool CanPair => !IsPairing && !string.IsNullOrWhiteSpace(PairLink);

    /// <summary>Pairs with the hub in the pasted link; on success the box empties and the screen switches to the status.</summary>
    public async Task PairAsync()
    {
        if (!CanPair) return;
        var link = PairLink.Trim();
        IsPairing = true;
        PairError = null;
        try
        {
            var result = await Task.Run(() => _sync.PairAsync(link)).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                if (result is PairResult.Failure failure) PairError = failure.Message;
                else PairLink = "";
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => PairError = $"Couldn't pair: {ex.Message}").ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() => IsPairing = false).ConfigureAwait(false);
        }
    }

    // Unpair

    public const string UnpairMessage =
        "Your library stays on this PC: songs, playlists and likes. It just stops syncing, and you can pair again at any time.";

    public string UnpairTitle => $"Unpair from {HubName}?";

    partial void OnHubNameChanged(string value) => OnPropertyChanged(nameof(UnpairTitle));

    /// <summary>Forgets the hub (the page asks first). The library is not touched.</summary>
    public async Task UnpairAsync()
    {
        try
        {
            await Task.Run(() => _sync.UnpairAsync()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => ActionError = $"Couldn't unpair: {ex.Message}").ConfigureAwait(false);
        }
    }

    /// <summary>An action that failed (unpair, hosting), shown until dismissed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string? ActionError { get; private set; }

    public bool HasActionError => ActionError is not null;

    public void DismissActionError() => ActionError = null;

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

        var problem = DescribeProblem(s);
        HasProblem = problem is not null;
        ProblemIsError = problem?.IsError ?? false;
        ProblemTitle = problem?.Title ?? "";
        ProblemMessage = problem?.Message ?? "";

        var waiting = hub is null ? 0 : s.WaitingForAudio;
        HasWaitingForAudio = waiting > 0;
        WaitingForAudioText = waiting switch
        {
            <= 0 => "",
            1 => $"1 song is waiting to download. It comes over once {hub!.Name} is reachable.",
            _ => $"{waiting} songs are waiting to download. They come over once {hub!.Name} is reachable.",
        };

        var skew = hub is null ? null : s.ClockSkewMs;
        ClockLooksWrong = skew is { } ms && Math.Abs(ms) > ClockWarningMs;
        ClockText = ClockLooksWrong
            ? $"It is about {Math.Abs(skew!.Value) / 60_000} min {(skew > 0 ? "ahead of" : "behind")} {hub!.Name}. " +
              "The latest edit wins, so edits made here can lose to older ones until Windows sets the time automatically."
            : "";

        _applying = true;
        try
        {
            AutoSync = s.AutoSync;
            IsHosting = s.Host.Enabled;
        }
        finally
        {
            _applying = false;
        }
    }

    private sealed record ProblemText(string Title, string Message, bool IsError);

    private static ProblemText? DescribeProblem(SyncStatus s) => s.Hub is not { } hub ? null : s.LastOutcome switch
    {
        SyncOutcome.Offline offline => new ProblemText("Offline",
            s.AutoSync ? $"{offline.Message.TrimEnd('.')}. It will keep trying on its own." : offline.Message, false),
        SyncOutcome.Revoked => new ProblemText("This PC was removed",
            $"{hub.Name} no longer recognises this PC. Unpair, then pair again with a new code.", true),
        SyncOutcome.Failed failed => new ProblemText("Sync failed", failed.Message, true),
        _ => null,
    };

    private static bool Problem(SyncOutcome? outcome) => outcome is SyncOutcome.Offline or SyncOutcome.Revoked or SyncOutcome.Failed;

    private string DescribeStatusLine(SyncStatus s)
    {
        if (s.Hub is null) return "";
        if (s.Running) return s.Phase ?? "Syncing…";
        if (s.LastSuccessAt is { } at) return $"Last synced {RelativeTime(at, NowMs)}";
        return Problem(s.LastOutcome) ? "Hasn't synced yet" : "Waiting for the first sync";
    }
}
