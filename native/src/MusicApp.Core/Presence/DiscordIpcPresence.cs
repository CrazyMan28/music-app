using System.Text.Json;
using System.Text.Json.Nodes;

namespace MusicApp.Core.Presence;

/// <summary>
/// Rich Presence through the Discord desktop client's local IPC socket, ported from
/// shared/src/desktopMain/.../presence/DiscordIpcTransport.kt. Nothing to sign in to: when Discord runs on
/// this computer it shows "Listening to &lt;song&gt;"; when not, this quietly retries every
/// <c>retryInterval</c>. All socket work is one request at a time (a Windows named pipe cannot be read and
/// written concurrently), and a Discord that stops answering within <c>replyTimeout</c> costs a reconnect,
/// never a stalled caller. Never throws for a Discord problem: see <see cref="Status"/>.
/// </summary>
public sealed class DiscordIpcPresence : IDiscordPresence
{
    /// <summary>The Rich Presence art asset uploaded in the Developer Portal (docs/discord-setup.md).</summary>
    public const string LogoAsset = "musicapp_logo";
    private const int ActivityListening = 2;
    private const int StatusDisplayDetails = 2;
    private const int MaxFramesPerReply = 8;
    private const int MaxButtonUrl = 512;
    private const string ListenLabel = "Listen on YouTube Music";
    private static readonly TimeSpan ShutdownWait = TimeSpan.FromMilliseconds(1500);

    private readonly string _appId;
    private readonly DiscordAssets _assets;
    private readonly IDiscordIpcConnector _connector;
    private readonly int _processId;
    private readonly TimeSpan _retryInterval;
    private readonly TimeSpan _replyTimeout;
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly Lock _gate = new();

    private Stream? _channel;
    private volatile bool _wanted;
    private CancellationTokenSource? _keeper;
    private DiscordStatus _status = new(DiscordState.Off);

