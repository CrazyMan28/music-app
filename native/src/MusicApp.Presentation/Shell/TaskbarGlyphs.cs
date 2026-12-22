namespace MusicApp.Presentation.Shell;

public enum TaskbarGlyph { Previous, Play, Pause, Next }

/// <summary>
/// Draws the play/pause/previous/next symbols for the taskbar thumbnail buttons as 32-bit ARGB pixels
/// (straight alpha, top row first), anti-aliased by 4×4 supersampling, so the app ships no extra icons.
/// </summary>
public static class TaskbarGlyphs
{
    private const int Samples = 4;

    public static uint[] Render(TaskbarGlyph glyph, int size, uint rgb)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        var color = rgb & 0x00FFFFFF;
        var pixels = new uint[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var hits = 0;
                for (var sy = 0; sy < Samples; sy++)
                {
                    for (var sx = 0; sx < Samples; sx++)
                    {
                        var u = (x + (sx + 0.5) / Samples) / size;
                        var v = (y + (sy + 0.5) / Samples) / size;
                        if (Inside(glyph, u, v)) hits++;
                    }
                }
                var alpha = (uint)Math.Round(255.0 * hits / (Samples * Samples));
                pixels[y * size + x] = alpha == 0 ? 0 : (alpha << 24) | color;
            }
        }
        return pixels;
    }

    /// <summary>Is the point (u, v) in the unit square (0,0 top left) part of the symbol?</summary>
    private static bool Inside(TaskbarGlyph glyph, double u, double v) => glyph switch
    {
        TaskbarGlyph.Play => RightTriangle(u, v, left: 0.30, right: 0.80),
        TaskbarGlyph.Pause => Box(u, v, 0.25, 0.42) || Box(u, v, 0.58, 0.75),
        TaskbarGlyph.Previous => Box(u, v, 0.17, 0.29) || RightTriangle(1 - u, v, left: 0.20, right: 0.69),
        TaskbarGlyph.Next => Box(1 - u, v, 0.17, 0.29) || RightTriangle(u, v, left: 0.20, right: 0.69),
        _ => false,
    };

    private const double Top = 0.22, Bottom = 0.78;

    private static bool Box(double u, double v, double left, double right) => u >= left && u <= right && v >= Top && v <= Bottom;

    /// <summary>A triangle with its flat side at <paramref name="left"/> and its point at <paramref name="right"/>, mid-height.</summary>
    private static bool RightTriangle(double u, double v, double left, double right)
    {
        if (u < left || u > right) return false;
        var half = (Bottom - Top) / 2 * (right - u) / (right - left);
        return Math.Abs(v - 0.5) <= half;
    }
}

/// <summary>
/// Which colour the taskbar thumbnail symbols get. The thumbnail toolbar is drawn by the taskbar, so it follows
/// the Windows (taskbar) theme - HKCU\<see cref="PersonalizeKey"/> SystemUsesLightTheme - not the app's theme,
/// and it changes when Windows broadcasts WM_SETTINGCHANGE with "ImmersiveColorSet".
/// </summary>
public static class TaskbarTheme
{
    public const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string SystemUsesLightThemeValue = "SystemUsesLightTheme";
    public const string ThemeChangedSetting = "ImmersiveColorSet";

    /// <summary>The registry value (a DWORD, read as int) says the taskbar is light. Missing: dark, Windows' default.</summary>
    public static bool SystemUsesLightTheme(object? value) => value is int i && i != 0;

    /// <summary>Dark symbols on a light taskbar, white ones on a dark taskbar (0xRRGGBB).</summary>
    public static uint SymbolColor(bool lightTaskbar) => lightTaskbar ? 0x1A1A1Au : 0xFFFFFFu;

    /// <summary>A WM_SETTINGCHANGE whose setting name means the light/dark theme may have changed.</summary>
    public static bool IsThemeChange(string? setting) => string.Equals(setting, ThemeChangedSetting, StringComparison.Ordinal);
}
