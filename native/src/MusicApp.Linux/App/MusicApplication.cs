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

        var (paths, audio, mpris) = (_paths, _audio, _mpris);
        // Kept so that quitting meanwhile still closes the engine once it is up.
        _starting = Task.Run(() => CoreServices.CreateAsync(paths, audio, mpris, ct: CancellationToken.None));
        _core = await _starting;
        var player = _core.Player;
        _mpris.ConnectVolume(() => player.Volume, v => player.Volume = v);
        AppLog.Info($"Library open in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms: {_core.StartupReport}");

        ApplyTheme(_core.Settings.Current);
        _core.Settings.Changed += (_, s) => UiThread.Post(() => ApplyTheme(s));
        _window!.Attach(_core);
    }

    private static void ApplyTheme(AppSettings settings) =>
        Adw.StyleManager.GetDefault().SetColorScheme(ThemeMap.ToColorScheme(settings.Theme));

    private void OnShutdown()
    {
        AppLog.Info("Shutting down");
        try
        {
            if (!Shutdown.Close(_starting, [_mpris, _audio], TimeSpan.FromSeconds(8)))
                AppLog.Warn("Closing the library took too long; quitting anyway");
        }
        catch (Exception e)
        {
            AppLog.Error("Error while closing the library", e);
        }
    }
}
