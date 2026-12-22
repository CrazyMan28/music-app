namespace MusicApp.Presentation.Tests;

public class FormatTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(5_000, "0:05")]
    [InlineData(65_400, "1:05")]
    [InlineData(600_000, "10:00")]
    [InlineData(3_723_000, "1:02:03")]
    [InlineData(-1_000, "0:00")]
    public void Duration_reads_like_a_music_player(long ms, string expected) =>
        Assert.Equal(expected, Format.Duration(TimeSpan.FromMilliseconds(ms)));

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(1023, "1023 bytes")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(5L * 1024 * 1024, "5.0 MB")]
    [InlineData(3L * 1024 * 1024 * 1024 + 300L * 1024 * 1024, "3.29 GB")]
    public void Size_uses_binary_units(long bytes, string expected) =>
        Assert.Equal(expected, Format.Size(bytes, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(0, "No songs")]
    [InlineData(1, "1 song")]
    [InlineData(2, "2 songs")]
    [InlineData(1200, "1,200 songs")]
    public void SongCount_is_plural_aware(int count, string expected) =>
        Assert.Equal(expected, Format.SongCount(count, System.Globalization.CultureInfo.InvariantCulture));
}
