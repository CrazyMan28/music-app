using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A real hub on a loopback port with real TLS, and a client that pins its certificate like the app does.</summary>
internal sealed class HubServerFixture : IDisposable
{
    public TempDir Dir { get; } = new();
    public HubHost Host { get; }
    public HttpClient Client { get; }

    public HubServerFixture(string name = "Test hub", Func<long>? now = null)
    {
        Host = new HubHost(new HubConfig(Dir.File("hub"), name, HubKind.Pc, Port: 0, BindHost: "127.0.0.1", DetectAddresses: _ => []), now);
        Host.Start();
        Client = ClientPinnedTo(Host.Fingerprint);
    }

    public string Base => $"https://127.0.0.1:{Host.Port}";
    public string BlobDir => Host.Config.BlobDirectory;

    public static HttpClient ClientPinnedTo(string fingerprint) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        SslOptions = { RemoteCertificateValidationCallback = PinnedTls.Validator(fingerprint) },
        ConnectTimeout = TimeSpan.FromSeconds(10),
    }) { Timeout = TimeSpan.FromSeconds(30) };

    public PairResponse Pair(string deviceName = "Test phone")
    {
        var link = Host.CreatePairingLink();
        var r = Post("/v1/pair", SyncJson.Print(new PairRequest(link.Token, deviceName, "test").ToJson()));
        if ((int)r.StatusCode != 200) throw new InvalidOperationException($"pairing failed: {r.StatusCode} {Text(r)}");
        return PairResponse.Parse(Text(r));
    }

    public HttpResponseMessage Send(HttpRequestMessage request, string? token = null)
    {
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return Client.Send(request);
    }

    public HttpResponseMessage Get(string path, string? token = null, IDictionary<string, string>? headers = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Base + path);
        foreach (var (k, v) in headers ?? new Dictionary<string, string>()) request.Headers.TryAddWithoutValidation(k, v);
        return Send(request, token);
    }

    public HttpResponseMessage Head(string path, string? token = null) => Send(new HttpRequestMessage(HttpMethod.Head, Base + path), token);

    public HttpResponseMessage Post(string path, string json, string? token = null) =>
        Send(new HttpRequestMessage(HttpMethod.Post, Base + path) { Content = new StringContent(json, Encoding.UTF8, "application/json") }, token);

    public HttpResponseMessage Put(string path, byte[] bytes, string? sha = "auto", string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Base + path) { Content = new ByteArrayContent(bytes) };
        if (sha == "auto") sha = Sha256(bytes);
        if (sha != null) request.Headers.TryAddWithoutValidation("X-Content-SHA256", sha);
        return Send(request, token);
    }

    public HttpResponseMessage Delete(string path, string? token = null) => Send(new HttpRequestMessage(HttpMethod.Delete, Base + path), token);

    public PushResponse Push(string token, params SyncRecord[] records)
    {
        var r = Post("/v1/changes", SyncJson.Print(new PushRequest(records).ToJson()), token);
        if ((int)r.StatusCode != 200) throw new InvalidOperationException($"push failed: {r.StatusCode} {Text(r)}");
        return PushResponse.Parse(Text(r));
    }

    public ChangesResponse Pull(string token, long since = 0) => ChangesResponse.Parse(Text(Get($"/v1/changes?since={since}", token)));

    public static SyncRecord SongRecord(string videoId, byte[]? bytes, long? at = null, bool deleted = false) => new(
        RecordTypes.Song, videoId, at ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "ignored", deleted,
        deleted ? [] : bytes == null ? new JsonObject { ["title"] = "Song" } : new JsonObject { ["title"] = "Song", ["audio"] = new SongAudio("m4a", bytes.Length, Sha256(bytes)).ToJson() });

    public static string Sha256(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    public static string Text(HttpResponseMessage r) => r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
    public static byte[] Bytes(HttpResponseMessage r) => r.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    public static string? Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var v) || r.Content.Headers.TryGetValues(name, out v) ? v.FirstOrDefault() : null;

    public void Dispose()
    {
        Client.Dispose();
        Host.Dispose();
        Dir.Dispose();
    }
}
