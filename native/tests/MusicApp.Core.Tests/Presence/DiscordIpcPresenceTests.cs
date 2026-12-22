using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Presence;

/// <summary>
/// Ported from shared/src/desktopTest/.../presence/DiscordIpcTransportTest.kt and SystemIpcConnectorTest.kt:
/// the transport against a fake Discord speaking the documented framing, so the handshake and
/// SET_ACTIVITY payloads are checked end to end.
/// </summary>
public sealed class DiscordIpcPresenceTests : IAsyncDisposable
{
    private const string AppId = "1584451436337696870";
    private readonly FakeDiscordServer _discord = new();
    private readonly List<DiscordIpcPresence> _made = [];
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    public async ValueTask DisposeAsync()
    {
        foreach (var p in _made) await p.DisposeAsync();
    }

    private DiscordIpcPresence Presence(string appId = AppId, TimeSpan? replyTimeout = null)
    {
        var p = new DiscordIpcPresence(appId, _discord, processId: 4242, retryInterval: TimeSpan.FromMilliseconds(50), replyTimeout: replyTimeout ?? TimeSpan.FromSeconds(5));
        _made.Add(p);
        return p;
    }

    private static async Task<DiscordStatus> WaitFor(DiscordIpcPresence p, Func<DiscordStatus, bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (DateTime.UtcNow < deadline)
        {
            if (condition(p.Status)) return p.Status;
            await Task.Delay(10);
        }
        throw new TimeoutException($"Status stayed {p.Status}");
    }

