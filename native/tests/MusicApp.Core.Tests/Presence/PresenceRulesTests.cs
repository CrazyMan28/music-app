using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Presence;

namespace MusicApp.Core.Tests.Presence;

/// <summary>Ported from shared/src/desktopTest/.../presence/PresenceMapperTest.kt and PresenceDeciderTest.kt.</summary>
public class PresenceRulesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);

    private static NowPlaying Playing(string title = "Blinding Lights", string artist = "The Weeknd", string? art = "https://i.ytimg.com/vi/abc/hqdefault.jpg",
        bool playing = true, int positionSec = 30, int durationSec = 200, long id = 7) =>
        new(new Song(id, title, artist, "abc", "/music/abc.m4a", durationSec * 1000L, DateTimeOffset.UnixEpoch, art),
            playing, TimeSpan.FromSeconds(positionSec), TimeSpan.FromSeconds(durationSec));

    [Fact]
    public void PlayingShowsTitleArtistArtAndTheElapsedBar()
    {
        var a = PresenceMapper.Map(Playing(), Now)!;
        Assert.Equal(7, a.TrackKey);
        Assert.Equal("Blinding Lights", a.Title);
        Assert.Equal("by The Weeknd", a.Artist);
        Assert.Equal("https://i.ytimg.com/vi/abc/hqdefault.jpg", a.ArtworkUrl);
        Assert.False(a.Paused);
        Assert.Equal(Now.AddSeconds(-30), a.StartedAt);
        Assert.Equal(Now.AddSeconds(-30 + 200), a.EndsAt);
    }

    [Fact]
    public void TheTitleIsCleanedForDisplay() =>
        Assert.Equal("Blinding Lights", PresenceMapper.Map(Playing(title: "The Weeknd - Blinding Lights (Official Audio)"), Now)!.Title);

    [Fact]
    public void PausedKeepsTheSongButStopsTheClock()
    {
        var a = PresenceMapper.Map(Playing(playing: false), Now)!;
        Assert.True(a.Paused);
        Assert.Equal("Paused · The Weeknd", a.Artist);
        Assert.Null(a.EndsAt);
    }

    [Fact]
    public void StoppedShowsNothing() => Assert.Null(PresenceMapper.Map(null, Now));

    [Fact]
    public void UnknownDurationCountsUpOnly()
    {
        var a = PresenceMapper.Map(Playing(durationSec: 0), Now)!;
        Assert.Equal(Now.AddSeconds(-30), a.StartedAt);
        Assert.Null(a.EndsAt);
    }

    [Fact]
    public void TextIsFittedToDiscordsLimits()
    {
        var a = PresenceMapper.Map(Playing(title: "X", artist: ""), Now)!;
        Assert.True(a.Title.Length >= 2);
        Assert.Equal("by Unknown artist", a.Artist);
        Assert.Equal(128, PresenceMapper.Map(Playing(title: new string('a', 300)), Now)!.Title.Length);
        Assert.EndsWith("…", PresenceMapper.Map(Playing(title: new string('a', 300)), Now)!.Title);
        Assert.Equal("Unknown song", PresenceMapper.Map(Playing(title: "  "), Now)!.Title);
    }

    [Theory]
    [InlineData("file:///data/cover.jpg")]
    [InlineData("http://example.com/a.jpg")]
    [InlineData(null)]
    public void OnlyPublicHttpsArtworkIsSent(string? art) => Assert.Null(PresenceMapper.Map(Playing(art: art), Now)!.ArtworkUrl);

    [Fact]
    public void OverlongArtworkUrlsAreNotSent() =>
        Assert.Null(PresenceMapper.Map(Playing(art: "https://x/" + new string('a', 300)), Now)!.ArtworkUrl);

    private static ListeningActivity Song(long key = 1, long? startMs = 1_000, bool paused = false) => new(
        $"Song {key}", "by Someone", null,
        DateTimeOffset.FromUnixTimeMilliseconds(startMs ?? 0),
        startMs is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(startMs.Value + 180_000), paused, key);

    private static PresenceAction Step(PresenceDecider d, ListeningActivity? desired)
    {
        var action = d.Next(desired);
        d.Applied(action);
        return action;
    }

    [Fact]
    public void FirstSongIsShownAndPlainProgressIsNotResent()
    {
        var d = new PresenceDecider();
        Assert.IsType<PresenceAction.Show>(Step(d, Song()));
        Assert.IsType<PresenceAction.Nothing>(Step(d, Song(startMs: 1_150))); // rounding drift only
        Assert.Equal(Song(), d.Shown);
    }

    [Fact]
    public void SeekResendsWithTheNewStart()
    {
        var d = new PresenceDecider();
        Step(d, Song(startMs: 1_000));
        var show = Assert.IsType<PresenceAction.Show>(Step(d, Song(startMs: -59_000))); // jumped forward a minute
        Assert.Equal(-59_000, show.Activity.StartedAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void PauseResumeAndTrackChangeAreSent()
    {
        var d = new PresenceDecider();
        Step(d, Song());
        Assert.IsType<PresenceAction.Show>(Step(d, Song(startMs: null, paused: true)));
        Assert.IsType<PresenceAction.Nothing>(Step(d, Song(startMs: 99_999, paused: true))); // paused: the clock doesn't matter
        Assert.IsType<PresenceAction.Show>(Step(d, Song(startMs: 5_000)));
        Assert.IsType<PresenceAction.Show>(Step(d, Song(key: 2, startMs: 5_000)));
    }

    [Fact]
    public void AnEndThatAppearsOrMovesIsSent()
    {
        var d = new PresenceDecider();
        Step(d, Song() with { EndsAt = null });
        Assert.IsType<PresenceAction.Show>(Step(d, Song()));
        Assert.IsType<PresenceAction.Show>(Step(d, Song() with { EndsAt = Song().EndsAt!.Value.AddSeconds(30) }));
    }

    [Fact]
    public void StoppingClearsOnceThenStaysQuiet()
    {
        var d = new PresenceDecider();
        Step(d, Song());
        Assert.IsType<PresenceAction.Clear>(Step(d, null));
        Assert.IsType<PresenceAction.Nothing>(Step(d, null));
    }

    [Fact]
    public void AStatusLeftOverFromAPreviousRunIsClearedOnStart() =>
        Assert.IsType<PresenceAction.Clear>(new PresenceDecider().Next(null));

    [Fact]
    public void AfterAReconnectTheCurrentSongIsSentAgain()
    {
        var d = new PresenceDecider();
        Step(d, Song());
        d.Forget();
        Assert.IsType<PresenceAction.Show>(Step(d, Song()));
    }
}
