using MusicApp.Core.Library;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public class FormatTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(5_000, "0:05")]
    [InlineData(65_000, "1:05")]
    [InlineData(599_999, "9:59")]
    [InlineData(3_723_000, "1:02:03")]
    [InlineData(-10, "0:00")]
    public void Duration_reads_like_a_music_player(long ms, string expected) =>
        Assert.Equal(expected, Format.Duration(TimeSpan.FromMilliseconds(ms)));

    [Fact]
    public void Song_count_is_singular_for_one() =>
        Assert.Equal(("1 song", "2 songs", "0 songs"), (Format.SongCount(1), Format.SongCount(2), Format.SongCount(0)));
}

public class SongFilterTests
{
    private static readonly Song Song = new(1, "Bohemian Rhapsody", "Queen", "vid1", "/m/vid1.m4a", 354_000, DateTimeOffset.UnixEpoch, null);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_query_matches_everything(string? query) => Assert.True(SongFilter.Matches(Song, query));

    [Theory]
    [InlineData("bohemian")]
    [InlineData("QUEEN")]
    [InlineData("rhap queen")]
    public void Every_word_must_be_in_the_title_or_artist(string query) => Assert.True(SongFilter.Matches(Song, query));

    [Theory]
    [InlineData("abba")]
    [InlineData("queen abba")]
    [InlineData("vid1")]
    public void Other_text_does_not_match(string query) => Assert.False(SongFilter.Matches(Song, query));
}