    /// <summary>Talks to the Discord app on this machine as <paramref name="applicationId"/>.</summary>
    public DiscordIpcPresence(string applicationId)
        : this(applicationId, SystemDiscordIpcConnector.ForThisMachine(), Environment.ProcessId, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5)) { }

    public DiscordIpcPresence(string applicationId, IDiscordIpcConnector connector, int processId, TimeSpan retryInterval, TimeSpan replyTimeout, DiscordAssets? assets = null)
    {
        _assets = assets ?? new DiscordAssets();
        _appId = applicationId;
        _connector = connector;
        _processId = processId;
        _retryInterval = retryInterval;
        _replyTimeout = replyTimeout;
    }

    public event EventHandler<DiscordStatus>? StatusChanged;

    public DiscordStatus Status { get { lock (_gate) return _status; } }

    /// <summary>Connects now if Discord is running, and keeps reconnecting in the background until <see cref="DisconnectAsync"/>.</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_appId))
        {
            SetStatus(new DiscordStatus(DiscordState.Problem, Message: "This build has no Discord App ID."));
            return;
        }
        _wanted = true;
        await _io.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_wanted && _channel is null) await OpenAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _io.Release();
        }
        lock (_gate)
        {
            if (!_wanted || _keeper is not null) return;
            _keeper = new CancellationTokenSource();
            var token = _keeper.Token;
            _ = Task.Run(() => KeepConnectedAsync(token), CancellationToken.None);
        }
    }

    public Task SetActivityAsync(ListeningActivity activity, CancellationToken ct = default) => RequestAsync(SetActivityPayload(activity), ct);

    public Task ClearActivityAsync(CancellationToken ct = default) => RequestAsync(ClearPayload(), ct);

    public async Task DisconnectAsync()
    {
        _wanted = false;
        CancellationTokenSource? keeper;
        lock (_gate)
        {
            keeper = _keeper;
            _keeper = null;
        }
        if (keeper is not null)
        {
            await keeper.CancelAsync().ConfigureAwait(false);
            keeper.Dispose();
        }
        await _io.WaitAsync().ConfigureAwait(false);
        try
        {
            await DropAsync().ConfigureAwait(false);
        }
        finally
        {
            _io.Release();
        }
        if (!string.IsNullOrWhiteSpace(_appId)) SetStatus(new DiscordStatus(DiscordState.Off));
    }

    /// <summary>App exit: clears what is showing and closes, waiting at most 1.5 s for a hung Discord.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await ClearActivityAsync().WaitAsync(ShutdownWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Discord also clears the presence once our process is gone.
        }
        try
        {
            await DisconnectAsync().WaitAsync(ShutdownWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _channel?.Dispose(); // stuck on a hung Discord: close the socket under it
        }
    }

    private async Task KeepConnectedAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(_retryInterval, token).ConfigureAwait(false);
                await _io.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (_wanted && _channel is null) await OpenAsync(token).ConfigureAwait(false);
                }
                finally
                {
                    _io.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // disconnected
        }
    }

    /// <summary>Opens and handshakes. Call holding <see cref="_io"/>.</summary>
    private async Task OpenAsync(CancellationToken ct)
    {
        var state = Status.State;
        if (state is not (DiscordState.Problem or DiscordState.DiscordNotRunning)) SetStatus(new DiscordStatus(DiscordState.Connecting));

        Stream? ch;
        try
        {
            ch = await _connector.OpenAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ch = null;
        }
        if (ch is null)
        {
            SetStatus(new DiscordStatus(DiscordState.DiscordNotRunning, Message: "Discord isn't running on this computer. Open Discord and this connects by itself."));
            return;
        }

        try
        {
            var hello = new JsonObject { ["v"] = 1, ["client_id"] = _appId };
            await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpHandshake, hello.ToJsonString()), ct).ConfigureAwait(false);
            await ch.FlushAsync(ct).ConfigureAwait(false);
            var frame = await ReadGuardedAsync(ch, ct).ConfigureAwait(false);
            var body = Parse(frame.Json);
            if (frame.Opcode == DiscordIpcFrames.OpClose)
            {
                await ch.DisposeAsync().ConfigureAwait(false);
                var reason = Str(body, "message") ?? "unknown reason";
                SetStatus(new DiscordStatus(DiscordState.Problem, Message: $"Discord refused the connection ({reason}). Check the Discord App ID."));
            }
            else if (Str(body, "evt") == "READY")
            {
                _channel = ch;
                SetStatus(new DiscordStatus(DiscordState.Connected, UserName(body)));
            }
            else
            {
                await ch.DisposeAsync().ConfigureAwait(false);
                SetStatus(new DiscordStatus(DiscordState.Problem, Message: "Discord answered in a way this app doesn't understand."));
            }
        }
        catch (Exception e)
        {
            await ch.DisposeAsync().ConfigureAwait(false);
            if (e is OperationCanceledException) throw;
            SetStatus(new DiscordStatus(DiscordState.Problem, Message: "Couldn't talk to Discord. Retrying…"));
        }
    }

    /// <summary>Sends one command and waits for its answer. Not connected means there is nothing to update.</summary>
    private async Task RequestAsync(JsonObject payload, CancellationToken ct)
    {
        await _io.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ch = _channel;
            if (ch is null) return;
            var nonce = Str(payload, "nonce");
            try
            {
                await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpFrame, payload.ToJsonString()), ct).ConfigureAwait(false);
                await ch.FlushAsync(ct).ConfigureAwait(false);
                for (var i = 0; i < MaxFramesPerReply; i++)
                {
                    var frame = await ReadGuardedAsync(ch, ct).ConfigureAwait(false);
                    switch (frame.Opcode)
                    {
                        case DiscordIpcFrames.OpPing:
                            await ch.WriteAsync(DiscordIpcFrames.Encode(DiscordIpcFrames.OpPong, frame.Json), ct).ConfigureAwait(false);
                            await ch.FlushAsync(ct).ConfigureAwait(false);
                            break;
                        case DiscordIpcFrames.OpClose:
                            throw new IOException("Discord closed the connection");
                        case DiscordIpcFrames.OpFrame when Str(Parse(frame.Json), "nonce") == nonce:
                            return; // an ERROR reply is Discord rejecting this one update; the connection is fine
                    }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or TimeoutException)
            {
                await DropAsync().ConfigureAwait(false);
                if (_wanted) SetStatus(new DiscordStatus(DiscordState.Problem, Message: "Lost the connection to Discord. Reconnecting…"));
            }
        }
        finally
        {
            _io.Release();
        }
    }

    /// <summary>Reads one frame; when Discord doesn't answer within the reply timeout it is a <see cref="TimeoutException"/>.</summary>
    private async Task<DiscordIpcFrame> ReadGuardedAsync(Stream ch, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_replyTimeout);
        try
        {
            return await DiscordIpcFrames.ReadAsync(ch, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Discord stopped answering.");
        }
    }

    private async Task DropAsync()
    {
        var ch = _channel;
        _channel = null;
        if (ch is not null)
        {
            try { await ch.DisposeAsync().ConfigureAwait(false); } catch (IOException) { }
        }
    }

    private void SetStatus(DiscordStatus status)
    {
        lock (_gate)
        {
            if (_status == status) return;
            _status = status;
        }
        StatusChanged?.Invoke(this, status);
    }

    private JsonObject SetActivityPayload(ListeningActivity a)
    {
        var assets = new JsonObject
        {
            ["large_image"] = a.ArtworkUrl ?? _assets.Logo,
            ["large_text"] = a.Title,
        };
        // The small picture shows the state: an uploaded play/pause icon, or the logo beside the cover.
        var stateIcon = a.Paused ? _assets.Paused : _assets.Playing;
        var small = stateIcon ?? (a.ArtworkUrl is not null ? _assets.Logo : null);
        if (small is not null)
        {
            assets["small_image"] = small;
            assets["small_text"] = a.Paused ? "Paused" : "Playing on MusicApp";
        }
        var activity = new JsonObject
        {
            ["type"] = ActivityListening,
            // The member list then reads "Listening to <song>" rather than "Listening to MusicApp".
            ["status_display_type"] = StatusDisplayDetails,
            ["details"] = a.Title,
            ["state"] = a.Artist,
        };
        if (!a.Paused)
        {
            var timestamps = new JsonObject { ["start"] = a.StartedAt.ToUnixTimeMilliseconds() };
            if (a.EndsAt is { } end) timestamps["end"] = end.ToUnixTimeMilliseconds();
            activity["timestamps"] = timestamps;
        }
        activity["assets"] = assets;
        if (a.ListenUrl is { Length: <= MaxButtonUrl } url && url.StartsWith("https://", StringComparison.Ordinal))
        {
            // Discord allows two buttons (label ≤ 32 characters, url ≤ 512); others see them, you don't.
            activity["buttons"] = new JsonArray(new JsonObject { ["label"] = ListenLabel, ["url"] = url });
        }
        activity["instance"] = false;
        return new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new JsonObject { ["pid"] = _processId, ["activity"] = activity },
            ["nonce"] = Guid.NewGuid().ToString(),
        };
    }

    /// <summary>SET_ACTIVITY without an activity clears it.</summary>
    private JsonObject ClearPayload() => new()
    {
        ["cmd"] = "SET_ACTIVITY",
        ["args"] = new JsonObject { ["pid"] = _processId },
        ["nonce"] = Guid.NewGuid().ToString(),
    };

    private static JsonObject? Parse(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static string? Str(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? UserName(JsonObject? ready)
    {
        var user = ready?["data"]?["user"] as JsonObject;
        var global = Str(user, "global_name");
        return !string.IsNullOrWhiteSpace(global) ? global : Str(user, "username");
    }
}
