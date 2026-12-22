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
}
