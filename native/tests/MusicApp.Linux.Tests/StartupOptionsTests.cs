using MusicApp.Core.Settings;
using MusicApp.Linux.App;

namespace MusicApp.Linux.Tests;

public class StartupOptionsTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Key == name).Value;

    [Fact]
    public void Defaults_are_the_real_library()
    {
        var o = StartupOptions.Parse([], Env());
        Assert.False(o.Demo);
        Assert.Null(o.DataDirectory);
        Assert.Empty(o.GtkArgs);
    }

    [Fact]
    public void Demo_flag_is_taken_out_of_the_gtk_arguments()
    {
        var o = StartupOptions.Parse(["--demo", "--gapplication-service"], Env());
        Assert.True(o.Demo);
        Assert.Equal(["--gapplication-service"], o.GtkArgs);
    }

    [Fact]
    public void Data_directory_can_be_overridden_with_an_absolute_path() =>
        Assert.Equal("/tmp/lib", StartupOptions.Parse([], Env(("MUSICAPP_DATA_DIR", "/tmp/lib"))).DataDirectory);

    [Theory]
    [InlineData("relative/dir")]
    [InlineData("")]
    public void A_relative_or_empty_override_is_ignored(string value) =>
        Assert.Null(StartupOptions.Parse([], Env(("MUSICAPP_DATA_DIR", value))).DataDirectory);

    [Fact]
    public void The_override_becomes_the_app_paths() =>
        Assert.Equal("/tmp/lib/music-app.db", StartupOptions.Parse([], Env(("MUSICAPP_DATA_DIR", "/tmp/lib"))).ResolvePaths().DatabaseFile);
}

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
