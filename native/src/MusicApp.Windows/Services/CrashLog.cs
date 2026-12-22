using System.Text;
using MusicApp.Core.Platform;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Writes errors (and a few lifecycle lines) to <c>AppPaths.LogFile</c>, so a crash on someone's PC
/// leaves something to look at. Never throws.
/// </summary>
internal static class CrashLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();
    private static string? _file;

    public static string? FilePath => _file;

    /// <summary>Starts logging to <paramref name="logFile"/> and catches exceptions nobody handled.</summary>
    public static void Install(string logFile)
    {
        _file = logFile;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Error("Unhandled exception (app will close)", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        Info($"MusicApp {AppEnvironment.Version} starting (pid {Environment.ProcessId}, {Environment.OSVersion})");
    }

    public static void Info(string message) => Write("INFO ", message);

    public static void Error(string message, Exception? error) =>
        Write("ERROR", error is null ? message : $"{message}: {error}");

    private static void Write(string level, string message)
    {
        var file = _file;
        if (file is null) return;
        try
        {
            lock (Gate)
            {
                // The logs folder is inside the data folder: create both the way the engine does.
                AppPaths.CreateOwnerOnlyDirectory(Path.GetDirectoryName(file)!);
                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
                {
                    File.Move(file, file + ".old", overwrite: true);
                }
                File.AppendAllText(file, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {level} {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // Logging must never take the app down.
        }
    }
}
