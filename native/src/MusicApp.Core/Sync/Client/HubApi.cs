using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicApp.Core.Sync.Client;

/// <summary>The hub answered, but not with success. 401 means this device is not (or no longer) paired.</summary>
public sealed class HubApiException(int status, string? code, string message) : IOException(message)
{
    public int Status { get; } = status;
    public string? Code { get; } = code;
    public bool IsUnauthorized => Status == 401;
}

/// <summary>
/// Talks to one hub address over HTTPS, trusting exactly the certificate the device was paired with
/// (HubApi.kt). It has no logging, and the device token only ever travels in the Authorization header.
/// Every network failure, wrong certificate and timeout surfaces as an <see cref="IOException"/>.
/// </summary>
public sealed class HubApi : IDisposable
{
    public const string ShaHeader = "X-Content-SHA256";
    private const int CopyBuffer = 64 * 1024;

    private readonly HttpClient _http;
    private readonly string? _deviceToken;
    private readonly TimeSpan _readTimeout;

    public HubApi(string baseUrl, string fingerprint, string? deviceToken = null, TimeSpan? connectTimeout = null, TimeSpan? readTimeout = null)
    {
        BaseUrl = baseUrl.TrimEnd('/');
        _deviceToken = deviceToken;
        _readTimeout = readTimeout ?? TimeSpan.FromSeconds(60);
        _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(10),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            SslOptions = { RemoteCertificateValidationCallback = PinnedTls.Validator(fingerprint) },
        })
        {
            // Timeouts are per call and reset while bytes move (see Idle), so big files are fine.
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
    }

    public string BaseUrl { get; }

    public async Task<HubInfo> InfoAsync(CancellationToken ct = default) =>
        HubInfo.Parse(await SendForTextAsync(Request(HttpMethod.Get, "/v1/info", authenticated: false), ct).ConfigureAwait(false));

    public async Task<PairResponse> PairAsync(string token, string deviceName, string platform, CancellationToken ct = default) =>
        PairResponse.Parse(await SendForTextAsync(Json(Request(HttpMethod.Post, "/v1/pair", authenticated: false), new PairRequest(token, deviceName, platform).ToJson()), ct).ConfigureAwait(false));

    public async Task<ChangesResponse> ChangesAsync(long since, int limit = 500, CancellationToken ct = default) =>
        ChangesResponse.Parse(await SendForTextAsync(Request(HttpMethod.Get, $"/v1/changes?since={since}&limit={limit}"), ct).ConfigureAwait(false));

    public async Task<PushResponse> PushAsync(IReadOnlyList<SyncRecord> records, CancellationToken ct = default) =>
        PushResponse.Parse(await SendForTextAsync(Json(Request(HttpMethod.Post, "/v1/changes"), new PushRequest(records).ToJson()), ct).ConfigureAwait(false));

    /// <summary>The hub's SHA-256 of a stored file, or null when it has no such file.</summary>
    public async Task<string?> BlobHashAsync(string name, CancellationToken ct = default)
    {
        using var idle = new Idle(_readTimeout, ct);
        using var response = await SendAsync(Request(HttpMethod.Head, "/v1/blobs/" + name), idle, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, idle, ct).ConfigureAwait(false);
        return response.Headers.TryGetValues(ShaHeader, out var v) ? v.FirstOrDefault() : null;
    }

    public async Task UploadBlobAsync(string name, string file, string sha256, CancellationToken ct = default)
    {
        using var idle = new Idle(_readTimeout, ct);
        var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBuffer, useAsync: true);
        await using (input.ConfigureAwait(false))
        {
            var request = Request(HttpMethod.Put, "/v1/blobs/" + name);
            request.Headers.TryAddWithoutValidation(ShaHeader, sha256);
            request.Content = new StreamContent(new ProgressStream(input, idle), CopyBuffer);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            request.Content.Headers.ContentLength = input.Length;
            using var response = await SendAsync(request, idle, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, idle, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Downloads <paramref name="name"/> into <paramref name="partFile"/>, resuming from what an earlier
    /// attempt wrote, and returns it once verified against <paramref name="expectedSha256"/>. A mismatch
    /// (or a partial file the hub cannot resume) deletes the partial file so the next attempt starts clean.
    /// </summary>
    public async Task<string> DownloadBlobAsync(string name, string partFile, string expectedSha256, Action<long>? onProgress = null, CancellationToken ct = default)
    {
        using var idle = new Idle(_readTimeout, ct);
        var resumeFrom = File.Exists(partFile) ? new FileInfo(partFile).Length : 0L;
        var request = Request(HttpMethod.Get, "/v1/blobs/" + name);
        if (resumeFrom > 0) request.Headers.Range = new RangeHeaderValue(resumeFrom, null);
        using (var response = await SendAsync(request, idle, ct).ConfigureAwait(false))
        {
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                File.Delete(partFile); // our partial file is not a prefix of anything; start over
                throw new IOException("Resume failed; will retry from the start");
            }
            if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, idle, ct).ConfigureAwait(false);
            // The hub ignored the Range header and sent everything: overwrite instead of appending.
            if (response.StatusCode == HttpStatusCode.OK) resumeFrom = 0;
            try
            {
                var body = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                await using (body.ConfigureAwait(false))
                {
                    var output = new FileStream(partFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, CopyBuffer, useAsync: true);
                    await using (output.ConfigureAwait(false))
                    {
                        if (resumeFrom == 0) output.SetLength(0);
                        output.Seek(resumeFrom, SeekOrigin.Begin);
                        var buffer = new byte[CopyBuffer];
                        while (true)
                        {
                            var read = await body.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                            if (read == 0) break;
                            idle.Touch();
                            await output.WriteAsync(buffer.AsMemory(0, read), idle.Token).ConfigureAwait(false);
                            onProgress?.Invoke(output.Position);
                        }
                    }
                }
            }
            catch (Exception e) when (Translate(e, idle, ct) is { } io)
            {
                throw io;
            }
        }
        var actual = Sha256Of(partFile);
        if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(partFile);
            throw new IOException($"The downloaded file for {name} is corrupt (hash mismatch)");
        }
        return partFile;
    }

    /// <summary>Unpairs this device on the hub. Already removed (401) is not an error.</summary>
    public async Task RemoveThisDeviceAsync(CancellationToken ct = default)
    {
        using var idle = new Idle(_readTimeout, ct);
        using var response = await SendAsync(Request(HttpMethod.Delete, "/v1/devices/me"), idle, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Unauthorized)
            throw await ToExceptionAsync(response, idle, ct).ConfigureAwait(false);
    }

    public static string Sha256Of(string file)
    {
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, CopyBuffer);
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }

    public void Dispose() => _http.Dispose();

    // ---- plumbing ---------------------------------------------------------------------------------------

    private HttpRequestMessage Request(HttpMethod method, string path, bool authenticated = true)
    {
        var request = new HttpRequestMessage(method, BaseUrl + path) { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
        if (authenticated)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _deviceToken ?? throw new InvalidOperationException("This call needs a paired device"));
        return request;
    }

    private static HttpRequestMessage Json(HttpRequestMessage request, System.Text.Json.Nodes.JsonObject body)
    {
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(SyncJson.Print(body)));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return request;
    }

    private async Task<string> SendForTextAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var idle = new Idle(_readTimeout, ct);
        using var response = await SendAsync(request, idle, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, idle, ct).ConfigureAwait(false);
        try
        {
            return await response.Content.ReadAsStringAsync(idle.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (Translate(e, idle, ct) is { } io)
        {
            throw io;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Idle idle, CancellationToken ct)
    {
        try
        {
            using (request)
                return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (Translate(e, idle, ct) is { } io)
        {
            throw io;
        }
    }

    /// <summary>Network failures become IOException; the caller's own cancellation stays a cancellation.</summary>
    private static IOException? Translate(Exception e, Idle idle, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;
        return e switch
        {
            IOException => null, // already one
            HttpRequestException h => new IOException(h.Message, h),
            OperationCanceledException when idle.Token.IsCancellationRequested => new IOException("The hub did not answer in time", e),
            _ => null,
        };
    }

    private static async Task<HubApiException> ToExceptionAsync(HttpResponseMessage response, Idle idle, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        string text;
        try { text = await response.Content.ReadAsStringAsync(idle.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { text = ""; }
        ApiError? error = null;
        try { error = ApiError.Parse(text); }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException) { }
        return new HubApiException(status, error?.Error, error?.Message ?? $"The hub answered HTTP {status}");
    }

    /// <summary>A timeout that restarts whenever bytes move, linked to the caller's token.</summary>
    private sealed class Idle : IDisposable
    {
        private readonly CancellationTokenSource _cts;
        private readonly TimeSpan _timeout;

        public Idle(TimeSpan timeout, CancellationToken ct)
        {
            _timeout = timeout;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _cts.CancelAfter(timeout);
        }

        public CancellationToken Token => _cts.Token;

        public void Touch()
        {
            try { _cts.CancelAfter(_timeout); } catch (ObjectDisposedException) { }
        }

        public void Dispose() => _cts.Dispose();
    }

    /// <summary>Restarts the idle timeout as an upload is read.</summary>
    private sealed class ProgressStream(Stream inner, Idle idle) : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            idle.Touch();
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            idle.Touch();
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