    private static readonly ListeningActivity Song = new(
        "Blinding Lights", "by The Weeknd", "https://i.ytimg.com/vi/abc/hqdefault.jpg",
        DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_200_000), TrackKey: 1);

    [Fact]
    public async Task HandshakeThenListeningActivityThenClear()
    {
        var p = Presence();
        var statuses = new List<DiscordState>();
        p.StatusChanged += (_, s) => { lock (statuses) statuses.Add(s.State); };
        await p.ConnectAsync();
        var connected = await WaitFor(p, s => s.State == DiscordState.Connected);
        Assert.Equal("Tester", connected.UserName);
        Assert.Equal(AppId, Assert.Single(_discord.Handshakes)["client_id"]!.GetValue<string>());
        Assert.Equal(1, _discord.Handshakes.Single()["v"]!.GetValue<int>());
        Assert.Contains(DiscordState.Connecting, statuses);

        await p.SetActivityAsync(Song);
        var set = _discord.NextReceived();
        Assert.Equal("SET_ACTIVITY", set["cmd"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(set["nonce"]!.GetValue<string>()));
        var args = set["args"]!.AsObject();
        Assert.Equal(4242, args["pid"]!.GetValue<int>());
        var activity = args["activity"]!.AsObject();
        Assert.Equal(2, activity["type"]!.GetValue<int>()); // Listening
        Assert.Equal(2, activity["status_display_type"]!.GetValue<int>());
        Assert.Equal("Blinding Lights", activity["details"]!.GetValue<string>());
        Assert.Equal("by The Weeknd", activity["state"]!.GetValue<string>());
        Assert.Equal(1_700_000_000_000L, activity["timestamps"]!["start"]!.GetValue<long>());
        Assert.Equal(1_700_000_200_000L, activity["timestamps"]!["end"]!.GetValue<long>());
        Assert.Equal(Song.ArtworkUrl, activity["assets"]!["large_image"]!.GetValue<string>());
        Assert.Equal("musicapp_logo", activity["assets"]!["small_image"]!.GetValue<string>());
        Assert.False(activity["instance"]!.GetValue<bool>());

        await p.SetActivityAsync(Song with { Paused = true, ArtworkUrl = null, EndsAt = null });
        var paused = _discord.NextReceived()["args"]!["activity"]!.AsObject();
        Assert.Null(paused["timestamps"]);
        Assert.Equal("musicapp_logo", paused["assets"]!["large_image"]!.GetValue<string>());
        Assert.Null(paused["assets"]!["small_image"]);

        await p.ClearActivityAsync();
        var clear = _discord.NextReceived();
        Assert.Equal("SET_ACTIVITY", clear["cmd"]!.GetValue<string>());
        Assert.False(clear["args"]!.AsObject().ContainsKey("activity"));
        Assert.Equal(4242, clear["args"]!["pid"]!.GetValue<int>());

        await p.DisconnectAsync();
        Assert.Equal(DiscordState.Off, p.Status.State);
    }

    [Fact]
    public async Task DiscordNotRunningIsAStatusNotACrash()
    {
        _discord.Running = false;
        var p = Presence();
        await p.ConnectAsync();
        var status = await WaitFor(p, s => s.State == DiscordState.DiscordNotRunning);
        Assert.Contains("isn't running", status.Message);
        await p.SetActivityAsync(Song); // nothing to send to: simply returns
        await p.ClearActivityAsync();
        Assert.Empty(_discord.Received);
    }

    [Fact]
    public async Task ConnectsByItselfOnceDiscordStarts()
    {
        _discord.Running = false;
        var p = Presence();
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.DiscordNotRunning);
        _discord.Running = true;
        await WaitFor(p, s => s.State == DiscordState.Connected);
    }

    [Fact]
    public async Task ARejectedAppIdIsReported()
    {
        _discord.RejectWith = "Invalid Client ID";
        var p = Presence();
        await p.ConnectAsync();
        var status = await WaitFor(p, s => s.State == DiscordState.Problem);
        Assert.Contains("refused", status.Message);
        Assert.Contains("Invalid Client ID", status.Message);
    }

    [Fact]
    public async Task WithoutAnAppIdItNeverConnects()
    {
        var p = Presence(appId: "");
        await p.ConnectAsync();
        Assert.Equal(DiscordState.Problem, p.Status.State);
        await Task.Delay(200);
        Assert.Equal(0, _discord.Opens);
    }

    [Fact]
    public async Task PingsAreAnsweredWhileWaitingForTheReply()
    {
        _discord.PingFirst = true;
        var p = Presence();
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.Connected);
        await p.SetActivityAsync(Song).WaitAsync(Wait);
        for (var i = 0; i < 500 && _discord.Pongs.IsEmpty; i++) await Task.Delay(10); // the server reads it after replying
        Assert.Equal("{\"ping\":1}", Assert.Single(_discord.Pongs));
        Assert.Equal(DiscordState.Connected, p.Status.State);
    }

    [Fact]
    public async Task ADiscordThatStopsAnsweringCostsAReconnectNotAStall()
    {
        var p = Presence(replyTimeout: TimeSpan.FromMilliseconds(200));
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.Connected);
        var lost = new List<DiscordState>();
        p.StatusChanged += (_, s) => { lock (lost) lost.Add(s.State); };
        _discord.Silent = true;
        await p.SetActivityAsync(Song).WaitAsync(Wait);
        // The keeper may already have reconnected by now (the handshake still works): look at what happened.
        lock (lost) Assert.Contains(lost, s => s != DiscordState.Connected);
        _discord.Silent = false;
        await WaitFor(p, s => s.State == DiscordState.Connected);
        Assert.True(_discord.Handshakes.Count >= 2);
    }

    [Fact]
    public async Task WhenDiscordQuitsItReconnectsOnceDiscordIsBack()
    {
        var p = Presence();
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.Connected);
        _discord.Running = false;
        _discord.HangUpAll();
        await p.SetActivityAsync(Song).WaitAsync(Wait);
        var lost = await WaitFor(p, s => s.State != DiscordState.Connected);
        Assert.NotNull(lost.Message);
        _discord.Running = true;
        await WaitFor(p, s => s.State == DiscordState.Connected);
    }

    [Fact]
    public async Task AfterDisconnectItStaysOff()
    {
        var p = Presence();
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.Connected);
        await p.DisconnectAsync();
        var opens = _discord.Opens;
        await Task.Delay(300);
        Assert.Equal(opens, _discord.Opens);
        Assert.Equal(DiscordState.Off, p.Status.State);
    }

    [Fact]
    public async Task DisposeClearsWhatIsShowing()
    {
        var p = Presence();
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.Connected);
        await p.DisposeAsync();
        Assert.False(_discord.NextReceived()["args"]!.AsObject().ContainsKey("activity"));
    }

    [Fact]
    public void FramesAreOpcodeAndLengthLittleEndianThenUtf8Json()
    {
        var bytes = DiscordIpcFrames.Encode(DiscordIpcFrames.OpFrame, "{\"a\":\"é\"}");
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(bytes));
        Assert.Equal(10, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)));
        Assert.Equal("{\"a\":\"é\"}", Encoding.UTF8.GetString(bytes, 8, bytes.Length - 8));
    }

    [Fact]
    public async Task ReadingAFrameRoundTripsAndRejectsCorruptLengths()
    {
        var frame = await DiscordIpcFrames.ReadAsync(new MemoryStream(DiscordIpcFrames.Encode(3, "{}")));
        Assert.Equal(new DiscordIpcFrame(3, "{}"), frame);

        var corrupt = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(corrupt.AsSpan(4), DiscordIpcFrames.MaxPayload + 1);
        await Assert.ThrowsAnyAsync<IOException>(() => DiscordIpcFrames.ReadAsync(new MemoryStream(corrupt)));
        await Assert.ThrowsAnyAsync<IOException>(() => DiscordIpcFrames.ReadAsync(new MemoryStream([1, 0, 0])));
    }

    [Fact]
    public void WindowsUsesTheTenNamedPipes()
    {
        var c = new SystemDiscordIpcConnector(OsKind.Windows, _ => null).Candidates();
        Assert.Equal(10, c.Count);
        Assert.Equal(@"\\.\pipe\discord-ipc-0", c[0]);
        Assert.Equal(@"\\.\pipe\discord-ipc-9", c[^1]);
    }

    [Fact]
    public void LinuxLooksInTheRuntimeDirThenTmpIncludingFlatpakAndSnap()
    {
        var env = new Dictionary<string, string> { ["XDG_RUNTIME_DIR"] = "/run/user/1000", ["TMPDIR"] = " " };
        var c = new SystemDiscordIpcConnector(OsKind.Linux, k => env.GetValueOrDefault(k)).Candidates();
        Assert.Equal("/run/user/1000/discord-ipc-0", c[0]);
        Assert.Contains("/run/user/1000/app/com.discordapp.Discord/discord-ipc-0", c);
        Assert.Contains("/run/user/1000/snap.discord/discord-ipc-0", c);
        Assert.Contains("/tmp/discord-ipc-9", c);
        Assert.DoesNotContain(c, p => p.StartsWith(" "));
        Assert.Equal(c.Count, c.Distinct().Count());
    }

    [Fact]
    public async Task OnLinuxItConnectsToTheUnixSocket()
    {
        if (OperatingSystem.IsWindows()) return; // named pipes there; the candidates test covers the names
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "discord-ipc-0");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        var accept = listener.AcceptAsync();

        var connector = new SystemDiscordIpcConnector(OsKind.Linux, k => k == "XDG_RUNTIME_DIR" ? temp.Path : null);
        await using var stream = await connector.OpenAsync();
        Assert.NotNull(stream);
        using var server = await accept.WaitAsync(Wait);
        await stream!.WriteAsync(DiscordIpcFrames.Encode(0, "{}"));
        var buffer = new byte[10];
        await server.ReceiveAsync(buffer);
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(4)));
    }

    private sealed class SilentConnector : IDiscordIpcConnector
    {
        public Stream? ServerEnd;
        public Task<Stream?> OpenAsync(CancellationToken ct = default)
        {
            var (client, server) = InMemoryDuplex.CreatePair();
            ServerEnd = server;
            return Task.FromResult<Stream?>(client);
        }
    }

    [Fact]
    public async Task CancellingConnectDuringTheHandshakeClosesTheConnection()
    {
        var connector = new SilentConnector();
        await using var p = new DiscordIpcPresence(AppId, connector, 1, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.ConnectAsync(cts.Token));
        await DiscordIpcFrames.ReadAsync(connector.ServerEnd!); // the handshake did arrive
        Assert.Equal(0, await connector.ServerEnd!.ReadAsync(new byte[1]).AsTask().WaitAsync(Wait)); // then the client hung up
    }

    [Fact]
    public async Task DisposingFromABlockedUiThreadStillClearsAndClosesPromptly()
    {
        var p = Presence();
        await p.ConnectAsync();
        await WaitFor(p, s => s.State == DiscordState.Connected);

        // MusicApplication.OnShutdown waits on the GLib main thread, whose context can't run continuations.
        var (completed, elapsed) = BlockedUiThread.Wait(() => p.DisposeAsync().AsTask(), TimeSpan.FromSeconds(5));

        Assert.True(completed, "DisposeAsync never completed");
        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"took {elapsed}");
        Assert.Equal(DiscordState.Off, p.Status.State);
        Assert.False(_discord.NextReceived()["args"]!.AsObject().ContainsKey("activity")); // the clear did go out
    }
}
