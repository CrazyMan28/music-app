namespace MusicApp.Linux.App;

/// <summary>
/// The app's log file (<see cref="Core.Platform.AppPaths.LogFile"/>), also echoed to stderr. Keeps one
/// previous file (<c>musicapp.log.1</c>) once the log passes 1 MB. Never throws.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static StreamWriter? _writer;

    public static string? FilePath { get; private set; }

    public static void Start(string file)
    {
        lock (Gate)
        {
            try
            {
                // The log folder sits in the data folder: both owner-only, like the rest of the user's data.
                Core.Platform.AppPaths.CreateOwnerOnlyDirectory(Path.GetDirectoryName(file)!);
                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes) File.Move(file, file + ".1", overwrite: true);
                _writer = new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                FilePath = file;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"MusicApp: cannot write the log file {file}: {e.Message}");
            }
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? error = null) => Write("WARN", message, error);

    public static void Error(string message, Exception? error = null) => Write("ERROR", message, error);

    private static void Write(string level, string message, Exception? error)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{(error is null ? "" : Environment.NewLine + error)}";
        lock (Gate)
        {
            try
            {
                _writer?.WriteLine(line);
            }
            catch
            {
                // A full disk must not take the app down with it.
            }
        }
        Console.Error.WriteLine(line);
    }
}
