namespace MusicApp.Core.Platform;

/// <summary>
/// Where MusicApp keeps its data. MUST stay identical to the old PC app
/// (shared/src/desktopMain/.../util/AppPaths.kt) so an upgrade finds the existing library:
/// Windows <c>%USERPROFILE%\AppData\Local\MusicApp</c>, Linux <c>$XDG_DATA_HOME/musicapp</c>
/// (absolute XDG_DATA_HOME only) or <c>~/.local/share/musicapp</c>.
/// An absolute <c>MUSICAPP_DATA_DIR</c> overrides the data directory on every OS (UI tests and CI
/// smoke tests use it so they never touch a real library).
/// Computes paths; callers create directories (the data directory with <see cref="CreateDataDirectory"/>).
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory) => DataDirectory = dataDirectory;

    public string DataDirectory { get; }
    public string DatabaseFile => Path.Combine(DataDirectory, "music-app.db");
    public string MusicDirectory => Path.Combine(DataDirectory, "music");
    public string SecretsDirectory => Path.Combine(DataDirectory, "secrets");
    public string BackupsDirectory => Path.Combine(DataDirectory, "backups");
    public string SettingsFile => Path.Combine(DataDirectory, "native-settings.json");
    /// <summary>The queue and position saved for "Resume where you left off".</summary>
    public string PlaybackSessionFile => Path.Combine(DataDirectory, "playback-session.json");
    public string LogFile => Path.Combine(DataDirectory, "logs", "musicapp.log");

    /// <summary>The paths for <paramref name="os"/> given the user's home and environment.</summary>
    public static AppPaths For(OsKind os, string home, Func<string, string?> env)
    {
        var overrideDir = env(DataDirVariable);
        if (!string.IsNullOrWhiteSpace(overrideDir) && IsAbsolute(os, overrideDir))
            return new AppPaths(overrideDir);

        return os switch
        {
            OsKind.Windows => new AppPaths(Path.Combine(home, "AppData", "Local", "MusicApp")),
            _ => new AppPaths(Path.Combine(LinuxDataHome(home, env), "musicapp")),
        };
    }

    /// <summary>Environment variable that, when set to an absolute path, replaces the data directory.</summary>
    public const string DataDirVariable = "MUSICAPP_DATA_DIR";

    private static string LinuxDataHome(string home, Func<string, string?> env)
    {
        // The XDG spec says to ignore a relative XDG_DATA_HOME.
        var xdg = env("XDG_DATA_HOME");
        return !string.IsNullOrWhiteSpace(xdg) && IsAbsolute(OsKind.Linux, xdg)
            ? xdg
            : Path.Combine(home, ".local", "share");
    }

    /// <summary>Absolute for <paramref name="os"/>, whatever OS this code runs on.</summary>
    private static bool IsAbsolute(OsKind os, string path) => os switch
    {
        OsKind.Windows => path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
                          (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'),
        _ => path.StartsWith('/'),
    };

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Creates the data directory, owner-only (0700) on Linux, and tightens an existing one that
    /// others can read (like the old app's AppPaths.createDataDir): it holds the library, settings,
    /// secrets and logs.
    /// </summary>
    public void CreateDataDirectory()
    {
        CreateOwnerOnlyDirectory(DataDirectory);
        if (OperatingSystem.IsWindows()) return;
        try
        {
            if (File.GetUnixFileMode(DataDirectory) != OwnerOnly) File.SetUnixFileMode(DataDirectory, OwnerOnly);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not ours to change (e.g. a MUSICAPP_DATA_DIR owned by someone else): use it as it is.
        }
    }

    /// <summary>Creates <paramref name="dir"/> and any missing parents; on Linux every directory created is owner-only (0700).</summary>
    public static void CreateOwnerOnlyDirectory(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(dir);
            return;
        }
        var missing = new Stack<string>();
        for (var d = Path.GetFullPath(dir); !string.IsNullOrEmpty(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d))
            missing.Push(d);
        while (missing.TryPop(out var d)) Directory.CreateDirectory(d, OwnerOnly);
    }

    /// <summary>The paths for this machine.</summary>
    public static AppPaths Default => For(
        OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetEnvironmentVariable);
}

public enum OsKind { Windows, Linux }
