using MusicApp.Core;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;
using MusicApp.Linux.Platform;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.App;

/// <summary>
/// The GTK application. Its id makes it single-instance: starting MusicApp again just brings the
/// existing window to the front. The window appears at once; the library opens in the background.
/// </summary>
public sealed class MusicApplication
{
    private readonly AppPaths _paths;
    private readonly Adw.Application _app;
    private MainWindow? _window;
    private CoreServices? _core;
    private Task<CoreServices>? _starting;
    private GstAudioOutput? _audio;
    private MprisMediaControls? _mpris;
    private StatusNotifierTray? _tray;
    private DeferredAudioDeviceMonitor? _devices;
    private bool _watchesHeadphones;
    private HttpClient? _http;

    public MusicApplication(AppPaths paths)
    {
        _paths = paths;
        _app = Adw.Application.New(Program.AppId, Gio.ApplicationFlags.DefaultFlags);
        _app.OnStartup += (_, _) => OnStartup();
        _app.OnActivate += (_, _) => OnActivate();
        _app.OnShutdown += (_, _) => OnShutdown();
    }

    public int Run(string[] gtkArgs) => _app.RunWithSynchronizationContext(gtkArgs);

    private void OnStartup()
    {
        // The portable .tar.gz is not installed into /usr/share/icons: use the icons that ship next to the app.
        var bundledIcons = Path.Combine(AppContext.BaseDirectory, "share", "icons");
        if (Directory.Exists(bundledIcons)) Gtk.IconTheme.GetForDisplay(Gdk.Display.GetDefault()!).AddSearchPath(bundledIcons);
        Gtk.Window.SetDefaultIconName(Program.AppId);
        Styles.Load();
        AddAction("quit", () => _app.Quit(), "<Control>q");
    }

    private void AddAction(string name, Action activate, params string[] accels)
    {
        var action = Gio.SimpleAction.New(name, null);
        action.OnActivate += (_, _) => activate();
        _app.AddAction(action);
        if (accels.Length > 0) _app.SetAccelsForAction($"app.{name}", accels);
    }

    private void OnActivate()
    {
        if (_window is not null)
        {
            _window.Present();
            return;
        }
        _window = new MainWindow(_app, _paths);
        _window.Present();
        UiThread.Run(OpenLibraryAsync, e => _window.ShowStartupError(e, AppLog.FilePath));
    }

    private async Task OpenLibraryAsync()
    {
        var started = DateTime.UtcNow;
        _audio = new GstAudioOutput();
        var output = _audio;
        _mpris = new MprisMediaControls(livePosition: () => output.Position);
        _ = _mpris.Ready.ContinueWith(t => AppLog.Warn("Media keys (MPRIS) are not available", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        _mpris.RaiseRequested += (_, _) => UiThread.Post(() => _window?.Present());
        _mpris.QuitRequested += (_, _) => UiThread.Post(() => _app.Quit());

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MusicApp");
        var artDirectory = ArtworkCache.DefaultDirectory();
        _ = Task.Run(() => ArtworkCache.Trim(artDirectory, ArtworkCache.DefaultMaxBytes, ArtworkCache.DefaultMaxFiles));
        var art = new ArtworkCache(artDirectory, _http);
        _mpris.CachedArt = art.Cached;

        var icons = Path.Combine(AppContext.BaseDirectory, "share", "icons");
        _tray = new StatusNotifierTray(iconName: Program.AppId, iconThemePath: Directory.Exists(icons) ? icons : null);
        _ = _tray.Ready.ContinueWith(t => AppLog.Warn("The tray icon is not available", t.Exception), TaskContinuationOptions.OnlyOnFaulted);

        var (paths, audio, mpris) = (_paths, _audio, _mpris);
        // Kept so that quitting meanwhile still closes the engine once it is up.
        // pactl is asked while the library opens (it can take seconds to time out); the engine gets a stand-in
        // that takes over once it answers. Without PulseAudio/PipeWire there is no headphone guard.
        var devices = _devices = new DeferredAudioDeviceMonitor();
        var watching = Task.Run(() =>
        {
            var monitor = PulseAudioDeviceMonitor.TryStart();
            if (monitor is null) AppLog.Info($"{PulseAudioDeviceMonitor.WhyUnavailable()}: pausing when headphones are unplugged is off");
            else AppLog.Info($"Sound output: {monitor.CurrentKind} ({monitor.Snapshot.DefaultSink})");
            devices.Attach(monitor);
            return monitor is not null;
        });
        _starting = Task.Run(() => CoreServices.CreateAsync(paths, audio, mpris, new CoreServicesOptions { AudioDevices = devices }, CancellationToken.None));
        _core = await _starting;
        _watchesHeadphones = await watching;
        var player = _core.Player;
        _mpris.ConnectPlayer(new PlayerForMpris(player));
        AppLog.Info($"Library open in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms: {_core.StartupReport}");
        ConnectTray(_core, art);

        ApplyTheme(_core.Settings.Current);
        _core.Settings.Changed += (_, s) => UiThread.Post(() => ApplyTheme(s));
        _window!.Attach(_core, new DesktopIntegration(art, new WindowStateStore(Path.Combine(_paths.DataDirectory, "linux-window-state.json")),
            _tray, canCrossfade: audio is Core.Playback.ICrossfadeAudioOutput, watchesHeadphones: _watchesHeadphones));
    }

    private void ConnectTray(CoreServices core, ArtworkCache art)
    {
        if (_tray is not { } tray) return;
        var player = core.Player;
        void Update()
        {
            var now = player.Current;
            tray.Update(now);
            // The cover arrives later the first time: MPRIS then shows the downloaded file.
            if (now?.ArtworkUrl is { } url && art.Cached(url) is null)
                _ = art.GetAsync(url).ContinueWith(t => { if (t.Result is not null) _mpris?.RefreshMetadata(); }, TaskScheduler.Default);
        }
        player.Changed += (_, _) => Update();
        Update();
        tray.AvailabilityChanged += (_, _) => AppLog.Info(tray.Available ? "Tray icon shown" : "No tray on this desktop");
        tray.VolumeScrolled += (_, steps) => player.Volume = Math.Clamp(Math.Round(player.Volume + steps * 0.05, 2), 0, 1);
        tray.CommandRequested += (_, command) =>
        {
            switch (command)
            {
                case TrayCommand.PlayPause: player.TogglePlayPause(); break;
                case TrayCommand.Next: player.Next(); break;
                case TrayCommand.Previous: player.Previous(); break;
                case TrayCommand.MiniPlayer: UiThread.Post(() => _window?.ToggleMiniPlayer()); break;
                case TrayCommand.Show: UiThread.Post(() => _window?.Present()); break;
                case TrayCommand.Quit: UiThread.Post(() => _app.Quit()); break;
            }
        };
    }

    private static void ApplyTheme(AppSettings settings) =>
        Adw.StyleManager.GetDefault().SetColorScheme(ThemeMap.ToColorScheme(settings.Theme));

    private void OnShutdown()
    {
        AppLog.Info("Shutting down");
        try
        {
            _tray?.Dispose();
            _http?.Dispose();
            if (!Shutdown.Close(_starting, [_mpris, _audio, _devices], TimeSpan.FromSeconds(8)))
                AppLog.Warn("Closing the library took too long; quitting anyway");
        }
        catch (Exception e)
        {
            AppLog.Error("Error while closing the library", e);
        }
    }
}
