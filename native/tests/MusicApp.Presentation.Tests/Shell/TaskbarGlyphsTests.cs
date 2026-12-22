using MusicApp.Presentation.Shell;

namespace MusicApp.Presentation.Tests.Shell;

public class TaskbarGlyphsTests
{
    private const uint White = 0xFFFFFFFF;

    private static uint At(uint[] pixels, int size, int x, int y) => pixels[y * size + x];
    private static byte Alpha(uint argb) => (byte)(argb >> 24);

    [Theory]
    [InlineData(TaskbarGlyph.Play)]
    [InlineData(TaskbarGlyph.Pause)]
    [InlineData(TaskbarGlyph.Previous)]
    [InlineData(TaskbarGlyph.Next)]
    public void One_pixel_per_point_transparent_corners(TaskbarGlyph glyph)
    {
        var pixels = TaskbarGlyphs.Render(glyph, 16, White);
        Assert.Equal(256, pixels.Length);
        Assert.Equal(0, Alpha(At(pixels, 16, 0, 0)));
        Assert.Equal(0, Alpha(At(pixels, 16, 15, 15)));
        Assert.Contains(pixels, p => Alpha(p) == 255);
    }

    [Fact]
    public void Play_is_a_triangle_pointing_right()
    {
        var p = TaskbarGlyphs.Render(TaskbarGlyph.Play, 16, White);
        Assert.Equal(255, Alpha(At(p, 16, 8, 8)));
        Assert.Equal(255, Alpha(At(p, 16, 5, 8)));
        Assert.Equal(0, Alpha(At(p, 16, 12, 4))); // above the point
    }

    [Fact]
    public void Pause_is_two_bars()
    {
        var p = TaskbarGlyphs.Render(TaskbarGlyph.Pause, 16, White);
        Assert.Equal(255, Alpha(At(p, 16, 5, 8)));
        Assert.Equal(255, Alpha(At(p, 16, 10, 8)));
        Assert.Equal(0, Alpha(At(p, 16, 8, 8)));
    }

    [Fact]
    public void Previous_and_next_have_their_bar_on_the_outside()
    {
        var previous = TaskbarGlyphs.Render(TaskbarGlyph.Previous, 16, White);
        var next = TaskbarGlyphs.Render(TaskbarGlyph.Next, 16, White);
        Assert.Equal(255, Alpha(At(previous, 16, 3, 8)));
        Assert.Equal(255, Alpha(At(next, 16, 12, 8)));
        Assert.Equal(0, Alpha(At(previous, 16, 12, 3)));
        Assert.Equal(0, Alpha(At(next, 16, 3, 3)));
    }

    [Fact]
    public void Uses_the_given_color_with_soft_edges()
    {
        var p = TaskbarGlyphs.Render(TaskbarGlyph.Play, 32, 0xFF202020);
        Assert.All(p.Where(x => Alpha(x) > 0), x => Assert.Equal(0x202020u, x & 0xFFFFFF));
        Assert.Contains(p, x => Alpha(x) is > 0 and < 255); // anti-aliased
    }

    [Fact]
    public void Scales_with_the_size()
    {
        Assert.Equal(24 * 24, TaskbarGlyphs.Render(TaskbarGlyph.Next, 24, White).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => TaskbarGlyphs.Render(TaskbarGlyph.Next, 0, White));
    }
}
