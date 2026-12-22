using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

public sealed class TrayMenuTests
{
    private static readonly Song Song = new(1, "Night Drive", "The Synths", "v", "/m/v.opus", 1000, DateTimeOffset.UnixEpoch, null);

    [Fact]
    public void Has_the_player_controls_the_window_and_quit()
    {
        var labels = TrayMenu.Items(new NowPlaying(Song, false, TimeSpan.Zero, TimeSpan.Zero)).Select(i => i.Label).ToList();
        Assert.Equal(["Play", "Next", "Previous", "", "Mini player", "Show MusicApp", "", "Quit"], labels);
    }

    [Fact]
    public void Play_becomes_pause_while_playing() =>
        Assert.Equal("Pause", TrayMenu.Items(new NowPlaying(Song, true, TimeSpan.Zero, TimeSpan.Zero))[0].Label);

    [Fact]
    public void With_nothing_loaded_the_player_items_are_off()
    {
        var items = TrayMenu.Items(null);
        Assert.All(items.Where(i => i.Command is TrayCommand.PlayPause or TrayCommand.Next or TrayCommand.Previous), i => Assert.False(i.Enabled));
        Assert.True(items.Single(i => i.Command == TrayCommand.Quit).Enabled);
    }

    [Fact]
    public void Ids_are_stable_and_unique()
    {
        var a = TrayMenu.Items(null).Select(i => i.Id).ToList();
        var b = TrayMenu.Items(new NowPlaying(Song, true, TimeSpan.Zero, TimeSpan.Zero)).Select(i => i.Id).ToList();
        Assert.Equal(a, b);
        Assert.Equal(a.Count, a.Distinct().Count());
        Assert.DoesNotContain(0, a); // 0 is the root
    }

    [Fact]
    public void The_tooltip_names_the_song()
    {
        Assert.Equal(("MusicApp", ""), TrayMenu.ToolTip(null));
        Assert.Equal(("Night Drive", "The Synths"), TrayMenu.ToolTip(new NowPlaying(Song, true, TimeSpan.Zero, TimeSpan.Zero)));
    }
}
