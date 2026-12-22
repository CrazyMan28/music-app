using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class SyncUiModelTests
{
    private const long Now = 1_800_000_000_000;
    private static readonly SyncHubInfo Desk = new("Desk PC", HubKind.Pc, IsThisComputer: false);

    [Theory]
    [InlineData(10, "just now")]
    [InlineData(44, "just now")]
    [InlineData(60, "1 min ago")]
    [InlineData(5 * 60, "5 min ago")]
    [InlineData(3 * 3600, "3 h ago")]
    [InlineData(2 * 86400, "2 days ago")]
    [InlineData(-30, "just now")]
    public void Relative_times_read_like_the_old_app(long secondsAgo, string expected) =>
        Assert.Equal(expected, SyncUiModel.RelativeTime(Now - secondsAgo * 1000, Now));

    [Fact]
    public void Status_line_shows_the_phase_the_last_sync_or_why_not()
    {
        Assert.Equal("Uploading Night Drive", SyncUiModel.StatusLine(new SyncStatus { Hub = Desk, Running = true, Phase = "Uploading Night Drive" }, Now));
        Assert.Equal("Syncing…", SyncUiModel.StatusLine(new SyncStatus { Hub = Desk, Running = true }, Now));
        Assert.Equal("Last synced 5 min ago", SyncUiModel.StatusLine(new SyncStatus { Hub = Desk, LastSuccessAt = Now - 300_000 }, Now));
        Assert.Equal("Hasn't synced yet", SyncUiModel.StatusLine(new SyncStatus { Hub = Desk, LastOutcome = new SyncOutcome.Offline("Couldn't reach Desk PC") }, Now));
        Assert.Equal("Waiting for the first sync", SyncUiModel.StatusLine(new SyncStatus { Hub = Desk }, Now));
    }

    [Fact]
    public void Hub_description_says_what_it_is()
    {
        Assert.Equal("This computer is hosting sync", SyncUiModel.HubDescription(Desk with { IsThisComputer = true }));
        Assert.Equal("A computer running MusicApp", SyncUiModel.HubDescription(Desk));
        Assert.Equal("A relay server", SyncUiModel.HubDescription(Desk with { Kind = HubKind.Relay }));
    }

    [Fact]
    public void Badge_is_attention_after_a_problem_else_up_to_date_after_a_sync()
    {
        Assert.Equal("Needs attention", SyncUiModel.Badge(new SyncStatus { Hub = Desk, LastSuccessAt = Now, LastOutcome = new SyncOutcome.Failed("x") }));
        Assert.Equal("Up to date", SyncUiModel.Badge(new SyncStatus { Hub = Desk, LastSuccessAt = Now, LastOutcome = new SyncOutcome.Success(new SyncSummary()) }));
        Assert.Null(SyncUiModel.Badge(new SyncStatus { Hub = Desk }));
        Assert.Null(SyncUiModel.Badge(new SyncStatus { Hub = Desk, Running = true, LastSuccessAt = Now }));
    }

    [Fact]
    public void Problems_say_what_happened_and_what_to_do()
    {
        Assert.Equal("Couldn't reach Desk PC. It will keep trying on its own.",
            SyncUiModel.Problem(new SyncStatus { Hub = Desk, AutoSync = true, LastOutcome = new SyncOutcome.Offline("Couldn't reach Desk PC") })!.Text);
        Assert.Equal("Couldn't reach Desk PC",
            SyncUiModel.Problem(new SyncStatus { Hub = Desk, AutoSync = false, LastOutcome = new SyncOutcome.Offline("Couldn't reach Desk PC") })!.Text);
        var revoked = SyncUiModel.Problem(new SyncStatus { Hub = Desk, LastOutcome = new SyncOutcome.Revoked() })!;
        Assert.Equal("This device was removed", revoked.Title);
        Assert.Equal("Desk PC no longer recognises this device. Disconnect, then connect again with a new code.", revoked.Text);
        Assert.Equal("Disk full", SyncUiModel.Problem(new SyncStatus { Hub = Desk, LastOutcome = new SyncOutcome.Failed("Disk full") })!.Text);
        Assert.Null(SyncUiModel.Problem(new SyncStatus { Hub = Desk, LastOutcome = new SyncOutcome.Success(new SyncSummary()) }));
        Assert.Null(SyncUiModel.Problem(new SyncStatus { Hub = Desk, LastOutcome = new SyncOutcome.NotConnected() }));
    }

    [Fact]
    public void Clock_warning_only_past_two_minutes()
    {
        Assert.Null(SyncUiModel.ClockWarning(new SyncStatus { Hub = Desk, ClockSkewMs = 119_000 }));
        Assert.Null(SyncUiModel.ClockWarning(new SyncStatus { Hub = Desk }));
        Assert.Equal("It is about 5 min ahead of Desk PC. The latest edit wins, so edits made here can lose to older ones until the date and time are set automatically.",
            SyncUiModel.ClockWarning(new SyncStatus { Hub = Desk, ClockSkewMs = 5 * 60_000 }));
        Assert.StartsWith("It is about 3 min behind Desk PC.", SyncUiModel.ClockWarning(new SyncStatus { Hub = Desk, ClockSkewMs = -3 * 60_000 }));
    }

    [Fact]
    public void Waiting_audio_counts_songs()
    {
        Assert.Null(SyncUiModel.WaitingForAudio(0));
        Assert.StartsWith("1 song is waiting to download.", SyncUiModel.WaitingForAudio(1));
        Assert.StartsWith("4 songs are waiting to download.", SyncUiModel.WaitingForAudio(4));
    }

    [Fact]
    public void Device_rows_say_what_and_when()
    {
        Assert.Equal("Android · seen 5 min ago", SyncUiModel.DeviceSubtitle(new PairedDevice("d1", "Pixel", "Android", Now - 300_000, false), Now));
        Assert.Equal("This computer", SyncUiModel.DeviceSubtitle(new PairedDevice("d0", "Desk", "Linux", Now, true), Now));
        Assert.Equal("Android · never synced", SyncUiModel.DeviceSubtitle(new PairedDevice("d1", "Pixel", "Android", 0, false), Now));
    }

    [Theory]
    [InlineData("Android", false, "phone-symbolic")]
    [InlineData("iOS", false, "phone-symbolic")]
    [InlineData("linux", false, "computer-symbolic")]
    [InlineData("Windows", false, "computer-symbolic")]
    [InlineData("Android", true, "computer-symbolic")]
    public void Device_icons_tell_phones_from_computers(string platform, bool thisComputer, string icon) =>
        Assert.Equal(icon, SyncUiModel.DeviceIcon(new PairedDevice("d", "x", platform, Now, thisComputer)));

    [Fact]
    public void The_code_is_drawn_as_whole_rectangles_on_a_white_square()
    {
        var qr = QrCode.Encode("musicapp://pair?x=1");
        const int scale = 4, quiet = 4;
        var (side, runs) = SyncUiModel.QrRuns(qr, scale, quiet);
        Assert.Equal((qr.Size + 2 * quiet) * scale, side);
        // Painting the runs gives exactly the modules, each a solid scale×scale square, nothing in the quiet zone.
        var dark = new bool[side, side];
        foreach (var (x, y, w, h) in runs)
        {
            Assert.Equal(scale, h);
            Assert.Equal(0, w % scale);
            for (var i = x; i < x + w; i++)
            for (var j = y; j < y + h; j++)
                dark[i, j] = true;
        }
        for (var y = 0; y < side; y++)
        for (var x = 0; x < side; x++)
            Assert.Equal(qr.IsDark(x / scale - quiet, y / scale - quiet), dark[x, y]);
        Assert.True(runs.Count < qr.Size * qr.Size / 2); // neighbours in a row are one rectangle
    }

    [Fact]
    public void Qr_scale_fits_the_wanted_size()
    {
        var qr = QrCode.Encode("musicapp://pair?x=1");
        Assert.Equal(240 / (qr.Size + 8), SyncUiModel.QrScale(qr, 240));
        Assert.Equal(1, SyncUiModel.QrScale(qr, 10));
    }

    [Fact]
    public void Code_expiry_is_counted_down()
    {
        Assert.Equal("Expires in 10 min", SyncUiModel.Expires(Now + 600_000, Now));
        Assert.Equal("Expires in 1 min", SyncUiModel.Expires(Now + 20_000, Now));
        Assert.Equal("Expired", SyncUiModel.Expires(Now - 1, Now));
    }
}
