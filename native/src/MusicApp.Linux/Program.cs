using MusicApp.Core.Platform;
using MusicApp.Linux.App;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux;

public static class Program
{
    public const string AppId = "io.github.crazyman28.MusicApp";

    public static int Main(string[] args)
    {
        var options = StartupOptions.Parse(args, Environment.GetEnvironmentVariable);
        AppPaths paths;
        try
        {
            paths = options.Demo && options.DataDirectory is null ? Demo.DemoCore.CreatePaths() : options.ResolvePaths();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"MusicApp: cannot work out where the library is: {e}");
            return 1;
        }

        AppLog.Start(paths.LogFile);
        AppLog.Info($"MusicApp {typeof(Program).Assembly.GetName().Version} starting{(options.Demo ? " (demo)" : "")}, data in {paths.DataDirectory}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        Adw.Module.Initialize();
        GLib.UnhandledException.SetHandler(e => AppLog.Error("Unhandled exception in a GTK callback", e));
        GstAudioOutput.InitializeGStreamer();

        var app = new MusicApplication(options, paths);
        var code = app.Run(options.GtkArgs);
        AppLog.Info($"MusicApp exited with {code}");
        return code;
    }
}
