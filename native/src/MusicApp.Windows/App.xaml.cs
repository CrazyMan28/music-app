using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using MusicApp.Core;
using MusicApp.Presentation;
using MusicApp.WinUI.Services;

namespace MusicApp.WinUI;

/// <summary>
/// Composition root: shows the window at once, opens the library and the engine off the UI thread,
/// then hands the view models to the window. Closing the window exits the app.
/// </summary>
public sealed partial class App : Application
{
    private MainWindow? _window;
    private CoreServices? _services;
    private WindowsAudioOutput? _audio;
    private WindowsMediaControls? _mediaControls;
    private OtherAppAudioWatcher? _otherAppWatcher;
    private ThemeManager? _theme;
    private UiWatchdog? _watchdog;
    private int _shuttingDown;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            CrashLog.Error("Unhandled UI exception", e.Exception);
            // Keep running: a failed click must not lose the user's music session.
            e.Handled = true;
        };
        // XAML problems that don't throw (a missing resource, a broken binding) would otherwise leave a blank
        // screen and nothing in the log.
        try
        {
            DebugSettings.XamlResourceReferenceFailed += (_, e) => CrashLog.Info($"XAML resource reference failed: {e.Message}");
            DebugSettings.BindingFailed += (_, e) => CrashLog.Info($"XAML binding failed: {e.Message}");
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not watch for XAML failures", ex);
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _watchdog = new UiWatchdog(dispatcher);
        _window = new MainWindow();
        _window.CloseRequested += OnCloseRequested;
        _window.Activate();
        CrashLog.Info("Window shown");

        // A second launch of MusicApp (Start menu, desktop shortcut) lands here: show this window.
        AppInstance.GetCurrent().Activated += (_, _) => dispatcher.TryEnqueue(() => _window?.BringToFront());

        _ = StartAsync(dispatcher);
    }

    private async Task StartAsync(DispatcherQueue dispatcher)
    {
        var window = _window!;
        try
        {
            var paths = AppEnvironment.Paths;
            // Setup moves the data folder aside while it removes the old PC app; if it never moved it back,
            // bring the library back before the engine opens (or creates) an empty one.
            await Task.Run(() => KeptDataFolderRecovery.RestoreIfNeeded(paths.DataDirectory, CrashLog.Info));

            CrashLog.Info("Starting audio output and media controls");
            _audio = new WindowsAudioOutput();
            _mediaControls = new WindowsMediaControls(_audio.MediaPlayer);
            var audio = _audio;
            var mediaControls = _mediaControls;
            _services = await Task.Run(() => CoreServices.CreateAsync(paths, audio, mediaControls, ct: CancellationToken.None));
            var services = _services;
            CrashLog.Info($"Library opened: {services.StartupReport.SongCount} songs, {services.StartupReport.RecoveredSongs} recovered, backup {services.StartupReport.BackupFile ?? "none"}" +
                (services.StartupReport.Problem is { } problem ? $", problem: {problem}" : ""));

            CrashLog.Info($"Back on the UI thread: {dispatcher.HasThreadAccess}");

            var ui = new DispatcherQueueUiDispatcher(dispatcher);
            var shell = new WindowsShell();
            var viewModels = new ViewModels(
                new LibraryViewModel(services.Library, services.Player, ui, shell, services.StartupReport),
                new SearchViewModel(services.Search, services.Downloads, services.Library, services.Player, ui),
                new PlaylistsViewModel(services.Library, services.Player, ui),
                new SettingsViewModel(services.Settings, services.Discord, services.Paths, shell, ui, AppEnvironment.Version),
                new PlayerViewModel(services.Player, services.Library, ui));

            CrashLog.Info("View models created");

            _theme = new ThemeManager(window, services.Settings, ui);
            window.Attach(viewModels);
            CrashLog.Info("Window attached to the view models");

            // Loads run off the UI thread; the screens fill in as each finishes.
            _ = viewModels.Library.LoadAsync();
            _ = viewModels.Playlists.LoadAsync();
            _ = viewModels.Settings.InitializeAsync();

            _otherAppWatcher = new OtherAppAudioWatcher(services.Player, services.Settings);
            _otherAppWatcher.Start();
            CrashLog.Info("Startup finished");
        }
        catch (Exception ex)
        {
            CrashLog.Error("MusicApp could not start", ex);
            try
            {
                window.ShowStartupError(ex, CrashLog.FilePath);
            }
            catch (Exception shown)
            {
                CrashLog.Error("Could not show the startup error", shown);
            }
        }
    }

    /// <summary>The window's X (or Alt+F4): hide at once, shut the engine down cleanly, then exit.</summary>
    private async void OnCloseRequested(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _shuttingDown, 1) == 1) return;
        try
        {
            CrashLog.Info("Closing");
            _window?.AppWindow.Hide();
            _watchdog?.Dispose();
            _otherAppWatcher?.Dispose();
            _theme?.Dispose();
            if (_services is { } services)
            {
                // Clears Discord, closes the player (and our audio output and media controls), downloads and
                // the database. Don't hang the exit on it.
                await Task.WhenAny(services.DisposeAsync().AsTask(), Task.Delay(TimeSpan.FromSeconds(3)));
            }
            else
            {
                // The engine never started, so it doesn't own these yet.
                _mediaControls?.Dispose();
                _audio?.Dispose();
            }
        }
        catch (Exception ex)
        {
            CrashLog.Error("Error while closing", ex);
        }
        finally
        {
            Exit();
        }
    }
}

/// <summary>Everything the window binds to.</summary>
public sealed record ViewModels(
    LibraryViewModel Library,
    SearchViewModel Search,
    PlaylistsViewModel Playlists,
    SettingsViewModel Settings,
    PlayerViewModel Player);
