namespace MusicApp.Core.Presence;

public static class DiscordIpcFrames
{
    public const int OpHandshake = 0;
    public const int OpFrame = 1;
    public const int OpClose = 2;
    public const int OpPing = 3;
    public const int OpPong = 4;
    public const int MaxPayload = 64 * 1024;

    public static byte[] Encode(int opcode, string json) => throw new NotImplementedException();
    public static Task<DiscordIpcFrame> ReadAsync(Stream stream, CancellationToken ct = default) => throw new NotImplementedException();
}

public sealed record DiscordIpcFrame(int Opcode, string Json);

public interface IDiscordIpcConnector
{
    Task<Stream?> OpenAsync(CancellationToken ct = default);
}

public sealed class SystemDiscordIpcConnector(Platform.OsKind os, Func<string, string?> env) : IDiscordIpcConnector
{
    public static SystemDiscordIpcConnector ForThisMachine() => throw new NotImplementedException();
    public IReadOnlyList<string> Candidates() => throw new NotImplementedException((os, env).ToString());
    public Task<Stream?> OpenAsync(CancellationToken ct = default) => throw new NotImplementedException();
}
