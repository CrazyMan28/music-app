namespace MusicApp.Core.Platform;

/// <summary>
/// Where MusicApp keeps its data. MUST stay identical to the old PC app
/// (shared/src/desktopMain/.../util/AppPaths.kt) so an upgrade finds the existing library:
/// Windows <c>%USERPROFILE%\AppData\Local\MusicApp</c>, Linux <c>$XDG_DATA_HOME/musicapp</c>
/// (absolute XDG_DATA_HOME only) or <c>~/.local/share/musicapp</c>.
/// An absolute <c>MUSICAPP_DATA_DIR</c> overrides the data directory on every OS (UI tests and CI
/// smoke tests use it so they never touch a real library).
/// Only computes paths; callers create directories.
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

    /// <summary>The paths for this machine.</summary>
    public static AppPaths Default => For(
        OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetEnvironmentVariable);
}

public enum OsKind { Windows, Linux }
