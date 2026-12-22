using MusicApp.Core.Settings;
using MusicApp.Linux.App;

namespace MusicApp.Linux.Tests;

public class ThemeMapTests
{
    [Theory]
    [InlineData(ThemeChoice.System, Adw.ColorScheme.Default)]
    [InlineData(ThemeChoice.Light, Adw.ColorScheme.ForceLight)]
    [InlineData(ThemeChoice.Dark, Adw.ColorScheme.ForceDark)]
    public void Theme_maps_to_the_libadwaita_color_scheme(ThemeChoice theme, Adw.ColorScheme scheme) =>
        Assert.Equal(scheme, ThemeMap.ToColorScheme(theme));

    [Fact]
    public void Combo_index_round_trips()
    {
        foreach (var t in Enum.GetValues<ThemeChoice>())
            Assert.Equal(t, ThemeMap.FromIndex(ThemeMap.ToIndex(t)));
        Assert.Equal(["System", "Light", "Dark"], ThemeMap.Labels);
    }

    [Fact]
    public void An_unknown_index_falls_back_to_system() => Assert.Equal(ThemeChoice.System, ThemeMap.FromIndex(99));
}
