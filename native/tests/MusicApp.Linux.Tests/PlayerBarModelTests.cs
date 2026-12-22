using MusicApp.Core.Playback;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class PlayerBarModelTests
{
    [Fact]
    public void Sleep_timer_label_says_what_is_left()
    {
        Assert.Null(PlayerBarModel.SleepLabel(SleepTimerMode.Off, null));
        Assert.Equal("12:05", PlayerBarModel.SleepLabel(SleepTimerMode.After, TimeSpan.FromSeconds(725)));
        Assert.Equal("1:00:00", PlayerBarModel.SleepLabel(SleepTimerMode.After, TimeSpan.FromHours(1)));
        Assert.Equal("End of song", PlayerBarModel.SleepLabel(SleepTimerMode.EndOfSong, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Sleep_timer_choices_are_spotifys()
    {
        Assert.Equal([15, 30, 45, 60], PlayerBarModel.SleepMinutes);
    }

    [Theory]
    [InlineData(0, "audio-volume-muted-symbolic")]
    [InlineData(0.2, "audio-volume-low-symbolic")]
    [InlineData(0.5, "audio-volume-medium-symbolic")]
    [InlineData(0.9, "audio-volume-high-symbolic")]
    public void Volume_icon(double volume, string icon) => Assert.Equal(icon, PlayerBarModel.VolumeIcon(volume));
}
