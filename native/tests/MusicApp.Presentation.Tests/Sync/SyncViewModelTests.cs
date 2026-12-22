using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Presentation.Sync;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests.Sync;

public class SyncViewModelTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeSync _sync = new();
    private readonly QueueDispatcher _ui = new();
    private readonly FakeTimeProvider _time = new(Start);

    private SyncViewModel Create() => new(_sync, _ui, _time);

    private long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();

    [Fact]
    public void Read_only_library_shows_why_sync_is_unavailable_and_nothing_else()
    {
        _sync.SetQuietly(new SyncStatus { Available = false, UnavailableReason = "Sync is off while the library can't be changed." });
        var vm = Create();

        Assert.True(vm.IsUnavailable);
        Assert.Equal("Sync is off while the library can't be changed.", vm.UnavailableReason);
        Assert.False(vm.IsSetUp);
        Assert.False(vm.IsNotSetUp);
        Assert.False(vm.ShowHostSection);
        Assert.False(vm.ShowOptions);
    }

    [Fact]
    public void Not_set_up_offers_hosting_and_pairing_with_a_hub()
    {
        var vm = Create();

        Assert.False(vm.IsUnavailable);
        Assert.True(vm.IsNotSetUp);
        Assert.False(vm.IsSetUp);
        Assert.True(vm.ShowHostSection);
        Assert.True(vm.ShowOptions);
        Assert.False(vm.IsHosting);
    }

    [Fact]
    public void Set_up_with_another_hub_shows_its_name_and_kind_and_hides_hosting()
    {
        _sync.SetQuietly(new SyncStatus { Hub = FakeSync.Hub("Relay box", HubKind.Relay) });
        var vm = Create();

        Assert.True(vm.IsSetUp);
        Assert.False(vm.IsNotSetUp);
        Assert.Equal("Relay box", vm.HubName);
        Assert.Equal("A relay server", vm.HubDescription);
        Assert.False(vm.ShowHostSection);
        Assert.True(vm.CanUnpair);

        _sync.SetQuietly(new SyncStatus { Hub = FakeSync.Hub("Den PC", HubKind.Pc) });
        vm = Create();
        Assert.Equal("A computer running MusicApp", vm.HubDescription);
    }

    [Fact]
    public void Hosting_here_shows_the_status_and_the_host_section_and_is_switched_off_there_not_unpaired()
    {
        _sync.SetQuietly(new SyncStatus { Hub = FakeSync.Hub("This PC", HubKind.Pc, here: true), Host = new HostState { Enabled = true, Running = true } });
        var vm = Create();

        Assert.True(vm.IsSetUp);
        Assert.Equal("This PC is hosting sync", vm.HubDescription);
        Assert.True(vm.ShowHostSection);
        Assert.True(vm.IsHosting);
        Assert.False(vm.CanUnpair);
    }

    [Fact]
    public void Status_line_says_what_a_pass_is_doing_or_when_it_last_worked()
    {
        var hub = FakeSync.Hub();
        _sync.SetQuietly(new SyncStatus { Hub = hub });
        var vm = Create();
        Assert.Equal("Waiting for the first sync", vm.StatusLine);

        _sync.Status = new SyncStatus { Hub = hub, Running = true, Phase = "Receiving changes" };
        _ui.RunAll();
        Assert.Equal("Receiving changes", vm.StatusLine);
        Assert.True(vm.IsRunning);
        Assert.False(vm.CanSyncNow);
        Assert.Equal("Syncing…", vm.SyncNowLabel);

        _sync.Status = new SyncStatus { Hub = hub, Running = true };
        _ui.RunAll();
        Assert.Equal("Syncing…", vm.StatusLine);

        _sync.Status = new SyncStatus { Hub = hub, LastSuccessAt = Now - 5 * 60_000, LastOutcome = new SyncOutcome.Success(new SyncSummary()) };
        _ui.RunAll();
        Assert.Equal("Last synced 5 min ago", vm.StatusLine);
        Assert.True(vm.CanSyncNow);
        Assert.Equal("Sync now", vm.SyncNowLabel);
        Assert.Equal("Up to date", vm.Badge);

        _sync.Status = new SyncStatus { Hub = hub, LastOutcome = new SyncOutcome.Failed("Disk full") };
        _ui.RunAll();
        Assert.Equal("Hasn't synced yet", vm.StatusLine);
        Assert.Equal("Needs attention", vm.Badge);
    }

    [Fact]
    public void The_last_synced_time_keeps_moving_on_each_tick()
    {
        _sync.SetQuietly(new SyncStatus { Hub = FakeSync.Hub(), LastSuccessAt = Now });
        var vm = Create();
        Assert.Equal("Last synced just now", vm.StatusLine);

        _time.Advance(TimeSpan.FromHours(2));
        _ = vm.TickAsync();
        Assert.Equal("Last synced 2 h ago", vm.StatusLine);
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(44, "just now")]
    [InlineData(45, "1 min ago")]
    [InlineData(89, "1 min ago")]
    [InlineData(5 * 60, "5 min ago")]
    [InlineData(89 * 60, "89 min ago")]
    [InlineData(2 * 3600, "2 h ago")]
    [InlineData(35 * 3600, "35 h ago")]
    [InlineData(48 * 3600, "2 days ago")]
    [InlineData(30 * 86_400, "30 days ago")]
    [InlineData(-600, "just now")]
    public void Relative_time_reads_like_the_old_app(long secondsAgo, string expected)
    {
        const long now = 1_000_000_000_000L;
        Assert.Equal(expected, SyncViewModel.RelativeTime(now - secondsAgo * 1000, now));
    }

    [Fact]
    public void Changes_from_the_engine_reach_the_page_only_through_the_dispatcher()
    {
        var vm = Create();
        _sync.Status = new SyncStatus { Hub = FakeSync.Hub("Den PC") };
        Assert.False(vm.IsSetUp);
        _ui.RunAll();
        Assert.True(vm.IsSetUp);
        Assert.Equal("Den PC", vm.HubName);
    }

    [Fact]
    public void A_burst_of_changes_is_applied_once_with_the_latest_status()
    {
        var vm = Create();
        var changes = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SyncViewModel.HubName)) changes++; };
        _sync.Status = new SyncStatus { Hub = FakeSync.Hub("A") };
        _sync.Status = new SyncStatus { Hub = FakeSync.Hub("B") };
        _sync.Status = new SyncStatus { Hub = FakeSync.Hub("C") };
        _ui.RunAll();
        Assert.Equal("C", vm.HubName);
        Assert.Equal(1, changes);
    }
    [Fact]
    public void Offline_says_it_keeps_trying_when_auto_sync_is_on()
    {
        var hub = FakeSync.Hub("Den PC");
        _sync.SetQuietly(new SyncStatus { Hub = hub, AutoSync = true, LastOutcome = new SyncOutcome.Offline("Can't reach Den PC right now") });
        var vm = Create();
        Assert.True(vm.HasProblem);
        Assert.False(vm.ProblemIsError);
        Assert.Equal("Offline", vm.ProblemTitle);
        Assert.Equal("Can't reach Den PC right now. It will keep trying on its own.", vm.ProblemMessage);

        _sync.Status = new SyncStatus { Hub = hub, AutoSync = false, LastOutcome = new SyncOutcome.Offline("Can't reach Den PC right now") };
        _ui.RunAll();
        Assert.Equal("Can't reach Den PC right now", vm.ProblemMessage);
    }

    [Fact]
    public void Revoked_and_failed_are_errors_that_say_what_to_do()
    {
        var hub = FakeSync.Hub("Den PC");
        _sync.SetQuietly(new SyncStatus { Hub = hub, LastOutcome = new SyncOutcome.Revoked() });
        var vm = Create();
        Assert.True(vm.HasProblem);
        Assert.True(vm.ProblemIsError);
        Assert.Equal("This PC was removed", vm.ProblemTitle);
        Assert.Equal("Den PC no longer recognises this PC. Unpair, then pair again with a new code.", vm.ProblemMessage);

        _sync.Status = new SyncStatus { Hub = hub, LastOutcome = new SyncOutcome.Failed("The hub sent something unexpected.") };
        _ui.RunAll();
        Assert.True(vm.ProblemIsError);
        Assert.Equal("Sync failed", vm.ProblemTitle);
        Assert.Equal("The hub sent something unexpected.", vm.ProblemMessage);

        _sync.Status = new SyncStatus { Hub = hub, LastOutcome = new SyncOutcome.Success(new SyncSummary()), LastSuccessAt = Now };
        _ui.RunAll();
        Assert.False(vm.HasProblem);
    }

    [Fact]
    public void Songs_waiting_for_audio_and_a_wrong_clock_are_pointed_out()
    {
        var hub = FakeSync.Hub("Den PC");
        _sync.SetQuietly(new SyncStatus { Hub = hub, WaitingForAudio = 1 });
        var vm = Create();
        Assert.True(vm.HasWaitingForAudio);
        Assert.Equal("1 song is waiting to download. It comes over once Den PC is reachable.", vm.WaitingForAudioText);
        Assert.False(vm.ClockLooksWrong);

        _sync.Status = new SyncStatus { Hub = hub, WaitingForAudio = 3, ClockSkewMs = 5 * 60_000 };
        _ui.RunAll();
        Assert.Equal("3 songs are waiting to download. They come over once Den PC is reachable.", vm.WaitingForAudioText);
        Assert.True(vm.ClockLooksWrong);
        Assert.Equal("It is about 5 min ahead of Den PC. The latest edit wins, so edits made here can lose to older ones until Windows sets the time automatically.", vm.ClockText);

        _sync.Status = new SyncStatus { Hub = hub, ClockSkewMs = -90_000 };
        _ui.RunAll();
        Assert.False(vm.HasWaitingForAudio);
        Assert.False(vm.ClockLooksWrong);

        _sync.Status = new SyncStatus { Hub = hub, ClockSkewMs = -3 * 60_000 };
        _ui.RunAll();
        Assert.StartsWith("It is about 3 min behind Den PC.", vm.ClockText);
    }

    [Fact]
    public void Sync_now_starts_a_pass_unless_one_is_running()
    {
        _sync.SetQuietly(new SyncStatus { Hub = FakeSync.Hub() });
        var vm = Create();
        Assert.True(vm.SyncNowCommand.CanExecute(null));
        vm.SyncNowCommand.Execute(null);
        Assert.Equal(["SyncNow"], _sync.Calls);

        _sync.Status = new SyncStatus { Hub = FakeSync.Hub(), Running = true };
        _ui.RunAll();
        Assert.False(vm.SyncNowCommand.CanExecute(null));
    }

    [Fact]
    public void Auto_sync_follows_the_service_and_the_switch_sets_it()
    {
        _sync.SetQuietly(new SyncStatus { AutoSync = true });
        var vm = Create();
        Assert.True(vm.AutoSync);

        vm.AutoSync = false;
        Assert.Equal(["SetAutoSync(False)"], _sync.Calls);

        // The service's own change coming back is not sent again.
        _sync.Status = new SyncStatus { AutoSync = true };
        _ui.RunAll();
        Assert.True(vm.AutoSync);
        Assert.Single(_sync.Calls);
    }

    [Fact]
    public async Task Pairing_sends_the_pasted_link_and_shows_why_it_failed()
    {
        _sync.Pair = _ => Task.FromResult<PairResult>(new PairResult.Failure(SyncService.BadLink));
        var vm = Create();
        Assert.False(vm.CanPair);
        vm.PairLink = "  musicapp://pair?x  ";
        Assert.True(vm.CanPair);

        await vm.PairAsync().DrainingUi(_ui);

        Assert.Equal(["Pair(musicapp://pair?x)"], _sync.Calls);
        Assert.Equal(SyncService.BadLink, vm.PairError);
        Assert.True(vm.HasPairError);
        Assert.False(vm.IsPairing);
        Assert.Equal("  musicapp://pair?x  ", vm.PairLink);

        vm.PairLink = "musicapp://pair?y";
        Assert.False(vm.HasPairError);
    }

    [Fact]
    public async Task Pairing_that_works_clears_the_box_and_a_second_press_while_pairing_does_nothing()
    {
        var pending = new TaskCompletionSource<PairResult>();
        _sync.Pair = _ => pending.Task;
        var vm = Create();
        vm.PairLink = "musicapp://pair?x";

        var first = vm.PairAsync();
        await _ui.Until(() => vm.IsPairing);
        Assert.False(vm.CanPair);
        await vm.PairAsync().DrainingUi(_ui);
        pending.SetResult(new PairResult.Success(FakeSync.Connection()));
        await first.DrainingUi(_ui);

        Assert.Single(_sync.Calls);
        Assert.Equal("", vm.PairLink);
        Assert.False(vm.HasPairError);
        Assert.False(vm.IsPairing);
    }

    [Fact]
    public async Task Pairing_that_throws_shows_the_error()
    {
        _sync.Pair = _ => throw new InvalidOperationException("boom");
        var vm = Create();
        vm.PairLink = "musicapp://pair?x";
        await vm.PairAsync().DrainingUi(_ui);
        Assert.Equal("Couldn't pair: boom", vm.PairError);
        Assert.False(vm.IsPairing);
    }

    [Fact]
    public async Task Unpair_asks_with_the_hub_name_and_keeps_the_library()
    {
        _sync.SetQuietly(new SyncStatus { Hub = FakeSync.Hub("Den PC") });
        var vm = Create();
        Assert.Equal("Unpair from Den PC?", vm.UnpairTitle);
        Assert.StartsWith("Your library stays on this PC", SyncViewModel.UnpairMessage);

        await vm.UnpairAsync().DrainingUi(_ui);
        Assert.Equal(["Unpair"], _sync.Calls);
    }
    private static PairingOffer Offer(long expiresAt) =>
        new("musicapp://pair?v=1&t=secret", QrCode.Encode("musicapp://pair?v=1&t=secret"), expiresAt, "secret");

    [Fact]
    public async Task The_hosting_switch_turns_hosting_on_and_off_in_order_and_is_locked_while_it_starts()
    {
        var vm = Create();
        Assert.True(vm.CanToggleHosting);

        vm.IsHosting = true;
        await vm.PendingHostAction.DrainingUi(_ui);
        Assert.Equal(["SetHosting(True)"], _sync.Calls);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Busy = true } };
        _ui.RunAll();
        Assert.False(vm.CanToggleHosting);
        Assert.True(vm.IsHostBusy);
        Assert.Single(_sync.Calls);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = false } };
        _ui.RunAll();
        Assert.False(vm.IsHosting);
        Assert.True(vm.CanToggleHosting);
        Assert.Single(_sync.Calls);

        vm.IsHosting = true;
        vm.IsHosting = false;
        await vm.PendingHostAction.DrainingUi(_ui);
        Assert.Equal(["SetHosting(True)", "SetHosting(True)", "SetHosting(False)"], _sync.Calls);
    }

    [Fact]
    public async Task The_switch_does_not_jump_back_while_the_change_waits_its_turn()
    {
        var gate = new TaskCompletionSource();
        _sync.Hosting = _ => gate.Task;
        var vm = Create();

        vm.IsHosting = true;
        // Something else changes before the hub has taken the request (a refresh, a sync pass).
        _sync.Status = new SyncStatus { Host = new HostState { Enabled = false } };
        _ui.RunAll();
        Assert.True(vm.IsHosting);

        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true } });
        gate.SetResult();
        await vm.PendingHostAction.DrainingUi(_ui);
        Assert.True(vm.IsHosting);
        Assert.True(vm.IsHostRunning);
    }

    [Fact]
    public void Running_host_shows_where_it_can_be_reached_and_its_error()
    {
        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true, Port = 8443, Addresses = ["192.168.1.20:8443", "den.tail1234.ts.net:8443"] } });
        var vm = Create();
        Assert.True(vm.IsHostRunning);
        Assert.Equal("192.168.1.20:8443\nden.tail1234.ts.net:8443", vm.HostAddressesText);
        Assert.Equal("Port 8443", vm.HostPortText);
        Assert.False(vm.HasHostError);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Running = true, Port = 8443 } };
        _ui.RunAll();
        Assert.Equal("No network found - connect to Wi-Fi or Tailscale", vm.HostAddressesText);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Error = "Port 8443 is in use." } };
        _ui.RunAll();
        Assert.False(vm.IsHostRunning);
        Assert.True(vm.HasHostError);
        Assert.Equal("Port 8443 is in use.", vm.HostError);
    }

    [Fact]
    public async Task A_pairing_code_shows_its_QR_link_and_countdown_and_can_be_hidden()
    {
        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true } });
        var vm = Create();
        Assert.False(vm.HasOffer);
        Assert.Null(vm.PairingQr);

        await vm.ShowPairingCodeAsync().DrainingUi(_ui);
        Assert.Equal(["ShowPairingCode"], _sync.Calls);

        var offer = Offer(Now + 10 * 60_000 - 1_000);
        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Running = true, Offer = offer } };
        _ui.RunAll();
        Assert.True(vm.HasOffer);
        Assert.Same(offer.Qr, vm.PairingQr);
        Assert.Equal("musicapp://pair?v=1&t=secret", vm.PairingLinkText);
        Assert.Equal("Expires in 9:59", vm.OfferExpiresText);

        _time.Advance(TimeSpan.FromSeconds(9 * 60 + 50));
        _ = vm.TickAsync();
        Assert.Equal("Expires in 0:09", vm.OfferExpiresText);
        _time.Advance(TimeSpan.FromMinutes(1));
        _ = vm.TickAsync();
        Assert.Equal("Expires in 0:00", vm.OfferExpiresText);

        await vm.HidePairingCodeAsync().DrainingUi(_ui);
        Assert.Equal("HidePairingCode", _sync.Calls[^1]);
        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Running = true } };
        _ui.RunAll();
        Assert.False(vm.HasOffer);
        Assert.Equal("", vm.PairingLinkText);
    }

    [Fact]
    public void A_device_that_just_paired_is_announced()
    {
        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true, JustPaired = "Pixel 8" } });
        var vm = Create();
        Assert.True(vm.HasJustPaired);
        Assert.Equal("Pixel 8 is now paired and will start syncing.", vm.JustPairedText);
    }

    [Fact]
    public async Task Paired_devices_are_listed_and_others_can_be_revoked()
    {
        PairedDevice[] devices =
        [
            new("me", "Den PC", "windows", 0, IsThisComputer: true),
            new("p1", "Pixel 8", "android", 0, IsThisComputer: false),
        ];
        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true, Devices = devices } });
        var vm = Create();

        Assert.True(vm.HasDevices);
        Assert.Equal(["Den PC", "Pixel 8"], vm.Devices.Select(d => d.Name));
        Assert.Equal(["This PC", "Paired · android"], vm.Devices.Select(d => d.Detail));
        Assert.Equal([false, true], vm.Devices.Select(d => d.CanRevoke));
        Assert.Equal([false, true], vm.Devices.Select(d => d.IsPhone));
        Assert.Equal("Revoke Pixel 8", vm.Devices[1].RevokeName);

        await vm.RevokeAsync(vm.Devices[1]).DrainingUi(_ui);
        await vm.RevokeAsync(vm.Devices[0]).DrainingUi(_ui);
        Assert.Equal(["Revoke(p1)"], _sync.Calls);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Running = true, Devices = [devices[0]] } };
        _ui.RunAll();
        Assert.Equal(["Den PC"], vm.Devices.Select(d => d.Name));
    }

    [Fact]
    public async Task The_host_is_refreshed_on_ticks_every_two_seconds_only_while_it_runs()
    {
        var vm = Create();
        await vm.TickAsync();
        Assert.Empty(_sync.Calls);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Running = true } };
        _ui.RunAll();
        await vm.TickAsync();
        Assert.Equal(["RefreshHost"], _sync.Calls);

        _time.Advance(TimeSpan.FromSeconds(1));
        await vm.TickAsync();
        Assert.Single(_sync.Calls);

        _time.Advance(TimeSpan.FromSeconds(1));
        await vm.TickAsync();
        Assert.Equal(2, _sync.Calls.Count);
    }

    [Fact]
    public async Task Setting_the_clock_back_does_not_stop_the_host_refresh()
    {
        var clock = new SteppingClock(Start);
        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true } });
        var vm = new SyncViewModel(_sync, _ui, clock);
        await vm.TickAsync();

        clock.Wall -= TimeSpan.FromHours(3);
        clock.Elapsed += TimeSpan.FromSeconds(2);
        await vm.TickAsync();
        Assert.Equal(["RefreshHost", "RefreshHost"], _sync.Calls);
    }

    /// <summary>A wall clock the user can set back, and a steady clock that only moves forward.</summary>
    private sealed class SteppingClock(DateTimeOffset wall) : TimeProvider
    {
        public DateTimeOffset Wall { get; set; } = wall;
        public TimeSpan Elapsed { get; set; }
        public override DateTimeOffset GetUtcNow() => Wall;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    [Fact]
    public async Task A_slow_refresh_is_not_started_twice_and_a_failing_one_is_ignored()
    {
        var slow = new TaskCompletionSource();
        _sync.Refresh = () => slow.Task;
        _sync.SetQuietly(new SyncStatus { Host = new HostState { Enabled = true, Running = true } });
        var vm = Create();

        var first = vm.TickAsync();
        Assert.True(SpinWait.SpinUntil(() => _sync.Calls.Count == 1, 5000));
        _time.Advance(TimeSpan.FromSeconds(5));
        await vm.TickAsync();
        Assert.Single(_sync.Calls);
        slow.SetException(new IOException("hub gone"));
        await first;

        _sync.Refresh = () => Task.CompletedTask;
        _time.Advance(TimeSpan.FromSeconds(5));
        await vm.TickAsync();
        Assert.Equal(2, _sync.Calls.Count);
    }

    [Fact]
    public async Task Host_actions_that_throw_are_shown_and_can_be_dismissed()
    {
        var vm = new SyncViewModel(new ThrowingHostSync(), _ui, _time);
        await vm.ShowPairingCodeAsync().DrainingUi(_ui);
        Assert.True(vm.HasActionError);
        Assert.Equal("Couldn't show a pairing code: no hub", vm.ActionError);
        vm.DismissActionError();
        Assert.False(vm.HasActionError);
    }

    [Fact]
    public async Task Hosting_that_fails_to_start_puts_the_switch_back()
    {
        var vm = new SyncViewModel(new ThrowingHostSync(enabled: false), _ui, _time);
        Assert.False(vm.IsHosting);
        vm.IsHosting = true;
        await vm.PendingHostAction.DrainingUi(_ui);
        Assert.Equal("Couldn't start hosting: no hub", vm.ActionError);
        Assert.False(vm.IsHosting);
    }

    [Fact]
    public async Task Pairing_and_hosting_exclude_each_other()
    {
        var pending = new TaskCompletionSource<PairResult>();
        _sync.Pair = _ => pending.Task;
        var vm = Create();
        vm.PairLink = "musicapp://pair?x";

        var pairing = vm.PairAsync();
        await _ui.Until(() => vm.IsPairing);
        Assert.False(vm.CanToggleHosting);
        pending.SetResult(new PairResult.Failure("no"));
        await pairing.DrainingUi(_ui);
        Assert.True(vm.CanToggleHosting);

        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Busy = true } };
        _ui.RunAll();
        Assert.False(vm.CanPair);
        _sync.Status = new SyncStatus { Host = new HostState { Enabled = true, Error = "Port in use" } };
        _ui.RunAll();
        Assert.False(vm.CanPair);
        _sync.Status = new SyncStatus();
        _ui.RunAll();
        Assert.True(vm.CanPair);
    }

    [Fact]
    public void A_change_while_the_screen_is_built_is_not_lost()
    {
        var sync = new ChangesWhileReadSync();
        var vm = new SyncViewModel(sync, _ui, _time);
        _ui.RunAll();
        Assert.True(vm.IsHostRunning);
        Assert.False(vm.IsHostBusy);
    }

    /// <summary>The host finishes starting just as the view model first reads the status.</summary>
    private sealed class ChangesWhileReadSync : ISyncService
    {
        private SyncStatus _status = new() { Host = new HostState { Enabled = true, Busy = true } };
        private bool _read;

        public event EventHandler<SyncStatus>? Changed;

        public SyncStatus Status
        {
            get
            {
                var now = _status;
                if (!_read)
                {
                    _read = true;
                    _status = new SyncStatus { Host = new HostState { Enabled = true, Running = true } };
                    Changed?.Invoke(this, _status);
                }
                return now;
            }
        }

        public Task<PairResult> PairAsync(string linkText, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UnpairAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void SyncNow() { }
        public Task<SyncOutcome> SyncNowAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public void SetAutoSync(bool enabled) { }
        public Task SetHostingAsync(bool enabled) => Task.CompletedTask;
        public Task ShowPairingCodeAsync() => Task.CompletedTask;
        public Task HidePairingCodeAsync() => Task.CompletedTask;
        public Task RevokeDeviceAsync(string deviceId) => Task.CompletedTask;
        public Task RefreshHostAsync() => Task.CompletedTask;
        public Task WhenStartedAsync() => Task.CompletedTask;
    }

    private sealed class ThrowingHostSync(bool enabled = true) : ISyncService
    {
        public SyncStatus Status { get; } = new() { Host = new HostState { Enabled = enabled, Running = enabled } };
        public event EventHandler<SyncStatus>? Changed { add { } remove { } }
        public Task<PairResult> PairAsync(string linkText, CancellationToken ct = default) => throw new NotSupportedException();
        public Task UnpairAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public void SyncNow() { }
        public Task<SyncOutcome> SyncNowAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public void SetAutoSync(bool enabled) { }
        public Task SetHostingAsync(bool enabled) => throw new IOException("no hub");
        public Task ShowPairingCodeAsync() => throw new IOException("no hub");
        public Task HidePairingCodeAsync() => throw new IOException("no hub");
        public Task RevokeDeviceAsync(string deviceId) => throw new IOException("no hub");
        public Task RefreshHostAsync() => throw new IOException("no hub");
        public Task WhenStartedAsync() => Task.CompletedTask;
    }
}
