using MusicApp.Core.Online;
using MusicApp.Core.Tests.Fakes;
using static MusicApp.Core.Tests.Fakes.FakeYouTubeClient;

namespace MusicApp.Core.Tests.Online;

/// <summary>Rules from SongSearchRepositoryImpl.searchPage (jvmCommonMain) and SearchViewModel.cleanArtist.</summary>
public class YouTubeMusicSearchTests
{
    private readonly FakeYouTubeClient _yt = new();

    [Fact]
    public async Task MapsVideosToResultsWithTheChannelCleanedIntoTheArtist()
    {
        _yt.Pages["blinding lights"] = [[Video("v1", "The Weeknd - Blinding Lights (Official Audio)", "The Weeknd - Topic", 200, "https://i.ytimg.com/vi/v1/hq.jpg")]];
        var results = await new YouTubeMusicSearch(_yt).SearchAsync("blinding lights");
        var r = Assert.Single(results);
        Assert.Equal("v1", r.VideoId);
        Assert.Equal("The Weeknd - Blinding Lights (Official Audio)", r.Title); // stored as YouTube has it, like the old app
        Assert.Equal("Blinding Lights", r.DisplayTitle);
        Assert.Equal("The Weeknd", r.Artist);
        Assert.Equal(TimeSpan.FromSeconds(200), r.Duration);
        Assert.Equal("https://i.ytimg.com/vi/v1/hq.jpg", r.ThumbnailUrl);
    }

    [Fact]
    public async Task DropsCompilationsAndRanksEachPage()
    {
        _yt.Pages["blinding lights"] = [[
            Video("junk", "TOP 50 HITS 2024"),
            Video("react", "Blinding Lights REACTION"),
            Video("real", "Blinding Lights (Official Video)"),
        ]];
        var ids = (await new YouTubeMusicSearch(_yt).SearchAsync("blinding lights")).Select(r => r.VideoId);
        Assert.Equal(["real", "react"], ids);
    }

    [Fact]
    public async Task FetchesMorePagesUntilThereAreEnoughSongsButAtMostThree()
    {
        List<YouTubeVideo> Page(string p, int n) => Enumerable.Range(0, n).Select(i => Video($"{p}{i}", $"Song {p}{i}")).ToList();
        _yt.Pages["q"] = [Page("a", 3), Page("b", 3), Page("c", 1), Page("d", 5)];
        var results = await new YouTubeMusicSearch(_yt).SearchAsync("q");
        Assert.Equal(7, results.Count);
        Assert.Equal(3, _yt.PagesFetched);
    }

    [Fact]
    public async Task StopsAfterThePageThatReachesEightSongs()
    {
        _yt.Pages["q"] = [Enumerable.Range(0, 9).Select(i => Video($"a{i}", $"Song {i}")).ToList(), [Video("b", "Other")]];
        Assert.Equal(9, (await new YouTubeMusicSearch(_yt).SearchAsync("q")).Count);
        Assert.Equal(1, _yt.PagesFetched);
    }

    [Fact]
    public async Task DuplicatesAcrossPagesAppearOnce()
    {
        _yt.Pages["q"] = [[Video("x", "Song")], [Video("x", "Song"), Video("y", "Song 2")]];
        Assert.Equal(["x", "y"], (await new YouTubeMusicSearch(_yt).SearchAsync("q")).Select(r => r.VideoId));
    }

    [Fact]
    public async Task AFailureAfterTheFirstPageKeepsWhatWasFound()
    {
        _yt.Pages["q"] = [[Video("x", "Song")], null];
        Assert.Equal(["x"], (await new YouTubeMusicSearch(_yt).SearchAsync("q")).Select(r => r.VideoId));
    }

    [Fact]
    public async Task AFailureOnTheFirstPageIsReported()
    {
        _yt.Pages["q"] = [null];
        await Assert.ThrowsAsync<HttpRequestException>(() => new YouTubeMusicSearch(_yt).SearchAsync("q"));
    }

    [Fact]
    public async Task ABlankQueryFindsNothingWithoutAskingYouTube()
    {
        Assert.Empty(await new YouTubeMusicSearch(_yt).SearchAsync("   "));
        Assert.Empty(_yt.Searches);
    }

    [Fact]
    public async Task TheQueryIsTrimmed()
    {
        _yt.Pages["numb"] = [[Video("n", "Numb")]];
        Assert.Single(await new YouTubeMusicSearch(_yt).SearchAsync("  numb "));
    }
}
