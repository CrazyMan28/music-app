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
        Assert.Equal(0, Alpha(At(previous, 16, 12, 1)));
        Assert.Equal(0, Alpha(At(next, 16, 3, 1)));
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

/// <summary>The thumbnail buttons sit on the taskbar's flyout, which follows the system theme, not the app's.</summary>
public class TaskbarThemeTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(null, false)] // no value: Windows' default dark taskbar
    [InlineData("1", false)]  // not a DWORD: ignored
    public void The_light_taskbar_setting_is_SystemUsesLightTheme(object? value, bool light) =>
        Assert.Equal(light, TaskbarTheme.SystemUsesLightTheme(value));

    [Fact]
    public void Symbols_are_dark_on_a_light_taskbar_and_white_on_a_dark_one()
    {
        Assert.Equal(0x1A1A1Au, TaskbarTheme.SymbolColor(lightTaskbar: true));
        Assert.Equal(0xFFFFFFu, TaskbarTheme.SymbolColor(lightTaskbar: false));
    }

    [Fact]
    public void Only_ImmersiveColorSet_is_a_theme_change()
    {
        Assert.True(TaskbarTheme.IsThemeChange("ImmersiveColorSet"));
        Assert.False(TaskbarTheme.IsThemeChange("Policy"));
        Assert.False(TaskbarTheme.IsThemeChange(null));
    }

    [Fact]
    public void The_setting_lives_under_Personalize() =>
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", TaskbarTheme.PersonalizeKey);
}
