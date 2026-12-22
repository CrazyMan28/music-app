using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Settings;

/// <summary>Turns a secret into what is written to disk, and back.</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    /// <summary>Throws <see cref="CryptographicException"/> when <paramref name="stored"/> cannot be read.</summary>
    byte[] Unprotect(byte[] stored);
}

/// <summary>Windows DPAPI for the current user: only this Windows account can read the secrets.</summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "MusicApp.Secrets.v1"u8.ToArray();

    public DpapiSecretProtector()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI exists only on Windows.");
    }

    public byte[] Protect(byte[] plain) => OperatingSystem.IsWindows()
        ? ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)
        : throw new PlatformNotSupportedException();

    public byte[] Unprotect(byte[] stored) => OperatingSystem.IsWindows()
        ? ProtectedData.Unprotect(stored, Entropy, DataProtectionScope.CurrentUser)
        : throw new PlatformNotSupportedException();
}

/// <summary>
/// Linux: the bytes are stored as they are; <see cref="FileSecretStore"/> makes the file 0600 in a
/// 0700 folder (the same protection the old app gave its secrets folder).
/// </summary>
public sealed class OwnerOnlyFileProtector : ISecretProtector
{
    public byte[] Protect(byte[] plain) => plain;
    public byte[] Unprotect(byte[] stored) => stored;
}

/// <summary>
/// API keys and tokens, one file per name (<c>&lt;name&gt;.secret</c>) in <see cref="AppPaths.SecretsDirectory"/>.
/// Writes are atomic; on Linux the folder is 0700 and every file 0600 from the moment it exists.
/// Thread-safe.
/// </summary>
public sealed partial class FileSecretStore : ISecretStore
{
    private const UnixFileMode OwnerDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly string _directory;
    private readonly Lock _lock = new();

    public FileSecretStore(string directory, ISecretProtector protector)
    {
        _directory = directory;
        Protector = protector;
    }

    public ISecretProtector Protector { get; }

    /// <summary>DPAPI on Windows, owner-only files on Linux, in <see cref="AppPaths.SecretsDirectory"/>.</summary>
    public static FileSecretStore ForThisMachine(AppPaths paths) =>
        new(paths.SecretsDirectory, OperatingSystem.IsWindows() ? new DpapiSecretProtector() : new OwnerOnlyFileProtector());

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex ValidName();

    public string? Get(string name)
    {
        var file = FileFor(name);
        lock (_lock)
        {
            if (!File.Exists(file)) return null;
            try
            {
                return Encoding.UTF8.GetString(Protector.Unprotect(File.ReadAllBytes(file)));
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return null;
            }
        }
    }

    public void Set(string name, string? value)
    {
        var file = FileFor(name);
        lock (_lock)
        {
            if (value == null)
            {
                if (File.Exists(file)) File.Delete(file);
                return;
            }
            EnsureDirectory();
            var bytes = Protector.Protect(Encoding.UTF8.GetBytes(value));
            var temp = file + ".tmp";
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerFile;
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, OwnerFile); // a leftover temp keeps its old mode
            File.Move(temp, file, overwrite: true);
        }
    }

    private string FileFor(string name)
    {
        if (name == null || !ValidName().IsMatch(name) || name.StartsWith('.'))
            throw new ArgumentException($"Secret names are letters, digits, '.', '_' and '-' only: '{name}'.", nameof(name));
        return Path.Combine(_directory, name + ".secret");
    }

    private void EnsureDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
            return;
        }
        if (!Directory.Exists(_directory)) Directory.CreateDirectory(_directory, OwnerDir);
        if (File.GetUnixFileMode(_directory) != OwnerDir) File.SetUnixFileMode(_directory, OwnerDir);
    }
}
