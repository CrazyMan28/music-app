using MusicApp.Core.Platform;

namespace MusicApp.Core.Sync;

/// <summary>Files holding the hub's private key and secrets must not be readable by other users (OwnerOnlyFiles.kt).</summary>
public static class OwnerOnlyFiles
{
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Creates the directory and missing parents, each 0700 on Linux. An existing directory is left alone.</summary>
    public static void CreateDirectory(string directory) => AppPaths.CreateOwnerOnlyDirectory(directory);

    /// <summary>Writes <paramref name="bytes"/> so the file is never world-readable, not even briefly (0600 before any data).</summary>
    public static void Write(string file, byte[] bytes)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(file));
        if (!string.IsNullOrEmpty(parent)) CreateDirectory(parent);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerFile;
        using (var stream = new FileStream(file, options))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(file) != OwnerFile) File.SetUnixFileMode(file, OwnerFile);
    }
}
