using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Client;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;
using static MusicApp.Core.Tests.Sync.HubServerFixture;

namespace MusicApp.Core.Tests.Sync;

/// <summary>The client the app uses, against a real hub.</summary>
public sealed class HubApiTests : IDisposable
{
    private readonly HubServerFixture _s = new();
    public void Dispose() => _s.Dispose();

    private HubApi Api(string? token = null) => new(_s.Base, _s.Host.Fingerprint, token);

    [Fact]
    public async Task Info_pair_push_pull_and_remove_work_end_to_end()
    {
        using var anonymous = Api();
        var info = await anonymous.InfoAsync();
        Assert.Equal(_s.Host.HubId, info.HubId);
        var paired = await anonymous.PairAsync(_s.Host.CreatePairingLink().Token, "Laptop", "linux");
        using var api = Api(paired.DeviceToken);
        var push = await api.PushAsync([SongRecord("aaaaaaaaaaa", null)]);
        Assert.Equal(PushStatus.Accepted, push.Results.Single().Status);
        var changes = await api.ChangesAsync(0, 10);
        Assert.Equal("aaaaaaaaaaa", changes.Records.Single().Key);
        await api.RemoveThisDeviceAsync();
        var e = await Assert.ThrowsAsync<HubApiException>(() => api.ChangesAsync(0));
        Assert.True(e.IsUnauthorized);
        await api.RemoveThisDeviceAsync(); // already gone: not an error
    }

    [Fact]
    public async Task A_refused_pairing_carries_the_status_and_the_hubs_words()
    {
        using var api = Api();
        var e = await Assert.ThrowsAsync<HubApiException>(() => api.PairAsync("never-issued-code-1234", "x", "y"));
        Assert.Equal(401, e.Status);
        Assert.Equal("invalid_code", e.Code);
        Assert.StartsWith("That pairing code is not valid", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Uploads_hashes_and_resumable_verified_downloads()
    {
        using var temp = new TempDir();
        var token = _s.Pair().DeviceToken;
        using var api = Api(token);
        var audio = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 253)).ToArray();
        var file = temp.File("song.m4a");
        File.WriteAllBytes(file, audio);
        var sha = HubApi.Sha256Of(file);
        Assert.Null(await api.BlobHashAsync("dQw4w9WgXcQ.m4a"));
        await api.UploadBlobAsync("dQw4w9WgXcQ.m4a", file, sha);
        Assert.Equal(sha, await api.BlobHashAsync("dQw4w9WgXcQ.m4a"));

        var part = temp.File(".part");
        File.WriteAllBytes(part, audio[..40_000]); // an earlier attempt got this far
        Assert.Equal(part, await api.DownloadBlobAsync("dQw4w9WgXcQ.m4a", part, sha));
        Assert.Equal(audio, File.ReadAllBytes(part));

        File.WriteAllBytes(part, new byte[10]); // a partial file that is not a prefix
        await Assert.ThrowsAsync<IOException>(() => api.DownloadBlobAsync("dQw4w9WgXcQ.m4a", part, sha));
        Assert.False(File.Exists(part)); // removed so the next attempt starts clean
        Assert.Equal(part, await api.DownloadBlobAsync("dQw4w9WgXcQ.m4a", part, sha));

        File.WriteAllBytes(part, new byte[200_000]); // longer than the file: the hub answers 416
        await Assert.ThrowsAsync<IOException>(() => api.DownloadBlobAsync("dQw4w9WgXcQ.m4a", part, sha));
        Assert.False(File.Exists(part));
    }

    [Fact]
    public async Task A_wrong_pin_or_no_hub_is_an_io_error()
    {
        using var other = HubIdentity.Generate();
        using var impostor = new HubApi(_s.Base, other.Fingerprint);
        await Assert.ThrowsAnyAsync<IOException>(() => impostor.InfoAsync());
        using var nobody = new HubApi("https://127.0.0.1:1", _s.Host.Fingerprint);
        await Assert.ThrowsAnyAsync<IOException>(() => nobody.InfoAsync());
        Assert.IsAssignableFrom<IOException>(new HubApiException(500, null, "x"));
    }

    [Fact]
    public async Task The_selector_finds_the_address_that_answers_as_the_right_hub()
    {
        var good = new HubAddress("127.0.0.1", _s.Host.Port);
        var dead = new HubAddress("127.0.0.1", 1);
        var probes = new List<HubAddress>();
        var selector = new ConnectionSelector(async (a, ct) =>
        {
            lock (probes) probes.Add(a);
            using var api = new HubApi(a.BaseUrl, _s.Host.Fingerprint);
            return await api.InfoAsync(ct);
        }, TimeSpan.FromSeconds(3));
        Assert.Equal(good, await selector.SelectAsync([dead, good], _s.Host.HubId));
        Assert.Null(await selector.SelectAsync([dead, good], "some-other-hub"));
        Assert.Null(await selector.SelectAsync([], _s.Host.HubId));
        probes.Clear();
        Assert.Equal(good, await selector.SelectAsync([dead, good], _s.Host.HubId, lastGood: good));
        Assert.Equal([good], probes); // the last good address had a head start and answered
    }

    [Fact]
    public async Task A_probe_that_hangs_is_given_up_on()
    {
        var selector = new ConnectionSelector(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null; }, TimeSpan.FromMilliseconds(100));
        Assert.Null(await selector.SelectAsync([new HubAddress("10.255.255.1", 1)], "x"));
    }
}
