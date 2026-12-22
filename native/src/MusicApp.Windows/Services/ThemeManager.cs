using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using MusicApp.Core.Settings;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Applies Settings → App theme to every window of the app (the main window and the mini player):
/// "Use Windows setting" follows Windows' light/dark mode live; Light and Dark force it. The title bar's
/// caption buttons follow too. Accent colors always come from Windows.
/// </summary>
internal sealed class ThemeManager : IDisposable
{
    private readonly List<Window> _windows = [];
    private readonly ISettingsStore _settings;
    private readonly IUiDispatcher _ui;

    public ThemeManager(Window window, ISettingsStore settings, IUiDispatcher ui)
    {
        _settings = settings;
        _ui = ui;
        Add(window);
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Follows the theme in <paramref name="window"/> too, starting now.</summary>
    public void Add(Window window)
    {
        if (!_windows.Contains(window)) _windows.Add(window);
        Apply(window, _settings.Current.Theme);
    }

    private void OnSettingsChanged(object? sender, AppSettings current) => _ui.Post(() =>
    {
        foreach (var window in _windows) Apply(window, current.Theme);
    });

    private static void Apply(Window window, ThemeChoice choice)
    {
        try
        {
            if (window.Content is FrameworkElement root)
            {
                root.RequestedTheme = choice switch
                {
                    ThemeChoice.Light => ElementTheme.Light,
                    ThemeChoice.Dark => ElementTheme.Dark,
                    _ => ElementTheme.Default,
                };
            }
            window.AppWindow.TitleBar.PreferredTheme = choice switch
            {
                ThemeChoice.Light => TitleBarTheme.Light,
                ThemeChoice.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not apply the theme", ex);
        }
    }

    public void Dispose() => _settings.Changed -= OnSettingsChanged;
}
