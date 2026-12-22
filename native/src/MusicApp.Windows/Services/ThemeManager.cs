using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using MusicApp.Core.Settings;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Applies Settings → App theme: "Use Windows setting" follows Windows' light/dark mode live; Light and
/// Dark force it. The title bar's caption buttons follow too. Accent colors always come from Windows.
/// </summary>
internal sealed class ThemeManager : IDisposable
{
    private readonly MainWindow _window;
    private readonly ISettingsStore _settings;
    private readonly IUiDispatcher _ui;

    public ThemeManager(MainWindow window, ISettingsStore settings, IUiDispatcher ui)
    {
        _window = window;
        _settings = settings;
        _ui = ui;
        Apply(settings.Current.Theme);
        _settings.Changed += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, AppSettings current) => _ui.Post(() => Apply(current.Theme));

    private void Apply(ThemeChoice choice)
    {
        if (_window.Content is FrameworkElement root)
        {
            root.RequestedTheme = choice switch
            {
                ThemeChoice.Light => ElementTheme.Light,
                ThemeChoice.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        }
        _window.AppWindow.TitleBar.PreferredTheme = choice switch
        {
            ThemeChoice.Light => TitleBarTheme.Light,
            ThemeChoice.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    public void Dispose() => _settings.Changed -= OnSettingsChanged;
}
