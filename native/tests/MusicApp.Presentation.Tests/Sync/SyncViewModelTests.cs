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
}
