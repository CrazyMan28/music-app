using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using MusicApp.Core;
using MusicApp.Core.Playback;
using MusicApp.Presentation;
using MusicApp.Presentation.Ai;
using MusicApp.Presentation.Shell;
using MusicApp.Presentation.Sync;
using MusicApp.WinUI.Services;

namespace MusicApp.WinUI;

/// <summary>
/// Composition root: shows the window at once, opens the library and the engine off the UI thread,
/// then hands the view models to the window and adds the tray icon, the taskbar buttons and the keyboard
/// shortcuts. Closing the window exits the app, or with "Close button minimizes to tray" hides it and the
/// music plays on; Quit in the tray menu always exits.
/// </summary>
public sealed partial class App : Application
{
    private MainWindow? _window;

    /// <summary>The main window's handle, for pickers (InitializeWithWindow).</summary>
    internal static nint MainWindowHandle { get; private set; }
    private CoreServices? _services;
    private WindowsAudioOutput? _audio;
    private WindowsMediaControls? _mediaControls;
    private OtherAppAudioWatcher? _otherAppWatcher;
    private ThemeManager? _theme;
    private UiWatchdog? _watchdog;
    private ViewModels? _viewModels;
    private MiniPlayerWindow? _miniPlayer;
    private TrayIcon? _tray;
    private TaskbarButtons? _taskbarButtons;
    private DispatcherQueue? _dispatcher;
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
        _dispatcher = dispatcher;
        _watchdog = new UiWatchdog(dispatcher);
        _window = new MainWindow();
        MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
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
            _services = await Task.Run(() =>
            {
                // On the thread pool, so the audio device notifications stay in the multithreaded apartment.
                var devices = CreateAudioDeviceMonitor();
                return CoreServices.CreateAsync(paths, audio, mediaControls, new CoreServicesOptions { AudioDevices = devices }, CancellationToken.None);
            });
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
                new SettingsViewModel(services.Settings, services.Discord, services.Paths, shell, ui, AppEnvironment.Version,
                    player: services.Player, crossfadeSupported: (IAudioOutput)audio is ICrossfadeAudioOutput, shortcuts: services.Shortcuts.Map),
                new PlayerViewModel(services.Player, services.Library, ui),
                new SleepTimerViewModel(services.SleepTimer, ui),
                new AskAiViewModel(services.Ai, services.Library, services.Downloads, services.Player, ui),
                new LibraryChatViewModel(services.Ai, services.Chats, services.ChatAssistant, ui),
                new AiSettingsViewModel(services.Ai, services.CloudAi, services.Settings, services.Secrets, shell, ui),
                new OnDeviceModelsViewModel(services.Models, services.Ai, ui),
                new SyncViewModel(services.Sync, ui));
            _viewModels = viewModels;

            CrashLog.Info("View models created");

            _theme = new ThemeManager(window, services.Settings, ui);
            window.Attach(viewModels, services.Shortcuts);
            window.MiniPlayerToggleRequested += (_, _) => ToggleMiniPlayer();
            services.Shortcuts.AppActionRequested += (_, action) => dispatcher.TryEnqueue(() => OnAppAction(action));
            CrashLog.Info("Window attached to the view models");

            StartShellExtras(window, viewModels, dispatcher);

            // Loads run off the UI thread; the screens fill in as each finishes.
            _ = viewModels.Library.LoadAsync();
            _ = viewModels.Playlists.LoadAsync();
            _ = viewModels.Settings.InitializeAsync();
            _ = viewModels.LibraryChat.LoadAsync();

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

    private static IAudioDeviceMonitor? CreateAudioDeviceMonitor()
    {
        try
        {
            return new EndpointAudioDeviceMonitor(new WindowsAudioEndpointSource());
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not watch the audio devices (no pause when headphones are unplugged)", ex);
            return null;
        }
    }

    /// <summary>The tray icon and the taskbar thumbnail buttons. Either may be missing; the app works without them.</summary>
    private void StartShellExtras(MainWindow window, ViewModels viewModels, DispatcherQueue dispatcher)
    {
        try
        {
            _tray = new TrayIcon(dispatcher, viewModels.Player, ToggleMainWindow, ToggleMiniPlayer, ShowMainWindow, Quit);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not create the tray icon", ex);
        }
        // The symbols follow the taskbar's (Windows') theme, not the app's: TaskbarButtons reads it itself.
        _taskbarButtons = TaskbarButtons.Create(WinRT.Interop.WindowNative.GetWindowHandle(window), viewModels.Player);
    }

    private void OnAppAction(ShortcutAction action)
    {
        if (action == ShortcutAction.ToggleMiniPlayer) ToggleMiniPlayer();
        else _window?.RunAppAction(action);
    }

    private void ToggleMiniPlayer()
    {
        if (_viewModels is null || _services is null || _shuttingDown == 1) return;
        try
        {
            if (_miniPlayer is null)
            {
                var mini = new MiniPlayerWindow(_viewModels.Player, _services.Shortcuts, Path.Combine(_services.Paths.DataDirectory, "mini-player.json"));
                mini.OpenFullRequested += (_, _) => ShowMainWindow();
                _theme?.Add(mini);
                _miniPlayer = mini;
            }
            _miniPlayer.Toggle();
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not open the mini player", ex);
        }
    }

    private void ShowMainWindow() => _window?.BringToFront();

    /// <summary>A left click on the tray icon.</summary>
    private void ToggleMainWindow()
    {
        if (_window is not { } window) return;
        if (window.AppWindow.IsVisible && window.AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized })
        {
            window.AppWindow.Hide();
            CrashLog.Info("Main window hidden to the tray");
        }
        else
        {
            window.BringToFront();
        }
    }

    /// <summary>The window's X (or Alt+F4): to the tray when the user asked for that, otherwise quit.</summary>
    private void OnCloseRequested(object? sender, EventArgs args)
    {
        if (_tray is not null && _services?.Settings.Current.CloseToTray == true && _shuttingDown == 0)
        {
            _window?.AppWindow.Hide();
            CrashLog.Info("Closed to the tray; still playing");
            return;
        }
        Quit();
    }

    /// <summary>Hide at once, shut the engine down cleanly, then exit.</summary>
    private async void Quit()
    {
        if (Interlocked.Exchange(ref _shuttingDown, 1) == 1) return;
        try
        {
            CrashLog.Info("Closing");
            _window?.AppWindow.Hide();
            _miniPlayer?.SavePosition();
            _miniPlayer?.AppWindow.Hide();
            _tray?.Dispose();
            _taskbarButtons?.Dispose();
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
    PlayerViewModel Player,
    SleepTimerViewModel SleepTimer,
    AskAiViewModel AskAi,
    LibraryChatViewModel LibraryChat,
    AiSettingsViewModel AiSettings,
    OnDeviceModelsViewModel OnDeviceModels,
    SyncViewModel Sync);
