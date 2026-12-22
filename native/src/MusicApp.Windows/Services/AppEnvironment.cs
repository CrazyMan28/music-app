using MusicApp.Core.Platform;

namespace MusicApp.WinUI.Services;

/// <summary>Where this run of the app keeps its data.</summary>
internal static class AppEnvironment
{
    private static readonly Lazy<AppPaths> LazyPaths = new(() => AppPaths.Default);

    /// <summary>
    /// The same data folder as the old PC app (%LOCALAPPDATA%\MusicApp), so the library carries over.
    /// MUSICAPP_DATA_DIR overrides it (UI tests use a temp folder); AppPaths.Default handles that.
    /// </summary>
    public static AppPaths Paths => LazyPaths.Value;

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
