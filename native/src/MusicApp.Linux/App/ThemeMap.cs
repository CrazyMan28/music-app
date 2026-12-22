using MusicApp.Core.Settings;

namespace MusicApp.Linux.App;

/// <summary><see cref="ThemeChoice"/> to libadwaita's color scheme, and to the Settings combo row.</summary>
public static class ThemeMap
{
    public static readonly string[] Labels = ["System", "Light", "Dark"];

    public static Adw.ColorScheme ToColorScheme(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => Adw.ColorScheme.ForceLight,
        ThemeChoice.Dark => Adw.ColorScheme.ForceDark,
        _ => Adw.ColorScheme.Default,
    };

    public static uint ToIndex(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => 1,
        ThemeChoice.Dark => 2,
        _ => 0,
    };

    public static ThemeChoice FromIndex(uint index) => index switch
    {
        1 => ThemeChoice.Light,
        2 => ThemeChoice.Dark,
        _ => ThemeChoice.System,
    };
}
