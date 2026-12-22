using MusicApp.Linux.App;

namespace MusicApp.Linux.Tests;

public sealed class AppLogTests
{
    [Fact]
    public void Starting_the_log_creates_the_data_and_log_folders_owner_only()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "musicapp-applog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = Path.Combine(root, "musicapp", "logs", "musicapp.log");

            AppLog.Start(file);

            const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Assert.Equal(ownerOnly, File.GetUnixFileMode(Path.Combine(root, "musicapp", "logs")));
            Assert.Equal(ownerOnly, File.GetUnixFileMode(Path.Combine(root, "musicapp")));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
