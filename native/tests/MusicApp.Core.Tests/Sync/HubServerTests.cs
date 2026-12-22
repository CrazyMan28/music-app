using System.Net.Sockets;
using System.Text;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Hub;
using static MusicApp.Core.Tests.Sync.HubServerFixture;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A port of relay/src/test/.../HubServerTest.kt against the C# hub.</summary>
public sealed class HubServerTests : IDisposable
{
    private readonly HubServerFixture _s = new();

    public void Dispose() => _s.Dispose();

    private const string Name = "dQw4w9WgXcQ.m4a";

    // ---- security ----------------------------------------------------------------------------------

    [Fact]
    public void Info_needs_no_credentials_and_describes_the_hub()
    {
        var r = _s.Get("/v1/info");
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("application/json", r.Content.Headers.ContentType?.MediaType);
        var info = HubInfo.Parse(Text(r));
        Assert.Equal(_s.Host.HubId, info.HubId);
        Assert.Equal(HubKind.Pc, info.Kind);
        Assert.Equal("Test hub", info.Name);
        Assert.Equal(SyncProtocol.Version, info.Protocol);
        Assert.InRange(Math.Abs(info.ServerTime - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), 0, 60_000);
    }

    [Fact]
    public void A_client_that_pinned_a_different_certificate_cannot_talk_to_the_hub()
    {
        using var other = HubIdentity.Generate();
        using var wrong = ClientPinnedTo(other.Fingerprint);
        Assert.Throws<HttpRequestException>(() => wrong.Send(new HttpRequestMessage(HttpMethod.Get, _s.Base + "/v1/info")));
        // The hub keeps serving the right clients afterwards.
        Assert.Equal(200, (int)_s.Get("/v1/info").StatusCode);
    }

    [Fact]
    public void There_is_no_plaintext_listener()
    {
        using var plain = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };
        Assert.ThrowsAny<Exception>(() => plain.Send(new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_s.Host.Port}/v1/info")));
        Assert.Equal(200, (int)_s.Get("/v1/info").StatusCode);
    }

    [Fact]
    public void Everything_except_info_and_pairing_needs_a_device_token()
    {
        foreach (var r in new[]
                 {
                     _s.Get("/v1/changes"), _s.Post("/v1/changes", """{"records":[]}"""), _s.Get("/v1/blobs/" + Name), _s.Head("/v1/blobs/" + Name),
                     _s.Put("/v1/blobs/" + Name, "x"u8.ToArray()), _s.Delete("/v1/devices/me"),
                 })
        {
            Assert.Equal(401, (int)r.StatusCode);
            Assert.Equal("Bearer", r.Headers.WwwAuthenticate.ToString());
        }
    }

