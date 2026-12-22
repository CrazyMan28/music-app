using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Presentation.Sync;

/// <summary>A device paired with this PC's hub, in the host section's list.</summary>
public sealed record SyncDeviceItem(string Id, string Name, string Detail, bool CanRevoke, bool IsPhone)
{
    /// <summary>The Revoke button's accessible name.</summary>
    public string RevokeName => $"Revoke {Name}";

    internal static SyncDeviceItem From(PairedDevice d) => new(
        d.Id,
        d.Name,
        d.IsThisComputer ? "This PC" : $"Paired · {d.Platform}",
        !d.IsThisComputer,
        string.Equals(d.Platform, "android", StringComparison.OrdinalIgnoreCase) || string.Equals(d.Platform, "ios", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The "Phone sync" screen (SyncScreen.kt and the old PC app's SyncHostSection.kt): either set up, with the hub's
/// name, how sync is doing, "Sync now", auto-sync and unpair; or not set up, with the two ways in (host sync on this
/// PC and show a pairing code, or paste a pairing link from a hub). Status changes arrive on a background thread;
/// they are coalesced and applied on the UI thread through the dispatcher.
/// </summary>
public sealed partial class SyncViewModel : ObservableObject
{
    /// <summary>How often <see cref="TickAsync"/> re-reads the hub's devices and pairing code.</summary>
    public static readonly TimeSpan HostRefreshInterval = TimeSpan.FromSeconds(2);

    /// <summary>A clock further than this from the hub's gets a warning (as in the old app).</summary>
    public const long ClockWarningMs = 2 * 60 * 1000;

    private readonly ISyncService _sync;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly Lock _chainLock = new();
    private SyncStatus _status;
    private Task _chain = Task.CompletedTask;
    private int _applyPending;
    private bool _applying;
    private int _refreshing;
    private int _hostingRequests;
    /// <summary>When the last host refresh started, on the steady clock (setting the PC's clock back must not stall it).</summary>
    private long? _lastRefresh;

    public SyncViewModel(ISyncService sync, IUiDispatcher ui, TimeProvider? time = null)
    {
        _sync = sync;
        _ui = ui;
        _time = time ?? TimeProvider.System;
        // Subscribe first: a change raised while the first status is read must not be lost.
        _sync.Changed += OnSyncChanged;
        _status = sync.Status;
        Apply(_status);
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
    [NotifyPropertyChangedFor(nameof(CanPair), nameof(CanToggleHosting))]
    public partial bool IsPairing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPairError))]
    public partial string? PairError { get; private set; }

    public bool HasPairError => PairError is not null;

    /// <summary>A PC is a host or a client of someone else's hub, never both: no pairing while hosting is on or starting.</summary>
    public bool CanPair => !IsPairing && !IsHosting && !IsHostBusy && !string.IsNullOrWhiteSpace(PairLink);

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

    // Host sync on this PC

    /// <summary>The "Host sync on this PC" switch.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPair))]
    public partial bool IsHosting { get; set; }

    partial void OnIsHostingChanged(bool value)
    {
        if (_applying) return;
        // Until the hub has taken every request, status changes must not put the switch back where it was.
        _hostingRequests++;
        _ = RunAsync(async () =>
        {
            try
            {
                await _sync.SetHostingAsync(value).ConfigureAwait(false);
            }
            finally
            {
                await _ui.InvokeAsync(() =>
                {
                    if (--_hostingRequests == 0) Apply(_sync.Status);
                }).ConfigureAwait(false);
            }
        }, value ? "Couldn't start hosting" : "Couldn't stop hosting");
    }

    /// <summary>Starting or stopping.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleHosting), nameof(CanPair))]
    public partial bool IsHostBusy { get; private set; }

    /// <summary>Not while starting or stopping, nor while a pasted link is pairing.</summary>
    public bool CanToggleHosting => !IsHostBusy && !IsPairing;

    [ObservableProperty]
    public partial bool IsHostRunning { get; private set; }

    /// <summary>Where other devices reach this PC, one <c>host:port</c> a line.</summary>
    [ObservableProperty]
    public partial string HostAddressesText { get; private set; } = "";

    [ObservableProperty]
    public partial string HostPortText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHostError))]
    public partial string? HostError { get; private set; }

    public bool HasHostError => HostError is not null;

    [ObservableProperty]
    public partial bool HasJustPaired { get; private set; }

    [ObservableProperty]
    public partial string JustPairedText { get; private set; } = "";

    /// <summary>A pairing code is on screen.</summary>
    [ObservableProperty]
    public partial bool HasOffer { get; private set; }

    /// <summary>The code's QR modules (no quiet zone); drawn black on white by the page.</summary>
    [ObservableProperty]
    public partial QrMatrix? PairingQr { get; private set; }

    /// <summary>The link a paste-only device needs (a secret until it is used).</summary>
    [ObservableProperty]
    public partial string PairingLinkText { get; private set; } = "";

    [ObservableProperty]
    public partial string OfferExpiresText { get; private set; } = "";

    public ObservableCollection<SyncDeviceItem> Devices { get; } = [];

    [ObservableProperty]
    public partial bool HasDevices { get; private set; }

    public Task ShowPairingCodeAsync() => RunAsync(_sync.ShowPairingCodeAsync, "Couldn't show a pairing code");

    public Task HidePairingCodeAsync() => RunAsync(_sync.HidePairingCodeAsync, "Couldn't hide the pairing code");

    /// <summary>Removes a paired device from this PC's hub (never this PC itself).</summary>
    public Task RevokeAsync(SyncDeviceItem device) =>
        device.CanRevoke ? RunAsync(() => _sync.RevokeDeviceAsync(device.Id), $"Couldn't remove {device.Name}") : Task.CompletedTask;

    /// <summary>
    /// The page calls this every second while it is visible: re-reads what changes with the clock ("5 min ago",
    /// the code's countdown) and, every <see cref="HostRefreshInterval"/> while hosting runs, the hub's devices and
    /// pairing code (a code being used or expiring). A refresh still running is not started again.
    /// </summary>
    public async Task TickAsync()
    {
        StatusLine = DescribeStatusLine(_status);
        OfferExpiresText = DescribeExpiry(_status.Host.Offer);
        if (!_status.Host.Running) return;
        if (_lastRefresh is { } last && _time.GetElapsedTime(last) < HostRefreshInterval) return;
        if (Interlocked.Exchange(ref _refreshing, 1) == 1) return;
        _lastRefresh = _time.GetTimestamp();
        try
        {
            await Task.Run(_sync.RefreshHostAsync).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The next tick tries again; the host reports lasting trouble in its own error.
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    /// <summary>The last host action asked for; they run one after another, off the UI thread, in the order asked.</summary>
    internal Task PendingHostAction
    {
        get { lock (_chainLock) return _chain; }
    }

    private Task RunAsync(Func<Task> action, string failure)
    {
        lock (_chainLock)
        {
            // Switching on then off quickly must reach the hub as on, then off.
            _chain = _chain.ContinueWith(_ => RunOneAsync(action, failure), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return _chain;
        }
    }

    private async Task RunOneAsync(Func<Task> action, string failure)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() =>
            {
                ActionError = $"{failure}: {ex.Message}";
                // Put the switches back where the service really is.
                Apply(_sync.Status);
            }).ConfigureAwait(false);
        }
    }

    private string DescribeExpiry(PairingOffer? offer)
    {
        if (offer is null) return "";
        var remaining = Math.Max(0, (offer.ExpiresAt - NowMs) / 1000);
        return $"Expires in {remaining / 60}:{remaining % 60:00}";
    }

    private void ApplyHost(HostState h)
    {
        IsHostBusy = h.Busy;
        IsHostRunning = h.Running;
        HostAddressesText = h.Addresses.Count > 0 ? string.Join("\n", h.Addresses) : "No network found - connect to Wi-Fi or Tailscale";
        HostPortText = h.Port is { } port ? $"Port {port}" : "";
        HostError = string.IsNullOrWhiteSpace(h.Error) ? null : h.Error;
        HasJustPaired = !string.IsNullOrWhiteSpace(h.JustPaired);
        JustPairedText = HasJustPaired ? $"{h.JustPaired} is now paired and will start syncing." : "";

        HasOffer = h.Offer is not null;
        PairingQr = h.Offer?.Qr;
        PairingLinkText = h.Offer?.Link ?? "";
        OfferExpiresText = DescribeExpiry(h.Offer);

        var devices = h.Devices.Select(SyncDeviceItem.From).ToList();
        if (!devices.SequenceEqual(Devices))
        {
            Devices.Clear();
            foreach (var d in devices) Devices.Add(d);
        }
        HasDevices = Devices.Count > 0;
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

        ApplyHost(s.Host);

        _applying = true;
        try
        {
            AutoSync = s.AutoSync;
            if (_hostingRequests == 0) IsHosting = s.Host.Enabled;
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
