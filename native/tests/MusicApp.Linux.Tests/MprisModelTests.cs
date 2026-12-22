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

public class MprisSeekModelTests
{
    private static readonly Song Song = new(42, "Song A", "Artist A", "vidA", "/music/vidA.m4a", 200_000, DateTimeOffset.UnixEpoch, "  https://i.ytimg.com/vi/vidA/hq.jpg ");
    private static NowPlaying At(double seconds) => new(Song, true, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(200));

    [Fact]
    public void Art_is_the_songs_artwork_url()
    {
        Assert.Equal("https://i.ytimg.com/vi/vidA/hq.jpg", MprisModel.Metadata(At(0))["mpris:artUrl"]);
        Assert.False(MprisModel.Metadata(At(0) with { Song = Song with { ThumbnailUrl = "  " } }).ContainsKey("mpris:artUrl"));
    }

    [Fact]
    public void A_cached_cover_is_given_as_a_file()
    {
        var m = MprisModel.Metadata(At(0), artFile: "/home/u/.cache/musicapp/art/abc.jpg");
        Assert.Equal("file:///home/u/.cache/musicapp/art/abc.jpg", m["mpris:artUrl"]);
    }

    [Fact]
    public void Seek_moves_from_the_live_position_and_stops_at_zero()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), MprisModel.SeekTarget(At(50), 10_000_000));
        Assert.Equal(TimeSpan.Zero, MprisModel.SeekTarget(At(5), -10_000_000));
    }

    [Fact]
    public void Seeking_past_the_end_means_next() => Assert.Null(MprisModel.SeekTarget(At(195), 10_000_000));

    [Fact]
    public void SetPosition_is_for_the_current_track_only()
    {
        var track = MprisModel.TrackId(Song);
        Assert.Equal(TimeSpan.FromSeconds(30), MprisModel.SetPositionTarget(At(0), track, 30_000_000));
        Assert.Null(MprisModel.SetPositionTarget(At(0), "/io/github/crazyman28/MusicApp/track/1", 30_000_000));
        Assert.Null(MprisModel.SetPositionTarget(At(0), track, -1));
        Assert.Null(MprisModel.SetPositionTarget(At(0), track, 201_000_000));
        Assert.Null(MprisModel.SetPositionTarget(null, track, 1));
    }

    [Theory]
    [InlineData(RepeatMode.Off, "None")]
    [InlineData(RepeatMode.All, "Playlist")]
    [InlineData(RepeatMode.One, "Track")]
    public void Loop_status_is_the_repeat_mode(RepeatMode repeat, string loop)
    {
        Assert.Equal(loop, MprisModel.LoopStatus(repeat));
        Assert.Equal(repeat, MprisModel.RepeatFor(loop));
    }
}
