using MusicApp.Core.Platform;

namespace MusicApp.Core.Tests.Platform;

/// <summary>Mirrors shared/src/desktopTest/.../util/AppPathsTest.kt: the native app must find the old app's library.</summary>
public class AppPathsTests
{
    private static string? NoEnv(string _) => null;

    private static Func<string, string?> Env(string name, string value) => n => n == name ? value : null;

    [Fact]
    public void Windows_keeps_the_historical_location_so_existing_installs_keep_their_data()
    {
        var paths = AppPaths.For(OsKind.Windows, "C:/Users/me", NoEnv);

        var expected = Path.Combine("C:/Users/me", "AppData", "Local", "MusicApp");
        Assert.Equal(expected, paths.DataDirectory);
        Assert.Equal(Path.Combine(expected, "music-app.db"), paths.DatabaseFile);
        Assert.Equal(Path.Combine(expected, "music"), paths.MusicDirectory);
        Assert.Equal(Path.Combine(expected, "secrets"), paths.SecretsDirectory);
        Assert.Equal(Path.Combine(expected, "backups"), paths.BackupsDirectory);
    }

    [Fact]
    public void Windows_ignores_XDG_DATA_HOME()
    {
        var paths = AppPaths.For(OsKind.Windows, "C:/Users/me", Env("XDG_DATA_HOME", "/data/xdg"));

        Assert.Equal(Path.Combine("C:/Users/me", "AppData", "Local", "MusicApp"), paths.DataDirectory);
    }

    [Fact]
    public void Linux_defaults_to_the_local_share_directory()
    {
        var paths = AppPaths.For(OsKind.Linux, "/home/me", NoEnv);

        Assert.Equal(Path.Combine("/home/me", ".local", "share", "musicapp"), paths.DataDirectory);
    }

    [Fact]
    public void Linux_honours_an_absolute_XDG_DATA_HOME()
    {
        var paths = AppPaths.For(OsKind.Linux, "/home/me", Env("XDG_DATA_HOME", "/data/xdg"));

        Assert.Equal(Path.Combine("/data/xdg", "musicapp"), paths.DataDirectory);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("relative/dir")]
    public void Linux_ignores_a_blank_or_relative_XDG_DATA_HOME(string value)
    {
        var paths = AppPaths.For(OsKind.Linux, "/home/me", Env("XDG_DATA_HOME", value));

        Assert.Equal(Path.Combine("/home/me", ".local", "share", "musicapp"), paths.DataDirectory);
    }

    [Fact]
    public void An_absolute_MUSICAPP_DATA_DIR_overrides_the_data_directory_on_linux()
    {
        var paths = AppPaths.For(OsKind.Linux, "/home/me", Env("MUSICAPP_DATA_DIR", "/tmp/ci-data"));

        Assert.Equal("/tmp/ci-data", paths.DataDirectory);
        Assert.Equal(Path.Combine("/tmp/ci-data", "music-app.db"), paths.DatabaseFile);
    }

    [Theory]
    [InlineData(@"D:\ci\data")]
    [InlineData("D:/ci/data")]
    [InlineData(@"\\server\share\data")]
    public void An_absolute_MUSICAPP_DATA_DIR_overrides_the_data_directory_on_windows(string dir)
    {
        var paths = AppPaths.For(OsKind.Windows, "C:/Users/me", Env("MUSICAPP_DATA_DIR", dir));

        Assert.Equal(dir, paths.DataDirectory);
    }

    [Theory]
    [InlineData(OsKind.Linux, "relative")]
    [InlineData(OsKind.Linux, "  ")]
    [InlineData(OsKind.Windows, "relative")]
    [InlineData(OsKind.Windows, "/no-drive")]
    public void A_blank_or_relative_MUSICAPP_DATA_DIR_is_ignored(OsKind os, string dir)
    {
        var home = os == OsKind.Windows ? "C:/Users/me" : "/home/me";
        var expected = AppPaths.For(os, home, NoEnv).DataDirectory;

        Assert.Equal(expected, AppPaths.For(os, home, Env("MUSICAPP_DATA_DIR", dir)).DataDirectory);
    }

    [Fact]
    public void Default_uses_the_MUSICAPP_DATA_DIR_of_this_process()
    {
        var dir = Path.Combine(Path.GetTempPath(), "musicapp-default-" + Guid.NewGuid().ToString("N"));
        var old = Environment.GetEnvironmentVariable("MUSICAPP_DATA_DIR");
        Environment.SetEnvironmentVariable("MUSICAPP_DATA_DIR", dir);
        try
        {
            Assert.Equal(dir, AppPaths.Default.DataDirectory);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUSICAPP_DATA_DIR", old);
        }
    }

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [Fact]
    public void The_data_directory_and_its_missing_parents_are_created_owner_only_on_linux()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new Support.TempDir();
        var paths = new AppPaths(Path.Combine(temp.Path, "share", "musicapp"));

        paths.CreateDataDirectory();

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(paths.DataDirectory));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Path.Combine(temp.Path, "share")));
    }

    [Fact]
    public void An_existing_data_directory_open_to_others_is_tightened_to_owner_only_on_linux()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new Support.TempDir();
        var paths = new AppPaths(Path.Combine(temp.Path, "musicapp"));
        Directory.CreateDirectory(paths.DataDirectory, OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        paths.CreateDataDirectory();

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(paths.DataDirectory));
    }

    [Fact]
    public void Owner_only_directories_are_created_with_their_parents_on_linux()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new Support.TempDir();
        var dir = Path.Combine(temp.Path, "data", "logs");

        AppPaths.CreateOwnerOnlyDirectory(dir);

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Path.GetDirectoryName(dir)!));
    }
}
