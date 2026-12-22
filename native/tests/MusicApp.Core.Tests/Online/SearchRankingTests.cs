using MusicApp.Core.Online;
using static MusicApp.Core.Tests.Fakes.FakeYouTubeClient;

namespace MusicApp.Core.Tests.Online;

/// <summary>Ported from shared/src/commonTest/.../data/ranking/JunkFilterTest.kt and CandidateRankerTest.kt.</summary>
public class SearchRankingTests
{
    private static bool Junk(string title, int? seconds = 180) =>
        JunkFilter.IsLikelyCompilation(title, seconds is null ? null : TimeSpan.FromSeconds(seconds.Value));

    [Fact]
    public void FlagsNumberedAndYearlyCompilationsEvenWhenShortEnough()
    {
        Assert.True(Junk("TOP 20 BRAZILIAN/VIRAL PHONK/FUNK SONGS 2025", 14 * 60));
        Assert.True(Junk("Best Phonk Songs 2024", 6 * 60));
        Assert.True(Junk("10 best tracks for the gym"));
    }

    [Fact]
    public void FlagsPlaylistStyleUploadsAndLongMixes()
    {
        Assert.True(Junk("Aggressive Phonk Playlist"));
        Assert.True(Junk("Nonstop Drift Phonk"));
        Assert.True(Junk("Phonk Mix", 25 * 60));
        Assert.True(Junk("Phonk Mix", 12 * 60));
        Assert.True(Junk("Murder in my mind 1 hour loop"));
        Assert.True(Junk("Some long upload", 21 * 60));
    }

    [Fact]
    public void KeepsRealSingleSongs()
    {
        Assert.False(Junk("Kordhell - Murder In My Mind"));
        Assert.False(Junk("MURDER IN MY MIND (Slowed + Reverb)", 188));
        Assert.False(Junk("Close Eyes (Remix)"));
        Assert.False(Junk("Blinding Lights (Radio Mix)", 200));
        Assert.False(Junk("22 - Taylor Swift", 230));
        Assert.False(Junk("Unknown duration song", null));
    }

    private static IReadOnlyList<string> RankTitles(params YouTubeVideo[] videos) =>
        CandidateRanker.Rank(videos, "Blinding Lights", "The Weeknd").Select(v => v.Title).ToList();

    [Fact]
    public void OfficialAudioRanksAboveReactionVideo() =>
        Assert.Equal("The Weeknd - Blinding Lights (Official Audio)",
            RankTitles(Video("a", "Blinding Lights REACTION"), Video("b", "The Weeknd - Blinding Lights (Official Audio)"))[0]);

    [Fact]
    public void ArtistChannelMatchGetsABonus()
    {
        var ranked = CandidateRanker.Rank([Video("a", "Blinding Lights", "Random Uploads"), Video("b", "Blinding Lights", "The Weeknd")], "Blinding Lights", "The Weeknd");
        Assert.Equal("The Weeknd", ranked[0].Author);
    }

    [Fact]
    public void BadWordsArePenalizedBelowGoodMatches() =>
        Assert.Equal(["Blinding Lights (Official Video)", "How to play Blinding Lights on guitar TUTORIAL"],
            RankTitles(Video("a", "How to play Blinding Lights on guitar TUTORIAL"), Video("b", "Blinding Lights (Official Video)")));

    [Fact]
    public void NothingScoringWellFallsBackToOriginalOrder() =>
        Assert.Equal(["Completely Unrelated Video Title", "Another Unrelated Clip"],
            RankTitles(Video("a", "Completely Unrelated Video Title"), Video("b", "Another Unrelated Clip")));

    [Fact]
    public void EmptyListStaysEmpty() => Assert.Empty(RankTitles());
}
