using MusicApp.Core.Online;
using MusicApp.Core.Tests.Fakes;
using static MusicApp.Core.Tests.Fakes.FakeYouTubeClient;

namespace MusicApp.Core.Tests.Online;

/// <summary>Rules from shared/src/jvmCommonMain/.../data/newpipe/NewPipeStreamResolver.kt (+ SameSongMatchTest.kt).</summary>
public class YouTubeAudioResolverTests
{
    private readonly FakeYouTubeClient _yt = new();

    private static YouTubeAudioStream S(string container, long kbps, long? size = 1000) => new($"https://media/{container}/{kbps}", container, kbps * 1000, size);

    [Fact]
    public async Task PrefersM4aEvenWhenWebmHasAHigherBitrate()
    {
        _yt.Streams["v"] = [S("webm", 160), S("mp4", 128), S("mp4", 48)];
        var best = await new YouTubeAudioResolver(_yt).ResolveAsync("v");
        Assert.Equal("https://media/mp4/128", best.Url);
        Assert.Equal("m4a", best.FileExtension);
        Assert.Equal(128_000, best.BitsPerSecond);
        Assert.Equal(1000, best.Size);
    }

    [Theory]
    [InlineData("webm", "webm")]
    [InlineData("mp3", "mp3")]
    [InlineData("ogg", "ogg")]
    [InlineData("opus", "ogg")]
    [InlineData("3gpp", "audio")]
    public async Task WithoutM4aTakesTheHighestBitrateAndTheOldAppsExtension(string container, string extension)
    {
        _yt.Streams["v"] = [S(container, 50), S(container, 160)];
        var best = await new YouTubeAudioResolver(_yt).ResolveAsync("v");
        Assert.Equal(extension, best.FileExtension);
        Assert.Equal(160_000, best.BitsPerSecond);
    }

    [Fact]
    public async Task NoAudioStreamsIsUnavailable()
    {
        _yt.Streams["v"] = [];
        var e = await Assert.ThrowsAsync<AudioStreamUnavailableException>(() => new YouTubeAudioResolver(_yt).ResolveAsync("v"));
        Assert.Contains("No audio stream", e.Message);
    }

    [Fact]
    public async Task AnUnplayableUploadFallsBackToAnotherUploadOfTheSameSong()
    {
        _yt.Pages["Dead Prez Hip Hop"] = [[
            Video("blocked", "Dead Prez - Hip Hop"),
            Video("other", "Dead Prez - Police State"),
            Video("alt1", "Dead Prez - Hip Hop (Uncensored)"),
            Video("alt2", "Hip Hop (Lyrics)"),
        ]];
        _yt.Streams["alt2"] = [S("mp4", 128)];
        var best = await new YouTubeAudioResolver(_yt).ResolveAsync("blocked", "Hip Hop", "Dead Prez");
        Assert.Equal("https://media/mp4/128", best.Url);
        Assert.Equal(["blocked", "alt1", "alt2"], _yt.StreamRequests);
    }

    [Fact]
    public async Task WithoutAFallbackTitleTheOriginalProblemIsReported()
    {
        var e = await Assert.ThrowsAsync<AudioStreamUnavailableException>(() => new YouTubeAudioResolver(_yt).ResolveAsync("blocked"));
        Assert.Contains("not available", e.Message);
        Assert.Empty(_yt.Searches);
    }

    [Fact]
    public async Task AtMostFourAlternatesAreTried()
    {
        _yt.Pages["Song"] = [Enumerable.Range(0, 8).Select(i => Video($"alt{i}", "Song")).ToList()];
        await Assert.ThrowsAsync<AudioStreamUnavailableException>(() => new YouTubeAudioResolver(_yt).ResolveAsync("blocked", "Song"));
        Assert.Equal(5, _yt.StreamRequests.Count);
    }

    [Theory]
    [InlineData("Hip Hop", "Dead Prez - Hip Hop (Uncensored)", true)]
    [InlineData("dead prez - Hip Hop (Digital Video)", "Dead Prez - Hip Hop (Uncensored)", true)]
    [InlineData("Ogryzek - AURA (PHONK)", "Ogryzek - AURA (Official Music Video)", true)]
    [InlineData("Hip Hop", "Dead Prez - Police State", false)]
    [InlineData("(Official Video)", "Anything at all", false)]
    public void SameSongMatching(string wanted, string candidate, bool same) =>
        Assert.Equal(same, YouTubeAudioResolver.IsSameSong(wanted, candidate));
}
