using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Library;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>Sync as the apps see it: <see cref="CoreServices.Sync"/>, two real app cores talking through one's hub.</summary>
public sealed class SyncServiceTests : IAsyncDisposable
{
    private readonly TempDir _temp = new();
    private readonly List<CoreServices> _cores = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var core in _cores) await core.DisposeAsync();
        _temp.Dispose();
    }

    private static CoreServicesOptions Options(string deviceName, Dictionary<string, string>? legacyPrefs = null, TimeProvider? time = null) => new()
    {
        Discord = new FakeDiscordPresence(),
        YouTube = new FakeYouTubeClient(),
        LegacyLikedPlaylistId = () => null,
        LegacyAi = () => null,
        Secrets = new FakeSecretStore(),
        SyncDeviceName = () => deviceName,
        LegacySyncPreferences = key => legacyPrefs?.GetValueOrDefault(key),
        SyncTime = time,
        SyncHost = new SyncHostOptions
        {
            DefaultPort = FreePort(), // a real port, as 8443 would be: it is stored and reused
            HubFactory = config => new HubHost(config with { BindHost = "127.0.0.1", DetectAddresses = _ => [] }),
            DetectAddresses = p => [new HubAddress("127.0.0.1", p)],
        },
    };

    private static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private async Task<CoreServices> CoreAsync(string folder, CoreServicesOptions options)
    {
        var core = await CoreServices.CreateAsync(new AppPaths(_temp.File(folder)), new FakeAudioOutput(), new FakeMediaControls(), options);
        _cores.Add(core);
        return core;
    }

    private static async Task<Song> AddSongAsync(CoreServices core, string videoId, string title)
    {
        Directory.CreateDirectory(core.Paths.MusicDirectory);
        var file = Path.Combine(core.Paths.MusicDirectory, videoId + ".m4a");
        await File.WriteAllBytesAsync(file, [1, 2, 3, (byte)videoId.Length, 5, 6, 7, 8]);
        return await core.Library.AddSongAsync(new NewSong(title, "Artist", videoId, file, 200_000, null));
    }

    [Fact]
    public async Task A_fresh_app_is_not_set_up_auto_sync_is_on_and_hosting_is_off()
    {
        var core = await CoreAsync("a", Options("PC A"));
        var status = core.Sync.Status;
        Assert.True(status.Available);
        Assert.Null(status.Hub);
        Assert.True(status.AutoSync);
        Assert.False(status.Host.Enabled);
        Assert.False(status.Running);
        Assert.Null(status.PairingQrPayload);
    }

    [Fact]
    public async Task A_bad_link_is_explained()
    {
        var core = await CoreAsync("a", Options("PC A"));
        var result = await core.Sync.PairAsync("https://example.com/not-a-link");
        Assert.Equal("That doesn't look like a MusicApp pairing link. Scan the QR code on the host again, or copy the whole link.",
            Assert.IsType<PairResult.Failure>(result).Message);
    }

    [Fact]
    public async Task One_computer_hosts_and_another_pairs_with_its_code_and_gets_its_library()
    {
        var host = await CoreAsync("host", Options("PC A"));
        await AddSongAsync(host, "dQw4w9WgXcQ", "Hosted song");
        await host.Sync.SetHostingAsync(true);
        Assert.True(host.Sync.Status.Host.Running);
        Assert.Equal(new SyncHubInfo("PC A", HubKind.Pc, IsThisComputer: true), host.Sync.Status.Hub);
        Assert.IsType<SyncOutcome.Success>(await host.Sync.SyncNowAsync());

        await host.Sync.ShowPairingCodeAsync();
        var link = host.Sync.Status.PairingQrPayload!;
        Assert.Equal(host.Sync.Status.Host.Offer!.Link, link);

        var client = await CoreAsync("client", Options("PC B"));
        var paired = await client.Sync.PairAsync("  " + link + "\n");
        Assert.IsType<PairResult.Success>(paired);
        Assert.Equal(new SyncHubInfo("PC A", HubKind.Pc, IsThisComputer: false), client.Sync.Status.Hub);
        // Pairing starts a pass of its own in the background; this one waits for it and runs after it, so
        // which of the two downloaded the audio is down to timing. What counts is that it has arrived.
        var outcome = Assert.IsType<SyncOutcome.Success>(await client.Sync.SyncNowAsync());
        Assert.Equal(0, outcome.Summary.WaitingForAudio);

        var song = Assert.Single(await client.Library.GetSongsAsync());
        Assert.Equal("Hosted song", song.Title);
        Assert.True(File.Exists(Path.Combine(client.Paths.MusicDirectory, "dQw4w9WgXcQ.m4a")));
        Assert.NotNull(client.Sync.Status.LastSuccessAt);

        await host.Sync.RefreshHostAsync();
        Assert.Equal("PC B", host.Sync.Status.Host.JustPaired);
        Assert.Null(host.Sync.Status.PairingQrPayload);

        // And back: the client's song reaches the host.
        await AddSongAsync(client, "9bZkp7q19f0", "Client song");
        Assert.IsType<SyncOutcome.Success>(await client.Sync.SyncNowAsync());
        Assert.IsType<SyncOutcome.Success>(await host.Sync.SyncNowAsync());
        Assert.Equal(["Client song", "Hosted song"], (await host.Library.GetSongsAsync()).Select(s => s.Title).Order());

        // A second pairing on the client is refused while it has one.
        var again = Assert.IsType<PairResult.Failure>(await client.Sync.PairAsync(link));
        Assert.Equal("This device is already connected to \"PC A\". Disconnect from it first.", again.Message);

        // Unpairing keeps the library; the host's list loses the device.
        var clientId = host.Sync.Status.Host.Devices.Single(d => d.Name == "PC B").Id;
        await client.Sync.UnpairAsync();
        Assert.Null(client.Sync.Status.Hub);
        Assert.Equal(2, (await client.Library.GetSongsAsync()).Count);
        await host.Sync.RefreshHostAsync();
        Assert.DoesNotContain(host.Sync.Status.Host.Devices, d => d.Id == clientId);
    }

    [Fact]
    public async Task Hosting_and_auto_sync_are_remembered_and_hosting_resumes_at_the_next_start()
    {
        var first = await CoreAsync("a", Options("PC A"));
        await first.Sync.SetHostingAsync(true);
        first.Sync.SetAutoSync(false);
        var port = first.Sync.Status.Host.Port;
        Assert.True(first.Settings.Current.SyncHostEnabled);
        Assert.False(first.Settings.Current.AutoSync);
        Assert.False(first.Sync.Status.AutoSync);
        await first.DisposeAsync();

        var second = await CoreAsync("a", Options("PC A"));
        await second.Sync.WhenStartedAsync();
        Assert.True(second.Sync.Status.Host.Running);
        Assert.Equal(port, second.Sync.Status.Host.Port);
        Assert.False(second.Sync.Status.AutoSync);
        Assert.Equal("PC A", second.Sync.Status.Hub!.Name);
    }

    [Fact]
    public async Task The_old_apps_choices_apply_until_this_app_makes_its_own()
    {
        var core = await CoreAsync("a", Options("PC A", new() { ["sync_auto"] = "false", ["sync_host_enabled"] = "true" }));
        await core.Sync.WhenStartedAsync();
        Assert.False(core.Sync.Status.AutoSync);
        Assert.True(core.Sync.Status.Host.Enabled);
        Assert.True(core.Sync.Status.Host.Running);

        core.Sync.SetAutoSync(true);
        Assert.True(core.Settings.Current.AutoSync);
        Assert.True(core.Sync.Status.AutoSync);
    }

    [Fact]
    public async Task Unpairing_on_the_host_switches_hosting_off()
    {
        var core = await CoreAsync("a", Options("PC A"));
        await core.Sync.SetHostingAsync(true);
        await core.Sync.UnpairAsync();
        Assert.False(core.Sync.Status.Host.Enabled);
        Assert.False(core.Sync.Status.Host.Running);
        Assert.Null(core.Sync.Status.Hub);
    }

    [Fact]
    public async Task A_library_change_syncs_a_few_seconds_later()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var core = await CoreAsync("a", Options("PC A", time: time));
        await core.Sync.SetHostingAsync(true);
        var passes = 0;
        var passed = new SemaphoreSlim(0);
        core.Sync.Changed += (_, s) =>
        {
            if (s.LastOutcome is SyncOutcome.Success && !s.Running) { Interlocked.Increment(ref passes); passed.Release(); }
        };
        // Turning hosting on asked for a pass already.
        Assert.True(await passed.WaitAsync(TimeSpan.FromSeconds(10)));
        while (passed.CurrentCount > 0) await passed.WaitAsync();

        await AddSongAsync(core, "dQw4w9WgXcQ", "New");
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.True(await passed.WaitAsync(TimeSpan.FromSeconds(10)), "a pass after the change settled");
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={core.Paths.DatabaseFile};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT dirty FROM sync_state WHERE recordType = 'song' AND recordKey = 'dQw4w9WgXcQ'";
        Assert.Equal(0L, cmd.ExecuteScalar());
    }

    [Fact]
    public async Task Disposing_the_core_stops_the_hub_and_frees_its_port()
    {
        var core = await CoreAsync("a", Options("PC A"));
        await core.Sync.SetHostingAsync(true);
        var port = core.Sync.Status.Host.Port!.Value;
        await core.DisposeAsync();
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
        Assert.True(core.Settings.Current.SyncHostEnabled);
    }
    [Fact]
    public async Task Chats_that_arrive_by_sync_tell_the_chat_screen()
    {
        var host = await CoreAsync("host", Options("PC A"));
        var session = await host.Chats.CreateSessionAsync("Road trip ideas");
        await host.Chats.AppendMessageAsync(session, "user", "Something upbeat");
        await host.Sync.SetHostingAsync(true);
        Assert.IsType<SyncOutcome.Success>(await host.Sync.SyncNowAsync());
        await host.Sync.ShowPairingCodeAsync();

        var client = await CoreAsync("client", Options("PC B"));
        var told = new TaskCompletionSource();
        client.Chats.Changed += (_, _) => told.TrySetResult();
        Assert.IsType<PairResult.Success>(await client.Sync.PairAsync(host.Sync.Status.PairingQrPayload!));
        Assert.IsType<SyncOutcome.Success>(await client.Sync.SyncNowAsync());

        Assert.Equal(["Road trip ideas"], (await client.Chats.GetSessionsAsync()).Select(c => c.Title));
        Assert.Same(told.Task, await Task.WhenAny(told.Task, Task.Delay(TimeSpan.FromSeconds(5))));
    }
}
