using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;

namespace MusicApp.Core.Sync.Hub;

/// <summary>How long and how many: what keeps one device on the network from locking the others out.</summary>
internal sealed record HubServerLimits
{
    /// <summary>Connections that finished their TLS handshake and are being served.</summary>
    public int MaxConnections { get; init; } = 64;

    /// <summary>Connections one address may hold, handshaking or served (this computer's own client on 127.0.0.1 is exempt).</summary>
    public int MaxPerAddress { get; init; } = 16;

    /// <summary>Connections still in their TLS handshake, from everyone.</summary>
    public int MaxHandshakes { get; init; } = 128;

    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A request's head, and a kept-alive connection's wait for the next one.</summary>
    public TimeSpan HeadDeadline { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The whole body of a small request (pairing), however steadily it trickles.</summary>
    public TimeSpan SmallBodyDeadline { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The whole body of a push (at most 5 MB).</summary>
    public TimeSpan ChangesBodyDeadline { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Longest silence within an audio upload (large: no overall deadline, but it must keep moving).</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long stopping waits for requests in flight (an upload being moved into place).</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The hub's HTTPS API (HubServer.kt), served over TLS 1.2/1.3 with the hub's own certificate and
/// HTTP/1.1 only: <c>/v1/info</c>, <c>/v1/pair</c>, <c>/v1/changes</c>, <c>/v1/blobs/{name}</c> and
/// <c>/v1/devices/me</c>, with the same status codes, error codes and headers as the Kotlin relay, so
/// a phone cannot tell the two apart. There is no plaintext listener.
/// </summary>
public sealed class HubServer : IDisposable
{
    private const string ShaHeader = "X-Content-SHA256";
    private const long MaxSmallBody = 16L * 1024;
    private const int CopyBuffer = 64 * 1024;
    private const long MaxDrainBytes = 16L * 1024 * 1024;
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(10);

    private readonly HubStore _store;
    private readonly BlobStore _blobs;
    private readonly HubIdentity _identity;
    private readonly string _kind;
    private readonly Func<string> _name;
    private readonly int _port;
    private readonly string _bindHost;
    private readonly Func<long> _now;
    private readonly FailureRateLimiter _pairingLimiter;
    private readonly HubServerLimits _limits;
    private readonly SemaphoreSlim _connections;
    private readonly SemaphoreSlim _handshakes;
    private readonly Dictionary<string, int> _perAddress = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _stopping;
    private Task? _acceptLoop;
    private readonly HashSet<Task> _live = [];

    public HubServer(HubStore store, BlobStore blobs, HubIdentity identity, string kind, Func<string> name, int port,
        string bindHost = "0.0.0.0", Func<long>? now = null, FailureRateLimiter? pairingLimiter = null)
        : this(store, blobs, identity, kind, name, port, bindHost, now, pairingLimiter, null)
    {
    }

    internal HubServer(HubStore store, BlobStore blobs, HubIdentity identity, string kind, Func<string> name, int port,
        string bindHost, Func<long>? now, FailureRateLimiter? pairingLimiter, HubServerLimits? limits)
    {
        _limits = limits ?? new HubServerLimits();
        _connections = new SemaphoreSlim(_limits.MaxConnections, _limits.MaxConnections);
        _handshakes = new SemaphoreSlim(_limits.MaxHandshakes, _limits.MaxHandshakes);
        _store = store;
        _blobs = blobs;
        _identity = identity;
        _kind = kind;
        _name = name;
        _port = port;
        _bindHost = bindHost;
        _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _pairingLimiter = pairingLimiter ?? new FailureRateLimiter(now: _now);
    }

    /// <summary>Reclaim a song's audio when its delete is accepted (a relay); off where the audio store is someone's library.</summary>
    internal bool DeleteBlobsOfDeletedSongs { get; init; } = true;

    /// <summary>Runs an upload's final move into the audio store; null runs it directly.</summary>
    internal Func<string, Func<PutResult>, Task<PutResult>>? CommitBlob { get; init; }

    /// <summary>The port actually bound (differs from the requested one when that was 0).</summary>
    public int BoundPort => ((IPEndPoint)(_listener ?? throw new InvalidOperationException("The hub is not running")).LocalEndpoint).Port;

    public void Start()
    {
        lock (_lock)
        {
            if (_listener != null) throw new InvalidOperationException("The hub is already running");
            var address = _bindHost switch
            {
                "0.0.0.0" => IPAddress.Any,
                "::" => IPAddress.IPv6Any,
                "localhost" => IPAddress.Loopback,
                _ => IPAddress.Parse(_bindHost),
            };
            var listener = new TcpListener(address, _port);
            // Never share the port with another process (on Unix, leaving the default keeps SO_REUSEPORT off).
            if (OperatingSystem.IsWindows()) listener.ExclusiveAddressUse = true;
            listener.Start(backlog: 64);
            _listener = listener;
            _stopping = new CancellationTokenSource();
            _acceptLoop = AcceptLoopAsync(listener, _stopping.Token);
        }
    }

    public void Stop()
    {
        Task? loop;
        Task[] live;
        lock (_lock)
        {
            if (_listener == null) return;
            _stopping!.Cancel();
            _listener.Stop();
            _listener = null;
            loop = _acceptLoop;
            live = [.. _live];
        }
        // Requests in flight see the cancellation and end; one still writing (an upload waiting for the
        // library) finishes first, so nothing it uses is closed under it.
        bool finished;
        try { finished = Task.WaitAll([.. live, loop!], _limits.ShutdownTimeout); }
        catch (AggregateException) { finished = true; } // every task ended; their failures are observed here
        Drained = finished;
        if (finished) _stopping.Dispose();
    }

    /// <summary>False when <see cref="Stop"/> gave up waiting for a request: what it uses is then left open rather than closed under it.</summary>
    internal bool Drained { get; private set; } = true;

    public void Dispose()
    {
        Stop();
        if (!Drained) return;
        _connections.Dispose();
        _handshakes.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                if (stop.IsCancellationRequested) return;
                continue;
            }
            var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
            // One address gets a share, whether its connections are handshaking or being served, so a single
            // device cannot fill every slot; and a handshake that never finishes costs only a handshake slot.
            if (!EnterAddress(remote))
            {
                client.Dispose();
                continue;
            }
            if (!_handshakes.Wait(0))
            {
                LeaveAddress(remote);
                client.Dispose();
                continue;
            }
            var task = Task.Run(() => ServeConnectionAsync(client, remote, stop), CancellationToken.None);
            lock (_lock) _live.Add(task);
            _ = task.ContinueWith(t =>
            {
                lock (_lock) _live.Remove(t);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private bool EnterAddress(string remote)
    {
        // The computer hosting the hub syncs through 127.0.0.1, which no other device can use.
        if (remote is "127.0.0.1" or "::1" or "::ffff:127.0.0.1") return true;
        lock (_lock)
        {
            var held = _perAddress.GetValueOrDefault(remote);
            if (held >= _limits.MaxPerAddress) return false;
            _perAddress[remote] = held + 1;
            return true;
        }
    }

    private void LeaveAddress(string remote)
    {
        if (remote is "127.0.0.1" or "::1" or "::ffff:127.0.0.1") return;
        lock (_lock)
        {
            var held = _perAddress.GetValueOrDefault(remote) - 1;
            if (held <= 0) _perAddress.Remove(remote);
            else _perAddress[remote] = held;
        }
    }

    private async Task ServeConnectionAsync(TcpClient client, string remote, CancellationToken stop)
    {
        using var _ = client;
        var handshaking = true;
        var served = false;
        try
        {
            client.NoDelay = true;
            var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            await using var tlsScope = tls.ConfigureAwait(false);
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                handshake.CancelAfter(_limits.HandshakeTimeout);
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _identity.Certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                    ApplicationProtocols = [SslApplicationProtocol.Http11],
                }, handshake.Token).ConfigureAwait(false);
            }
            _handshakes.Release();
            handshaking = false;
            if (!_connections.Wait(0)) return; // too many at once; the client retries later
            served = true;
            var reader = new HttpReader(tls);
            while (!stop.IsCancellationRequested)
            {
                (string Method, string Target, string Version, Dictionary<string, string> Headers)? head;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    idle.CancelAfter(_limits.HeadDeadline);
                    head = await reader.ReadHeadAsync(idle.Token).ConfigureAwait(false);
                }
                if (head is not { } h) return;
                if (!await ServeRequestAsync(tls, reader, h.Method, h.Target, h.Version, h.Headers, remote, stop).ConfigureAwait(false)) return;
            }
        }
        catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // A client that went away, spoke something else or failed the handshake: nothing to do.
        }
        finally
        {
            if (handshaking) _handshakes.Release();
            if (served) _connections.Release();
            LeaveAddress(remote);
        }
    }

    /// <summary>Serves one request; false when the connection must close afterwards.</summary>
    private async Task<bool> ServeRequestAsync(Stream tls, HttpReader reader, string method, string target, string version,
        Dictionary<string, string> headers, string remote, CancellationToken stop)
    {
        var chunked = headers.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase);
        long? length = null;
        if (!chunked && headers.TryGetValue("Content-Length", out var cl))
        {
            if (!long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) throw new MalformedRequestException("Bad Content-Length");
            length = parsed;
        }
        var body = new BodyStream(reader, length, chunked);
        var keepAlive = version == "HTTP/1.1"
            ? !(headers.TryGetValue("Connection", out var c) && c.Contains("close", StringComparison.OrdinalIgnoreCase))
            : headers.TryGetValue("Connection", out var c10) && c10.Contains("keep-alive", StringComparison.OrdinalIgnoreCase);
        if (headers.TryGetValue("Expect", out var expect) && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase) && (chunked || length > 0))
        {
            await tls.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), stop).ConfigureAwait(false);
            await tls.FlushAsync(stop).ConfigureAwait(false);
        }

        var queryStart = target.IndexOf('?', StringComparison.Ordinal);
        var path = queryStart < 0 ? target : target[..queryStart];
        var query = ParseQuery(queryStart < 0 ? "" : target[(queryStart + 1)..]);
        var request = new HubRequest
        {
            Method = method, Path = path, Query = query, Headers = headers, Body = body, HasBody = chunked || length > 0,
            ContentLength = length, RemoteAddress = remote, KeepAlive = keepAlive,
        };

        HubResponse response;
        try
        {
            response = await RouteAsync(request, stop).ConfigureAwait(false);
        }
        catch (BadRequestException e)
        {
            response = HubResponse.Error(e.Status, e.Code, e.Message);
            if (e.Status == 408) response.Close = true; // the body is still trickling in: don't wait for it
        }
        catch (InvalidRecordException e)
        {
            response = HubResponse.Error(400, "invalid_record", e.Message);
        }
        catch (MalformedRequestException)
        {
            throw;
        }
        catch (Exception e) when (e is not OperationCanceledException and not IOException)
        {
            response = HubResponse.Error(500, "internal_error", "Something went wrong on the hub");
        }
        // The rest of the body is still on the wire: read it away (up to a limit) so the client sees the
        // answer rather than a reset, then decide whether the connection can carry another request.
        if (!body.Completed && !response.Close && !await DrainAsync(body, stop).ConfigureAwait(false)) response.Close = true;
        var close = response.Close || !keepAlive;
        await WriteResponseAsync(tls, response, headOnly: method == "HEAD", close, stop).ConfigureAwait(false);
        return !close;
    }

    private static async Task<bool> DrainAsync(BodyStream body, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(DrainTimeout);
        var buffer = new byte[CopyBuffer];
        long drained = 0;
        try
        {
            while (drained < MaxDrainBytes)
            {
                var read = await body.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
                if (read == 0) return true;
                drained += read;
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
        }
        return false;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            var key = Uri.UnescapeDataString((eq < 0 ? pair : pair[..eq]).Replace('+', ' '));
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            result.TryAdd(key, value);
        }
        return result;
    }

    private static async Task WriteResponseAsync(Stream tls, HubResponse response, bool headOnly, bool close, CancellationToken stop)
    {
        var head = new StringBuilder();
        head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {response.Status} {HubResponse.Reason(response.Status)}\r\n");
        foreach (var (k, v) in response.Headers) head.Append(CultureInfo.InvariantCulture, $"{k}: {v}\r\n");
        if (response.Status != 204) head.Append(CultureInfo.InvariantCulture, $"Content-Length: {response.BodyLength}\r\n");
        head.Append(close ? "Connection: close\r\n" : "Connection: keep-alive\r\n");
        head.Append("\r\n");
        await tls.WriteAsync(Encoding.Latin1.GetBytes(head.ToString()), stop).ConfigureAwait(false);
        if (!headOnly && response.Status != 204)
        {
            if (response.Body is { } bytes)
            {
                await tls.WriteAsync(bytes, stop).ConfigureAwait(false);
            }
            else if (response.FileBody is { } fileBody)
            {
                var input = new FileStream(fileBody.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, CopyBuffer, useAsync: true);
                await using (input.ConfigureAwait(false))
                {
                    input.Seek(fileBody.Offset, SeekOrigin.Begin);
                    var buffer = new byte[CopyBuffer];
                    var left = fileBody.Length;
                    while (left > 0)
                    {
                        var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), stop).ConfigureAwait(false);
                        if (read == 0) throw new IOException("The file shrank while it was being sent");
                        await tls.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
                        left -= read;
                    }
                }
            }
        }
        await tls.FlushAsync(stop).ConfigureAwait(false);
    }

    // ---- routes ----------------------------------------------------------------------------------------

    private async Task<HubResponse> RouteAsync(HubRequest request, CancellationToken stop)
    {
        var segments = request.Path.Split('/');
        var method = request.Method;
        var get = method is "GET" or "HEAD";
        switch (segments)
        {
            case ["", "v1", "info"] when get:
                return HubResponse.Json(200, new HubInfo(_store.HubId, _kind, _name(), SyncProtocol.Version, _now()).ToJson());
            case ["", "v1", "pair"] when method == "POST":
                return await PairAsync(request, stop).ConfigureAwait(false);
            case ["", "v1", "changes"] when get:
            {
                if (RequireDevice(request) is null) return Unauthorized();
                var since = request.Query.TryGetValue("since", out var s) && long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var sv) ? Math.Max(sv, 0) : 0;
                var limit = request.Query.TryGetValue("limit", out var l) && int.TryParse(l, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var lv) ? lv : SyncProtocol.MaxRecordsPerPull;
                return HubResponse.Json(200, _store.ChangesSince(since, limit).ToJson());
            }
            case ["", "v1", "changes"] when method == "POST":
            {
                if (RequireDevice(request) is not { } device) return Unauthorized();
                var text = await ReceiveBoundedTextAsync(request, SyncProtocol.MaxChangesBodyBytes, _limits.ChangesBodyDeadline, stop).ConfigureAwait(false);
                var push = ParseJson(text, PushRequest.Parse);
                return HubResponse.Json(200, ApplyPush(device, push.Records).ToJson());
            }
            case ["", "v1", "blobs", var raw] when get:
            {
                if (RequireDevice(request) is null) return Unauthorized();
                return ServeBlob(request, Uri.UnescapeDataString(raw));
            }
            case ["", "v1", "blobs", var raw] when method == "PUT":
            {
                if (RequireDevice(request) is null) return Unauthorized();
                return await ReceiveBlobAsync(request, Uri.UnescapeDataString(raw), stop).ConfigureAwait(false);
            }
            case ["", "v1", "devices", "me"] when method == "DELETE":
            {
                if (RequireDevice(request) is not { } device) return Unauthorized();
                _store.RevokeDevice(device.Id);
                return new HubResponse { Status = 204 };
            }
            default:
                return HubResponse.Error(404, "not_found", "No such endpoint");
        }
    }

    private async Task<HubResponse> PairAsync(HubRequest request, CancellationToken stop)
    {
        var client = request.RemoteAddress;
        if (_pairingLimiter.IsLimited(client))
        {
            var limited = HubResponse.Error(429, "rate_limited", "Too many failed attempts. Try again later.");
            limited.Headers["Retry-After"] = _pairingLimiter.RetryAfterSeconds(client).ToString(CultureInfo.InvariantCulture);
            return limited;
        }
        var text = await ReceiveBoundedTextAsync(request, MaxSmallBody, _limits.SmallBodyDeadline, stop).ConfigureAwait(false);
        var pair = ParseJson(text, PairRequest.Parse);
        var paired = _store.RedeemPairingToken(pair.Token, pair.DeviceName, pair.Platform);
        if (paired == null)
        {
            _pairingLimiter.RecordFailure(client);
            // Unknown, used and expired codes look identical on purpose.
            return HubResponse.Error(401, "invalid_code", "That pairing code is not valid. Generate a new one on the host.");
        }
        return HubResponse.Json(200, paired.ToJson());
    }

    /// <summary>Applies a push and works out which audio files the hub still lacks.</summary>
    private PushResponse ApplyPush(HubDevice device, IReadOnlyList<SyncRecord> records)
    {
        var results = _store.Push(device.Id, records);
        var needBlobs = new List<string>();
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            if (record.Type != RecordTypes.Song || results[i].Status != PushStatus.Accepted) continue;
            if (record.Deleted)
            {
                // The song is gone everywhere; reclaim its audio, whatever its extension. Not from a computer's
                // music folder: its own sync deletes the file when it applies the delete, unless it holds a newer version.
                if (DeleteBlobsOfDeletedSongs)
                    foreach (var name in BlobNamesForKey(record.Key)) _blobs.Delete(name);
                continue;
            }
            SongAudio? audio;
            try { audio = SongAudio.Of(record.Fields); }
            catch (FormatException) { continue; }
            if (audio == null) continue;
            string blobName;
            try { blobName = BlobNames.Of(record.Key, audio.Ext); }
            catch (ArgumentException) { continue; }
            if (_blobs.Sha256(blobName) != audio.Sha256.ToLowerInvariant() && !needBlobs.Contains(blobName)) needBlobs.Add(blobName);
        }
        return new PushResponse(results, needBlobs);
    }

    private IEnumerable<string> BlobNamesForKey(string videoId) =>
        Directory.EnumerateFiles(_blobs.Directory).Select(Path.GetFileName).OfType<string>()
            .Where(n => BlobNames.Parse(n) is { } p && p.VideoId == videoId).ToList();

    private HubResponse ServeBlob(HubRequest request, string name)
    {
        if (_blobs.FileFor(name) is not { } file || !File.Exists(file)) return HubResponse.Error(404, "not_found", "No such file");
        var sha = _blobs.Sha256(name) ?? "";
        var total = new FileInfo(file).Length;
        long offset = 0, count = total;
        var status = 200;
        if (request.Method == "GET" && request.Header("Range") is { } range && ParseRange(range, total) is { } r)
        {
            if (r.Start < 0) // unsatisfiable
            {
                var bad = HubResponse.Error(416, "range_not_satisfiable", "That range is not in the file");
                bad.Headers["Content-Range"] = $"bytes */{total}";
                return bad;
            }
            (offset, count, status) = (r.Start, r.End - r.Start + 1, 206);
        }
        var response = new HubResponse { Status = status, FileBody = (file, offset, count) };
        response.Headers["Content-Type"] = ContentTypeFor(name);
        response.Headers["Accept-Ranges"] = "bytes";
        response.Headers["ETag"] = $"\"{sha}\"";
        response.Headers[ShaHeader] = sha;
        if (status == 206) response.Headers["Content-Range"] = $"bytes {offset}-{offset + count - 1}/{total}";
        return response;
    }

    /// <summary>One byte range, (-1, -1) when unsatisfiable, or null to ignore the header (malformed or several ranges).</summary>
    internal static (long Start, long End)? ParseRange(string header, long total)
    {
        if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return null;
        var spec = header[6..].Trim();
        if (spec.Contains(',', StringComparison.Ordinal)) return null;
        var dash = spec.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0) return null;
        var first = spec[..dash].Trim();
        var last = spec[(dash + 1)..].Trim();
        const NumberStyles digits = NumberStyles.None;
        if (first.Length == 0)
        {
            if (!long.TryParse(last, digits, CultureInfo.InvariantCulture, out var suffix)) return null;
            if (suffix == 0 || total == 0) return (-1, -1);
            return (Math.Max(total - suffix, 0), total - 1);
        }
        if (!long.TryParse(first, digits, CultureInfo.InvariantCulture, out var start)) return null;
        long end = total - 1;
        if (last.Length > 0)
        {
            if (!long.TryParse(last, digits, CultureInfo.InvariantCulture, out end) || end < start) return null;
            end = Math.Min(end, total - 1);
        }
        return start >= total ? (-1, -1) : (start, end);
    }

    private async Task<HubResponse> ReceiveBlobAsync(HubRequest request, string name, CancellationToken stop)
    {
        using var upload = _blobs.BeginUpload(name);
        if (upload == null) return HubResponse.Error(400, "invalid_name", "Not a valid file name");
        var sha = request.Header(ShaHeader)?.Trim();
        if (sha == null || !BlobNames.IsValidSha256(sha.ToLowerInvariant()))
            return HubResponse.Error(400, "missing_hash", $"{ShaHeader} must be the file's SHA-256 in hex");
        if (request.ContentLength is not { } declared) return HubResponse.Error(411, "length_required", "Content-Length is required");
        if (declared > SyncProtocol.MaxBlobBytes) return HubResponse.Error(413, "too_large", "That file is larger than this hub accepts");
        var buffer = new byte[CopyBuffer];
        while (true)
        {
            int read;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                idle.CancelAfter(_limits.IdleTimeout);
                read = await request.Body.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
            }
            if (read == 0) break;
            if (!upload.Write(buffer, 0, read)) return HubResponse.Error(413, "too_large", "That file is larger than this hub accepts");
        }
        var committed = CommitBlob is { } guard
            ? await guard(name, () => upload.Commit(sha, declared)).ConfigureAwait(false)
            : upload.Commit(sha, declared);
        return committed switch
        {
            PutResult.Stored => new HubResponse { Status = 204 },
            PutResult.HashMismatch => HubResponse.Error(422, "hash_mismatch", "The upload does not match its SHA-256"),
            PutResult.Incomplete => HubResponse.Error(400, "incomplete", "The upload ended before Content-Length bytes arrived"),
            _ => HubResponse.Error(413, "too_large", "More data arrived than Content-Length announced"),
        };
    }

    // ---- plumbing ---------------------------------------------------------------------------------------

    private sealed class BadRequestException(int status, string code, string message) : Exception(message)
    {
        public int Status { get; } = status;
        public string Code { get; } = code;
    }

    private HubDevice? RequireDevice(HubRequest request)
    {
        var header = request.Header("Authorization");
        var token = header != null && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        return string.IsNullOrEmpty(token) ? null : _store.Authenticate(token);
    }

    private static HubResponse Unauthorized()
    {
        var r = HubResponse.Error(401, "unauthorized", "This device is not paired with the hub, or was removed from it");
        r.Headers["WWW-Authenticate"] = "Bearer";
        return r;
    }

    private static T ParseJson<T>(string text, Func<string, T> parse)
    {
        try
        {
            return parse(text);
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new BadRequestException(400, "invalid_json", "The request body is not valid");
        }
    }

    /// <summary>Reads a body of at most <paramref name="limit"/> bytes; anything longer is refused without being buffered.</summary>
    private static async Task<string> ReceiveBoundedTextAsync(HubRequest request, long limit, TimeSpan deadline, CancellationToken stop)
    {
        if ((request.ContentLength ?? 0) > limit) throw new BadRequestException(413, "too_large", "The request is too large");
        using var output = new MemoryStream();
        var buffer = new byte[8 * 1024];
        // One deadline for the whole body: a client trickling a byte at a time must not hold the connection for days.
        using var whole = CancellationTokenSource.CreateLinkedTokenSource(stop);
        whole.CancelAfter(deadline);
        while (true)
        {
            int read;
            try
            {
                read = await request.Body.ReadAsync(buffer, whole.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                throw new BadRequestException(408, "request_timeout", "The request took too long to arrive");
            }
            if (read == 0) break;
            if (output.Length + read > limit) throw new BadRequestException(413, "too_large", "The request is too large");
            output.Write(buffer, 0, read);
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(output.GetBuffer(), 0, (int)output.Length);
        }
        catch (DecoderFallbackException)
        {
            throw new BadRequestException(400, "invalid_json", "The request body is not valid");
        }
    }

    private static string ContentTypeFor(string name) => Path.GetExtension(name).TrimStart('.') switch
    {
        "m4a" or "mp4" => "audio/mp4",
        "webm" => "audio/webm",
        "opus" or "ogg" => "audio/ogg",
        "mp3" => "audio/mpeg",
        "aac" => "audio/aac",
        "flac" => "audio/flac",
        "wav" => "audio/wav",
        _ => "application/octet-stream",
    };
}
