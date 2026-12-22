using MusicApp.Core.Platform;

namespace MusicApp.Linux.App;

/// <summary>
/// Command line and environment. <c>--demo</c> runs on built-in sample data (no library, no network);
/// <c>MUSICAPP_DATA_DIR</c> (absolute path) points the app at another data folder, for tests.
/// Everything else goes to GTK.
/// </summary>
public sealed record StartupOptions(bool Demo, string? DataDirectory, string[] GtkArgs)
{
    public const string DataDirVariable = "MUSICAPP_DATA_DIR";

    public static StartupOptions Parse(string[] args, Func<string, string?> env)
    {
        var demo = args.Contains("--demo");
        var dir = env(DataDirVariable);
        return new(demo, string.IsNullOrWhiteSpace(dir) || !Path.IsPathRooted(dir) ? null : dir,
            args.Where(a => a != "--demo").ToArray());
    }

    public AppPaths ResolvePaths() => DataDirectory is { } dir ? new AppPaths(dir) : AppPaths.Default;
}
