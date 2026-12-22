using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Presence;

/// <summary>
/// Discord's local RPC framing (as in shared/src/desktopMain/.../presence/DiscordIpc.kt): opcode and payload
/// length as little-endian 32-bit integers, then UTF-8 JSON.
/// </summary>
public static class DiscordIpcFrames
{
    public const int OpHandshake = 0;
    public const int OpFrame = 1;
    public const int OpClose = 2;
    public const int OpPing = 3;
    public const int OpPong = 4;

    /// <summary>Discord's own payloads are small; anything this large is a corrupt stream, not a message.</summary>
    public const int MaxPayload = 64 * 1024;

    public static byte[] Encode(int opcode, string json)
    {
        var payload = Encoding.UTF8.GetBytes(json);
        var frame = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), payload.Length);
        payload.CopyTo(frame, 8);
        return frame;
    }

    /// <summary>Reads one frame. Throws <see cref="IOException"/> (EndOfStreamException) when Discord hung up or the stream is corrupt.</summary>
    public static async Task<DiscordIpcFrame> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        var opcode = BinaryPrimitives.ReadInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > MaxPayload) throw new IOException($"Bad Discord IPC frame length {length}");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        return new DiscordIpcFrame(opcode, Encoding.UTF8.GetString(payload));
    }
}

public sealed record DiscordIpcFrame(int Opcode, string Json);

/// <summary>Opens a byte stream to the running Discord desktop client, or returns null when none is listening.</summary>
public interface IDiscordIpcConnector
{
    Task<Stream?> OpenAsync(CancellationToken ct = default);
}

/// <summary>
/// Finds Discord where its documentation says (SystemIpcConnector in DiscordIpc.kt): <c>discord-ipc-0..9</c>,
/// a named pipe on Windows, a Unix socket in <c>$XDG_RUNTIME_DIR</c> / <c>$TMPDIR</c> / <c>$TMP</c> /
/// <c>$TEMP</c> / <c>/tmp</c> on Linux, including the Flatpak and Snap subfolders.
/// </summary>
public sealed class SystemDiscordIpcConnector(OsKind os, Func<string, string?> env) : IDiscordIpcConnector
{
    private static readonly TimeSpan PipeConnectTimeout = TimeSpan.FromMilliseconds(200);

    public static SystemDiscordIpcConnector ForThisMachine() =>
        new(OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux, Environment.GetEnvironmentVariable);

    public IReadOnlyList<string> Candidates()
    {
        var slots = Enumerable.Range(0, 10);
        if (os == OsKind.Windows) return slots.Select(i => $@"\\.\pipe\discord-ipc-{i}").ToList();
        var bases = new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" }
            .Select(env).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.TrimEnd('/'))
            .Append("/tmp").Distinct();
        // Flatpak and Snap builds of Discord put the socket in a per-app subdirectory.
        var dirs = bases.SelectMany(b => new[] { b, $"{b}/app/com.discordapp.Discord", $"{b}/snap.discord" }).Distinct().ToList();
        return slots.SelectMany(slot => dirs.Select(d => $"{d}/discord-ipc-{slot}")).ToList();
    }

    public async Task<Stream?> OpenAsync(CancellationToken ct = default)
    {
        var pipes = os == OsKind.Windows ? ExistingPipes() : null;
        foreach (var candidate in Candidates())
        {
            ct.ThrowIfCancellationRequested();
            if (pipes is not null && !pipes.Contains(candidate[(candidate.LastIndexOf('\\') + 1)..])) continue; // don't wait out the timeout on a pipe that isn't there
            var stream = os == OsKind.Windows ? await TryPipeAsync(candidate, ct).ConfigureAwait(false) : await TrySocketAsync(candidate, ct).ConfigureAwait(false);
            if (stream is not null) return stream;
        }
        return null;
    }

    /// <summary>The names of the Discord pipes that exist right now, or null when the pipe folder can't be listed (then every name is tried).</summary>
    private static HashSet<string>? ExistingPipes()
    {
        try
        {
            return Directory.GetFiles(@"\\.\pipe\", "discord-ipc-*").Select(p => p[(p.LastIndexOfAny(['\\', '/']) + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static async Task<Stream?> TryPipeAsync(string path, CancellationToken ct)
    {
        var pipe = new NamedPipeClientStream(".", path[@"\\.\pipe\".Length..], PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(PipeConnectTimeout, ct).ConfigureAwait(false);
            return pipe;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }

    private static async Task<Stream?> TrySocketAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) return null;
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception e) when (e is SocketException or IOException)
        {
            socket.Dispose();
            return null;
        }
    }
}
