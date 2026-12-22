using MusicApp.Core.Platform;

namespace MusicApp.Core.Settings;

/// <summary>Turns a secret into what is written to disk, and back.</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);
    byte[] Unprotect(byte[] stored);
}

public sealed class DpapiSecretProtector : ISecretProtector
{
    public DpapiSecretProtector() => throw new NotImplementedException();
    public byte[] Protect(byte[] plain) => throw new NotImplementedException();
    public byte[] Unprotect(byte[] stored) => throw new NotImplementedException();
}

public sealed class OwnerOnlyFileProtector : ISecretProtector
{
    public byte[] Protect(byte[] plain) => throw new NotImplementedException();
    public byte[] Unprotect(byte[] stored) => throw new NotImplementedException();
}

public sealed class FileSecretStore : ISecretStore
{
    public FileSecretStore(string directory, ISecretProtector protector) => throw new NotImplementedException();
    public ISecretProtector Protector => throw new NotImplementedException();
    public static FileSecretStore ForThisMachine(AppPaths paths) => throw new NotImplementedException();
    public string? Get(string name) => throw new NotImplementedException();
    public void Set(string name, string? value) => throw new NotImplementedException();
}
