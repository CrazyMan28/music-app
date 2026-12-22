using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

public class MprisModelTests
{
    private static readonly Song Song = new(42, "Song A", "Artist A", "vidA", "/home/u/.local/share/musicapp/music/vidA.m4a", 200_000, DateTimeOffset.UnixEpoch, "https://i.ytimg.com/vi/vidA/hq.jpg");

    [Theory]
    [InlineData("Play", MediaButton.Play)]
    [InlineData("Pause", MediaButton.Pause)]
    [InlineData("PlayPause", MediaButton.PlayPause)]
    [InlineData("Next", MediaButton.Next)]
    [InlineData("Previous", MediaButton.Previous)]
    [InlineData("Stop", MediaButton.Stop)]
    public void Player_methods_map_to_media_buttons(string member, MediaButton button) =>
        Assert.Equal(button, MprisModel.ButtonFor(member));

    [Fact]
    public void Unknown_methods_are_not_buttons() => Assert.Null(MprisModel.ButtonFor("OpenUri"));

    [Fact]
    public void Status_follows_what_is_playing()
    {
        Assert.Equal("Stopped", MprisModel.PlaybackStatus(null));
        Assert.Equal("Playing", MprisModel.PlaybackStatus(new NowPlaying(Song, true, TimeSpan.Zero, TimeSpan.Zero)));
        Assert.Equal("Paused", MprisModel.PlaybackStatus(new NowPlaying(Song, false, TimeSpan.Zero, TimeSpan.Zero)));
    }

    [Fact]
    public void Nothing_playing_is_the_no_track_id()
    {
        var m = MprisModel.Metadata(null);
        Assert.Equal(new MprisObjectPath("/org/mpris/MediaPlayer2/TrackList/NoTrack"), Assert.Single(m).Value);
    }

    [Fact]
    public void Metadata_describes_the_song()
    {
        var m = MprisModel.Metadata(new NowPlaying(Song, true, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(201)));
        Assert.Equal(new MprisObjectPath("/io/github/crazyman28/MusicApp/track/42"), m["mpris:trackid"]);
        Assert.Equal("Song A", m["xesam:title"]);
        Assert.Equal(new[] { "Artist A" }, m["xesam:artist"]);
        Assert.Equal(201_000_000L, m["mpris:length"]);
        Assert.Equal("https://i.ytimg.com/vi/vidA/hq.jpg", m["mpris:artUrl"]);
        Assert.Equal("file:///home/u/.local/share/musicapp/music/vidA.m4a", m["xesam:url"]);
    }

    [Fact]
    public void Length_falls_back_to_the_library_duration_before_the_file_is_loaded()
    {
        var m = MprisModel.Metadata(new NowPlaying(Song with { ThumbnailUrl = null }, false, TimeSpan.Zero, TimeSpan.Zero));
        Assert.Equal(200_000_000L, m["mpris:length"]);
        Assert.False(m.ContainsKey("mpris:artUrl"));
    }

    [Fact]
    public void Position_is_in_microseconds() =>
        Assert.Equal(3_500_000L, MprisModel.PositionMicros(new NowPlaying(Song, true, TimeSpan.FromSeconds(3.5), TimeSpan.Zero)));
}
