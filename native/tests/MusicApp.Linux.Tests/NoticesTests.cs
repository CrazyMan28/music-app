using MusicApp.Core;
using MusicApp.Core.Presence;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public class StartupNoticeTests
{
    [Fact]
    public void A_normal_start_says_nothing() =>
        Assert.Empty(Notices.Startup(new LibraryStartupReport("/b/backup.db", 120, 0, null)));

    [Fact]
    public void Recovered_songs_are_announced() =>
        Assert.Equal(["Recovered 12 songs from your music folder"], Notices.Startup(new LibraryStartupReport(null, 12, 12, null)));

    [Fact]
    public void One_recovered_song_is_singular() =>
        Assert.Equal(["Recovered 1 song from your music folder"], Notices.Startup(new LibraryStartupReport(null, 1, 1, null)));

    [Fact]
    public void A_problem_is_shown_with_where_the_backup_is() =>
        Assert.Equal(
            ["Library problem: database is locked. A backup is in /b/backup.db"],
            Notices.Startup(new LibraryStartupReport("/b/backup.db", 0, 0, "database is locked")));

    [Fact]
    public void A_problem_and_recovery_are_both_shown() =>
        Assert.Equal(2, Notices.Startup(new LibraryStartupReport(null, 3, 3, "x")).Count);
}

public class DiscordNoticeTests
{
    [Fact]
    public void Sharing_off_hides_the_button() =>
        Assert.Equal(new DiscordView("Not sharing", null), Notices.Discord(new DiscordStatus(DiscordState.Connected, "me"), share: false));

    [Fact]
    public void Connected_names_the_account() =>
        Assert.Equal(new DiscordView("Connected as me", null), Notices.Discord(new DiscordStatus(DiscordState.Connected, "me"), share: true));

    [Fact]
    public void Connected_without_a_name() =>
        Assert.Equal(new DiscordView("Connected", null), Notices.Discord(new DiscordStatus(DiscordState.Connected), share: true));

    [Fact]
    public void Connecting_has_no_button() =>
        Assert.Equal(new DiscordView("Connecting…", null), Notices.Discord(new DiscordStatus(DiscordState.Connecting), share: true));

    [Fact]
    public void Off_while_sharing_offers_connect() =>
        Assert.Equal(new DiscordView("Not connected", "Connect"), Notices.Discord(new DiscordStatus(DiscordState.Off), share: true));

    [Fact]
    public void Discord_not_running_explains_and_offers_retry() =>
        Assert.Equal(
            new DiscordView("Discord isn't running. Open the Discord app, then retry.", "Retry"),
            Notices.Discord(new DiscordStatus(DiscordState.DiscordNotRunning), share: true));

    [Fact]
    public void A_problem_shows_its_message_and_retry() =>
        Assert.Equal(new DiscordView("Handshake failed", "Retry"), Notices.Discord(new DiscordStatus(DiscordState.Problem, Message: "Handshake failed"), share: true));

    [Fact]
    public void A_problem_without_a_message_still_says_something() =>
        Assert.Equal(new DiscordView("Something went wrong", "Retry"), Notices.Discord(new DiscordStatus(DiscordState.Problem), share: true));
}
