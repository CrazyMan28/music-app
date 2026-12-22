using MusicApp.Core.Platform;

namespace MusicApp.WinUI.Services;

/// <summary>Where this run of the app keeps its data.</summary>
internal static class AppEnvironment
{
    /// <summary>
    /// Overrides the data folder (UI tests point it at a temp folder seeded with a test library).
    /// Must be an absolute path; anything else is ignored.
    /// </summary>
    public const string DataDirVariable = "MUSICAPP_DATA_DIR";

    private static readonly Lazy<AppPaths> LazyPaths = new(Resolve);

    /// <summary>The same data folder as the old PC app (%LOCALAPPDATA%\MusicApp), so the library carries over.</summary>
    public static AppPaths Paths => LazyPaths.Value;

    private static AppPaths Resolve()
    {
        var overridden = Environment.GetEnvironmentVariable(DataDirVariable);
        if (!string.IsNullOrWhiteSpace(overridden) && Path.IsPathFullyQualified(overridden))
        {
            return new AppPaths(Path.GetFullPath(overridden));
        }
        return AppPaths.Default;
    }

    /// <summary>The app version shown in Settings (from Directory.Build.props).</summary>
    public static string Version
    {
        get
        {
            var version = typeof(AppEnvironment).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }
}
