using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Playback;

/// <summary>
/// What the apps need beyond the queue: artwork and length for SMTC/MPRIS and the mini player, and the
/// song that plays next so an output can preload it (gapless).
/// </summary>
public sealed class UpcomingAndMetadataTests
{
    private static Song S(int i, string? art = null, long ms = 180_000) =>
        new(i, $"Song {i}", "Artist", $"vid{i}", $"/music/vid{i}.m4a", ms, DateTimeOffset.UnixEpoch, art);

    private static readonly Song[] Songs = [S(1), S(2), S(3)];

    private static PlaybackController Player(IAudioOutput audio, AppSettings? s = null) =>
        new(audio, new FakeMediaControls(), new FakeSettingsStore(s ?? new AppSettings()), new Random(1));

    [Fact]
    public void NowPlayingCarriesTheArtworkUrl()
    {
        using var p = Player(new FakeAudioOutput());
        p.PlayQueue([S(1, "https://i.ytimg.com/vi/vid1/hq.jpg")], 0);
        Assert.Equal("https://i.ytimg.com/vi/vid1/hq.jpg", p.Current!.ArtworkUrl);
    }

    [Fact]
    public void DurationFallsBackToTheLibraryLengthWhileTheOutputDoesNotKnowIt()
    {
        var audio = new FakeAudioOutput { Duration = TimeSpan.Zero };
        using var p = Player(audio);
        p.PlayQueue([S(1, ms: 200_000)], 0);
        Assert.Equal(TimeSpan.FromSeconds(200), p.Current!.Duration);
    }

    [Fact]
    public void UpcomingFollowsTheQueueAndRepeat()
    {
        using var p = Player(new FakeAudioOutput());
        Assert.Null(p.Upcoming);
        p.PlayQueue(Songs, 0);
        Assert.Equal(Songs[1], p.Upcoming);
        p.PlayAt(2);
        Assert.Null(p.Upcoming); // repeat off: nothing after the last song
        p.Repeat = RepeatMode.All;
        Assert.Equal(Songs[0], p.Upcoming);
        p.Repeat = RepeatMode.One;
        Assert.Equal(Songs[2], p.Upcoming);
    }

    [Fact]
    public void UpcomingIsOnTheInterfaceWithADefaultForOtherPlayers()
    {
        IPlaybackController fake = new FakePlayer();
        Assert.Null(fake.Upcoming);
    }

    [Fact]
    public void APreloadingOutputIsToldWhatPlaysNext()
    {
        var audio = new FakePreloadingAudioOutput();
        using var p = Player(audio);
        p.PlayQueue(Songs, 0);
        Assert.Equal("/music/vid2.m4a", audio.Preloaded.Last());
        p.Next();
        Assert.Equal("/music/vid3.m4a", audio.Preloaded.Last());
        p.Next();
        Assert.Null(audio.Preloaded.Last()); // last song, repeat off: nothing next, drop the preload
        p.Repeat = RepeatMode.All;
        Assert.Equal("/music/vid1.m4a", audio.Preloaded.Last());
    }

    [Fact]
    public void PreloadIsNotRepeatedForTheSameSong()
    {
        var audio = new FakePreloadingAudioOutput();
        using var p = Player(audio);
        p.PlayQueue(Songs, 0);
        p.Pause();
        p.Play();
        p.Seek(TimeSpan.FromSeconds(10));
        Assert.Single(audio.Preloaded);
    }

    [Fact]
    public void StoppingAfterThisSongDropsThePreloadSoItIsNotCutShortByACrossfade()
    {
        var audio = new FakePreloadingAudioOutput();
        using var p = Player(audio);
        p.PlayQueue(Songs, 0);

        p.StopAfterCurrent = true; // the sleep timer's "end of song"
        Assert.Null(audio.Preloaded.Last());

        p.StopAfterCurrent = false;
        Assert.Equal("/music/vid2.m4a", audio.Preloaded.Last());
    }
}
