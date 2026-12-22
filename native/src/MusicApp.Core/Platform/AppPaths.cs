namespace MusicApp.Core.Platform;

/// <summary>
/// Where MusicApp keeps its data. MUST stay identical to the old PC app
/// (shared/src/desktopMain/.../util/AppPaths.kt) so an upgrade finds the existing library:
/// Windows <c>%USERPROFILE%\AppData\Local\MusicApp</c>, Linux <c>$XDG_DATA_HOME/musicapp</c>
/// (absolute XDG_DATA_HOME only) or <c>~/.local/share/musicapp</c>.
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
    public static AppPaths For(OsKind os, string home, Func<string, string?> env) =>
        throw new NotImplementedException("Stage 1: implement test-first (see AppPathsTests).");

    /// <summary>The paths for this machine.</summary>
    public static AppPaths Default => For(
        OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetEnvironmentVariable);
}

public enum OsKind { Windows, Linux }
