using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MusicApp.Core.Presence;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>
/// A Discord desktop client in memory, speaking the documented IPC framing: answers the handshake with
/// READY (or CLOSE when <see cref="RejectWith"/> is set) and every command with its nonce.
/// </summary>
public sealed class FakeDiscordServer : IDiscordIpcConnector
{
    private readonly ConcurrentBag<Stream> _connections = [];

    /// <summary>Whether Discord is "running"; when false, connecting finds nothing.</summary>
    public volatile bool Running = true;
    public string? RejectWith { get; set; }
    /// <summary>Stops answering commands (a hung Discord).</summary>
    public volatile bool Silent;
    /// <summary>Sends a PING before each answer.</summary>
    public bool PingFirst { get; set; }

    public BlockingCollection<JsonObject> Received { get; } = [];
    public ConcurrentQueue<JsonObject> Handshakes { get; } = new();
    public ConcurrentQueue<string> Pongs { get; } = new();
    public int Opens;

    public Task<Stream?> OpenAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref Opens);
        if (!Running) return Task.FromResult<Stream?>(null);
        var (client, server) = InMemoryDuplex.CreatePair();
        _connections.Add(server);
        _ = Task.Run(() => ServeAsync(server));
        return Task.FromResult<Stream?>(client);
    }

    /// <summary>Discord quits: every connection is closed.</summary>
    public void HangUpAll()
    {
        foreach (var c in _connections) c.Dispose();
        _connections.Clear();
    }

    public JsonObject NextReceived() =>
        Received.TryTake(out var body, TimeSpan.FromSeconds(10)) ? body : throw new TimeoutException("Discord received nothing.");

    private async Task ServeAsync(Stream ch)
    {
        try
        {
            var hello = await DiscordIpcFrames.ReadAsync(ch);
            if (hello.Opcode != DiscordIpcFrames.OpHandshake) throw new InvalidOperationException("expected a handshake");
            Handshakes.Enqueue(JsonNode.Parse(hello.Json)!.AsObject());
            if (RejectWith is { } reason)
            {
                await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpClose, new JsonObject { ["code"] = 4000, ["message"] = reason }.ToJsonString()));
                ch.Dispose();
                return;
            }
            var ready = new JsonObject
            {
                ["cmd"] = "DISPATCH",
                ["evt"] = "READY",
                ["data"] = new JsonObject { ["user"] = new JsonObject { ["username"] = "tester", ["global_name"] = "Tester" } },
            };
            await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpFrame, ready.ToJsonString()));
            while (true)
            {
                var frame = await DiscordIpcFrames.ReadAsync(ch);
                if (frame.Opcode == DiscordIpcFrames.OpPong)
                {
                    Pongs.Enqueue(frame.Json);
                    continue;
                }
                var body = JsonNode.Parse(frame.Json)!.AsObject();
                Received.Add(body);
                if (Silent) continue;
                if (PingFirst) await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpPing, "{\"ping\":1}"));
                // An unrelated event first: the client must wait for its own nonce.
                await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpFrame, new JsonObject { ["cmd"] = "DISPATCH", ["evt"] = "SOMETHING" }.ToJsonString()));
                var reply = new JsonObject { ["cmd"] = "SET_ACTIVITY", ["nonce"] = body["nonce"]!.GetValue<string>() };
                await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpFrame, reply.ToJsonString()));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // the client hung up
        }
    }
}
