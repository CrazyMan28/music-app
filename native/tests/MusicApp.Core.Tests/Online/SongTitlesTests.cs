using MusicApp.Core.Online;

namespace MusicApp.Core.Tests.Online;

/// <summary>Ported from shared/src/commonTest/.../ui/common/SongTitlesTest.kt and SearchViewModel.cleanArtist.</summary>
public class SongTitlesTests
{
    [Theory]
    [InlineData("The Weeknd - Blinding Lights (Official Audio)", "The Weeknd", "Blinding Lights")]
    [InlineData("Kordhell - Murder In My Mind [Official Visualizer]", "Kordhell", "Murder In My Mind")]
    public void StripsArtistPrefixAndOfficialTags(string title, string artist, string expected) =>
        Assert.Equal(expected, SongTitles.Clean(title, artist));

    [Theory]
    [InlineData("Levitating (feat. DaBaby) [Official Music Video]", "Dua Lipa", "Levitating (feat. DaBaby)")]
    [InlineData("MURDER IN MY MIND (Slowed + Reverb)", "phonk archive", "MURDER IN MY MIND (Slowed + Reverb)")]
    [InlineData("Sunflower (Spider-Man: Into the Spider-Verse)", "Post Malone, Swae Lee", "Sunflower (Spider-Man: Into the Spider-Verse)")]
    public void KeepsMeaningfulQualifiers(string title, string artist, string expected) =>
        Assert.Equal(expected, SongTitles.Clean(title, artist));

    [Fact]
    public void LeavesADashAloneWhenThePrefixIsNotTheArtist() =>
        Assert.Equal("Pt. 1 - The Beginning", SongTitles.Clean("Pt. 1 - The Beginning", "Someone"));

    [Theory]
    [InlineData("Post Malone - Sunflower | Lyrics", "Post Malone, Swae Lee", "Sunflower")]
    [InlineData("Linkin Park - Numb Official Music Video", "Linkin Park", "Numb")]
    [InlineData("Numb (Official Video) [4K Upgrade]", "Linkin Park", "Numb")]
    public void HandlesFeaturedArtistListsAndUnbracketedNoise(string title, string artist, string expected) =>
        Assert.Equal(expected, SongTitles.Clean(title, artist));

    [Fact]
    public void NeverReturnsBlank()
    {
        Assert.Equal("(Official Video)", SongTitles.Clean("(Official Video)", ""));
        Assert.Equal("Close Eyes", SongTitles.Clean("Close Eyes", ""));
    }

    [Theory]
    [InlineData("The Weeknd - Topic", "The Weeknd")]
    [InlineData("TheWeekndVEVO", "TheWeeknd")]
    [InlineData("Dua Lipa Official", "Dua Lipa")]
    [InlineData("Kordhell Official Channel", "Kordhell")]
    [InlineData("  Phonk Archive ", "Phonk Archive")]
    public void CleanArtistTurnsChannelNamesIntoArtists(string channel, string expected) =>
        Assert.Equal(expected, SongTitles.CleanArtist(channel));
}