    [Fact]
    public void A_wrong_malformed_or_empty_token_or_one_in_the_url_is_refused()
    {
        var real = _s.Pair().DeviceToken;
        foreach (var bad in new[] { "", "garbage", "Bearer " + real + "x", "Bearer " + real[..^1], "Basic " + real, "Bearer " })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, _s.Base + "/v1/changes");
            request.Headers.TryAddWithoutValidation("Authorization", bad);
            Assert.Equal(401, (int)_s.Client.Send(request).StatusCode);
        }
        Assert.Equal(401, (int)_s.Get("/v1/changes?token=" + real).StatusCode);
        Assert.Equal(401, (int)_s.Get($"/v1/changes?access_token={real}&Authorization={real}").StatusCode);
        Assert.Equal(200, (int)_s.Get("/v1/changes", real).StatusCode);
        var lower = new HttpRequestMessage(HttpMethod.Get, _s.Base + "/v1/changes");
        lower.Headers.TryAddWithoutValidation("Authorization", "bearer " + real);
        Assert.Equal(200, (int)_s.Client.Send(lower).StatusCode);
    }

    [Fact]
    public void Revoked_devices_are_locked_out_and_a_device_can_remove_itself()
    {
        var a = _s.Pair("A");
        var b = _s.Pair("B");
        _s.Host.Revoke(a.DeviceId);
        Assert.Equal(401, (int)_s.Get("/v1/changes", a.DeviceToken).StatusCode);
        Assert.Equal(204, (int)_s.Delete("/v1/devices/me", b.DeviceToken).StatusCode);
        Assert.Equal(401, (int)_s.Get("/v1/changes", b.DeviceToken).StatusCode);
        Assert.All(_s.Host.Devices(), d => Assert.True(d.IsRevoked));
    }

    [Fact]
    public void Error_responses_do_not_leak_internals_and_unknown_routes_are_404()
    {
        var token = _s.Pair().DeviceToken;
        var r = _s.Post("/v1/changes", "{ this is not json", token);
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal("invalid_json", ApiError.Parse(Text(r)).Error);
        Assert.DoesNotContain("Exception", Text(r), StringComparison.Ordinal);
        Assert.Equal(404, (int)_s.Get("/v2/nothing", token).StatusCode);
        Assert.Equal(404, (int)_s.Get("/", token).StatusCode);
    }

    // ---- pairing -----------------------------------------------------------------------------------

    [Fact]
    public void Pairing_from_a_link_yields_a_working_device_token()
    {
        var link = _s.Host.CreatePairingLink();
        Assert.Equal(_s.Host.Fingerprint, link.Fingerprint);
        Assert.Equal(_s.Host.HubId, link.HubId);
        Assert.Equal([$"127.0.0.1:{_s.Host.Port}"], link.Addresses.Select(a => a.ToString()));
        var r = _s.Post("/v1/pair", SyncJson.Print(new PairRequest(link.Token, "Pixel", "android").ToJson()));
        Assert.Equal(200, (int)r.StatusCode);
        var paired = PairResponse.Parse(Text(r));
        Assert.Equal(_s.Host.HubId, paired.HubId);
        Assert.Equal("Test hub", paired.HubName);
        Assert.Equal(200, (int)_s.Get("/v1/changes", paired.DeviceToken).StatusCode);
        Assert.Equal("Pixel", Assert.Single(_s.Host.Devices()).Name);
        Assert.DoesNotContain(link.Token, Text(r), StringComparison.Ordinal);
    }

    [Fact]
    public void A_code_works_once_and_unknown_used_and_expired_codes_look_the_same()
    {
        var used = _s.Host.CreatePairingLink().Token;
        Assert.Equal(200, (int)_s.Post("/v1/pair", SyncJson.Print(new PairRequest(used, "A", "test").ToJson())).StatusCode);
        var expired = _s.Host.Store.CreatePairingToken(ttlMs: -1);
        var responses = new[] { used, expired, "never-issued-code-1234" }.Select(t => _s.Post("/v1/pair", SyncJson.Print(new PairRequest(t, "B", "test").ToJson()))).ToList();
        Assert.All(responses, r => Assert.Equal(401, (int)r.StatusCode));
        Assert.Single(responses.Select(Text).Distinct());
    }

    [Fact]
    public void Repeated_failures_are_rate_limited_even_for_a_correct_code()
    {
        var bad = SyncJson.Print(new PairRequest("wrong-code-wrong-code", "Attacker", "test").ToJson());
        for (var i = 0; i < 10; i++) Assert.Equal(401, (int)_s.Post("/v1/pair", bad).StatusCode);
        var limited = _s.Post("/v1/pair", bad);
        Assert.Equal(429, (int)limited.StatusCode);
        Assert.True(long.Parse(Header(limited, "Retry-After")!, System.Globalization.CultureInfo.InvariantCulture) > 0);
        var good = _s.Host.CreatePairingLink().Token;
        Assert.Equal(429, (int)_s.Post("/v1/pair", SyncJson.Print(new PairRequest(good, "Me", "test").ToJson())).StatusCode);
        Assert.Empty(_s.Host.Devices());
    }

    [Fact]
    public void Successful_pairings_never_count_against_the_limit_and_malformed_requests_are_rejected()
    {
        for (var i = 0; i < 12; i++) _s.Pair("Device " + i);
        Assert.Equal(12, _s.Host.Devices().Count);
        Assert.Equal(400, (int)_s.Post("/v1/pair", "not json").StatusCode);
        Assert.Equal(400, (int)_s.Post("/v1/pair", """{"token":"x"}""").StatusCode);
        Assert.Equal(413, (int)_s.Post("/v1/pair", $$"""{"token":"{{new string('x', 100_000)}}","deviceName":"d","platform":"p"}""").StatusCode);
    }

    // ---- records -------------------------------------------------------------------------------------

    [Fact]
    public void Records_pushed_by_one_device_are_pulled_by_another_and_paging_resumes()
    {
        var phone = _s.Pair("Phone").DeviceToken;
        var laptop = _s.Pair("Laptop").DeviceToken;
        Assert.Equal(PushStatus.Accepted, _s.Push(phone, SongRecord("aaaaaaaaaaa", null)).Results.Single().Status);
        var pulled = _s.Pull(laptop);
        Assert.Equal(["aaaaaaaaaaa"], pulled.Records.Select(r => r.Key));
        Assert.Equal(_s.Host.Devices().First(d => d.Name == "Phone").Id, pulled.Records[0].DeviceId);

        _s.Push(phone, Enumerable.Range(1, 5).Select(i => SongRecord(("video" + i).PadRight(11, 'x'), null)).ToArray());
        var first = ChangesResponse.Parse(Text(_s.Get($"/v1/changes?since={pulled.NextSeq}&limit=2", laptop)));
        Assert.Equal(2, first.Records.Count);
        Assert.True(first.HasMore);
        var rest = _s.Pull(laptop, first.NextSeq);
        Assert.Equal(3, rest.Records.Count);
        Assert.False(rest.HasMore);
        Assert.Equal(6, ChangesResponse.Parse(Text(_s.Get("/v1/changes?since=-5&limit=nope", laptop))).Records.Count);
    }

    [Fact]
    public void The_loser_of_a_conflict_is_told_who_won()
    {
        var a = _s.Pair("A").DeviceToken;
        var b = _s.Pair("B").DeviceToken;
        _s.Push(a, SongRecord("aaaaaaaaaaa", null));
        var result = _s.Push(b, SongRecord("aaaaaaaaaaa", null, at: 1_000)).Results.Single();
        Assert.Equal(PushStatus.Superseded, result.Status);
        Assert.Equal(_s.Host.Devices().First(d => d.Name == "A").Id, result.Winner?.DeviceId);
    }

    [Fact]
    public void Audio_the_hub_lacks_or_has_wrong_is_reported_as_needed_until_it_arrives()
    {
        var token = _s.Pair().DeviceToken;
        var audio = Enumerable.Range(0, 5000).Select(i => (byte)(i % 200)).ToArray();
        var record = SongRecord("aaaaaaaaaaa", audio);
        Assert.Equal(["aaaaaaaaaaa.m4a"], _s.Push(token, record).NeedBlobs);
        File.WriteAllBytes(Path.Combine(_s.BlobDir, "aaaaaaaaaaa.m4a"), new byte[5000]); // a stale copy
        Assert.Equal(["aaaaaaaaaaa.m4a"], _s.Push(token, record).NeedBlobs);
        Assert.Equal(204, (int)_s.Put("/v1/blobs/aaaaaaaaaaa.m4a", audio, token: token).StatusCode);
        Assert.Empty(_s.Push(token, record).NeedBlobs);
    }

    [Fact]
    public void Deleting_a_song_removes_its_audio_unless_the_delete_loses()
    {
        var a = _s.Pair("A").DeviceToken;
        var b = _s.Pair("B").DeviceToken;
        var audio = "audio"u8.ToArray();
        _s.Push(a, SongRecord("aaaaaaaaaaa", audio, at: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        _s.Put("/v1/blobs/aaaaaaaaaaa.m4a", audio, token: a);
        File.WriteAllBytes(Path.Combine(_s.BlobDir, "aaaaaaaaaaa.webm"), audio);
        Assert.Equal(PushStatus.Superseded, _s.Push(b, SongRecord("aaaaaaaaaaa", null, at: 1_000, deleted: true)).Results.Single().Status);
        Assert.Equal(200, (int)_s.Get("/v1/blobs/aaaaaaaaaaa.m4a", a).StatusCode);
        _s.Push(a, SongRecord("aaaaaaaaaaa", null, deleted: true, at: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000));
        Assert.Equal(404, (int)_s.Get("/v1/blobs/aaaaaaaaaaa.m4a", a).StatusCode);
        Assert.False(File.Exists(Path.Combine(_s.BlobDir, "aaaaaaaaaaa.webm")));
    }

    [Fact]
    public void Bad_pushes_are_refused_with_a_clear_error_and_apply_nothing()
    {
        var token = _s.Pair().DeviceToken;
        var unknown = _s.Post("/v1/changes", SyncJson.Print(new PushRequest([new SyncRecord("bogus", "k", 1, "d")]).ToJson()), token);
        Assert.Equal(400, (int)unknown.StatusCode);
        Assert.Equal("invalid_record", ApiError.Parse(Text(unknown)).Error);
        Assert.Equal(413, (int)_s.Post("/v1/changes", new string('x', (int)SyncProtocol.MaxChangesBodyBytes + 1), token).StatusCode);
        Assert.Empty(_s.Pull(token).Records);
    }

    // ---- blobs ---------------------------------------------------------------------------------------

    [Fact]
    public void A_file_round_trips_with_its_hash_as_the_etag_and_head_sends_no_body()
    {
        var token = _s.Pair().DeviceToken;
        var audio = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 % 256)).ToArray();
        Assert.Equal(204, (int)_s.Put("/v1/blobs/" + Name, audio, token: token).StatusCode);
        var r = _s.Get("/v1/blobs/" + Name, token);
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal(audio, Bytes(r));
        Assert.Equal($"\"{Sha256(audio)}\"", Header(r, "ETag"));
        Assert.Equal("audio/mp4", r.Content.Headers.ContentType?.MediaType);
        var head = _s.Head("/v1/blobs/" + Name, token);
        Assert.Equal(200, (int)head.StatusCode);
        Assert.Empty(Bytes(head));
        Assert.Equal(300_000, head.Content.Headers.ContentLength);
        Assert.Equal(Sha256(audio), Header(head, "X-Content-SHA256"));
        Assert.Equal(200, (int)_s.Get("/v1/info").StatusCode); // the connection is still usable after HEAD
    }

    [Fact]
    public void A_range_request_returns_just_that_part_so_a_download_can_resume()
    {
        var token = _s.Pair().DeviceToken;
        var audio = Enumerable.Range(0, 20_000).Select(i => (byte)(i % 251)).ToArray();
        _s.Put("/v1/blobs/" + Name, audio, token: token);
        var r = _s.Get("/v1/blobs/" + Name, token, new Dictionary<string, string> { ["Range"] = "bytes=5000-5999" });
        Assert.Equal(206, (int)r.StatusCode);
        Assert.Equal(audio[5000..6000], Bytes(r));
        Assert.Equal("bytes 5000-5999/20000", r.Content.Headers.ContentRange?.ToString());
        Assert.Equal(audio[19000..], Bytes(_s.Get("/v1/blobs/" + Name, token, new Dictionary<string, string> { ["Range"] = "bytes=19000-" })));
        Assert.Equal(audio[^100..], Bytes(_s.Get("/v1/blobs/" + Name, token, new Dictionary<string, string> { ["Range"] = "bytes=-100" })));
        Assert.Equal(416, (int)_s.Get("/v1/blobs/" + Name, token, new Dictionary<string, string> { ["Range"] = "bytes=20000-" }).StatusCode);
    }

    [Fact]
    public void Missing_files_are_404_and_bad_uploads_store_nothing()
    {
        var token = _s.Pair().DeviceToken;
        Assert.Equal(404, (int)_s.Get("/v1/blobs/" + Name, token).StatusCode);
        Assert.Equal(404, (int)_s.Head("/v1/blobs/" + Name, token).StatusCode);
        var mismatch = _s.Put("/v1/blobs/" + Name, "real bytes"u8.ToArray(), sha: Sha256("other bytes"u8.ToArray()), token: token);
        Assert.Equal(422, (int)mismatch.StatusCode);
        Assert.Equal("hash_mismatch", ApiError.Parse(Text(mismatch)).Error);
        Assert.Equal(400, (int)_s.Put("/v1/blobs/" + Name, "x"u8.ToArray(), sha: null, token: token).StatusCode);
        Assert.Equal(400, (int)_s.Put("/v1/blobs/" + Name, "x"u8.ToArray(), sha: "not-hex", token: token).StatusCode);
        Assert.Equal(404, (int)_s.Get("/v1/blobs/" + Name, token).StatusCode);
        Assert.Empty(Directory.GetFiles(_s.BlobDir));
    }

    [Fact]
    public void An_upload_without_a_length_is_refused()
    {
        var token = _s.Pair().DeviceToken;
        var request = new HttpRequestMessage(HttpMethod.Put, _s.Base + "/v1/blobs/" + Name) { Content = new StreamContent(new NoLengthStream("streamed"u8.ToArray())) };
        request.Headers.TransferEncodingChunked = true;
        request.Headers.TryAddWithoutValidation("X-Content-SHA256", Sha256("streamed"u8.ToArray()));
        Assert.Equal(411, (int)_s.Send(request, token).StatusCode);
        Assert.Equal(404, (int)_s.Get("/v1/blobs/" + Name, token).StatusCode);
    }

    [Fact]
    public void A_chunked_json_push_is_accepted()
    {
        var token = _s.Pair().DeviceToken;
        var body = SyncJson.Print(new PushRequest([SongRecord("aaaaaaaaaaa", null)]).ToJson());
        var request = new HttpRequestMessage(HttpMethod.Post, _s.Base + "/v1/changes") { Content = new StreamContent(new NoLengthStream(Encoding.UTF8.GetBytes(body))) };
        request.Headers.TransferEncodingChunked = true;
        Assert.Equal(200, (int)_s.Send(request, token).StatusCode);
        Assert.Single(_s.Pull(token).Records);
    }

    [Fact]
    public void Hostile_file_names_cannot_reach_outside_the_audio_folder()
    {
        var token = _s.Pair().DeviceToken;
        File.WriteAllText(Path.Combine(_s.Dir.Path, "hub", "secret.m4a"), "not for you");
        File.WriteAllText(Path.Combine(_s.BlobDir, Name), "legit");
        foreach (var hostile in new[] { "..%2Fsecret.m4a", "%2e%2e%2fsecret.m4a", "..%5Csecret.m4a", "hub.db", "%2Fetc%2Fpasswd", ".hidden.m4a", "dQw4w9WgXcQ", "..%2F..%2Fhub%2Fsecret.m4a" })
        {
            var get = _s.Get("/v1/blobs/" + hostile, token);
            var put = _s.Put("/v1/blobs/" + hostile, "pwned"u8.ToArray(), token: token);
            Assert.InRange((int)get.StatusCode, 400, 404);
            Assert.InRange((int)put.StatusCode, 400, 404);
            Assert.DoesNotContain("not for you", Text(get), StringComparison.Ordinal);
        }
        Assert.Equal("not for you", File.ReadAllText(Path.Combine(_s.Dir.Path, "hub", "secret.m4a")));
        Assert.Equal("legit", File.ReadAllText(Path.Combine(_s.BlobDir, Name)));
    }

    [Fact]
    public void Many_clients_at_once_are_served()
    {
        var token = _s.Pair().DeviceToken;
        var results = Enumerable.Range(0, 20).AsParallel().Select(_ =>
        {
            using var c = ClientPinnedTo(_s.Host.Fingerprint);
            var request = new HttpRequestMessage(HttpMethod.Get, _s.Base + "/v1/changes");
            request.Headers.Authorization = new("Bearer", token);
            return (int)c.Send(request).StatusCode;
        }).ToList();
        Assert.All(results, s => Assert.Equal(200, s));
    }

    [Fact]
    public void A_slow_or_silent_client_does_not_block_others()
    {
        using var silent = new TcpClient();
        silent.Connect("127.0.0.1", _s.Host.Port); // connects and never says anything
        Assert.Equal(200, (int)_s.Get("/v1/info").StatusCode);
    }

    /// <summary>A stream with no known length, so HttpClient sends it chunked.</summary>
    private sealed class NoLengthStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }
}
