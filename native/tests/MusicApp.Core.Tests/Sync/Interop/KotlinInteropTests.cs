using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Client;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync.Interop;

/// <summary>
/// Runs only when MUSICAPP_SYNC_INTEROP=1, against the real Kotlin relay built with
/// <c>./gradlew :relay:installDist</c> (or MUSICAPP_RELAY_HOME pointing at its install folder) and a JDK.
/// </summary>
public sealed class KotlinInteropFactAttribute : FactAttribute
{
    public KotlinInteropFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MUSICAPP_SYNC_INTEROP") != "1")
            Skip = "Kotlin interop test; build the relay (./gradlew :relay:installDist) and set MUSICAPP_SYNC_INTEROP=1 to run it.";
    }
}

/// <summary>The C# client and hub against the Kotlin relay and a JVM client, and hub folders moved between the two.</summary>
public sealed class KotlinInteropTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly List<Process> _processes = [];

    public void Dispose()
    {
        foreach (var p in _processes)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); p.WaitForExit(5000); } catch (InvalidOperationException) { }
            p.Dispose();
        }
        _temp.Dispose();
    }

    private static string RelayHome()
    {
        if (Environment.GetEnvironmentVariable("MUSICAPP_RELAY_HOME") is { Length: > 0 } home) return home;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "relay", "build", "install", "musicapp-relay");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("Build the relay first: ./gradlew :relay:installDist");
    }

    private static string RelayBin => Path.Combine(RelayHome(), "bin", OperatingSystem.IsWindows() ? "musicapp-relay.bat" : "musicapp-relay");

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string Run(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(120_000)) { p.Kill(true); throw new TimeoutException($"{file} {string.Join(' ', args)} timed out"); }
        if (p.ExitCode != 0) throw new InvalidOperationException($"{file} exited {p.ExitCode}: {stderr.Result}\n{stdout.Result}");
        return stdout.Result;
    }

    private Process Serve(string dataDir, int port)
    {
        var psi = new ProcessStartInfo(RelayBin) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "serve", "--data-dir", dataDir, "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--bind", "127.0.0.1", "--name", "Kotlin relay", "--public-address", $"127.0.0.1:{port}" })
            psi.ArgumentList.Add(a);
        var p = Process.Start(psi)!;
        _processes.Add(p);
        p.OutputDataReceived += (_, _) => { };
        p.ErrorDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    private static async Task WaitUntilServingAsync(string baseUrl, string fingerprint)
    {
        using var api = new HubApi(baseUrl, fingerprint);
        for (var i = 0; i < 120; i++)
        {
            try { await api.InfoAsync(); return; }
            catch (IOException) { await Task.Delay(500); }
        }
        throw new TimeoutException("The relay did not start");
    }

    private static PairingLink PairFromCli(string dataDir) =>
        PairingLink.Parse(Run(RelayBin, "pair", "--data-dir", dataDir).Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("musicapp://", StringComparison.Ordinal)));

    private static SyncRecord Song(string id, byte[] audio, string title) => new(RecordTypes.Song, id, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "ignored", false,
        new JsonObject { ["title"] = title, ["artist"] = "Ünïcødé \"quoted\" \\ \u0001", ["audio"] = new SongAudio("m4a", audio.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(audio))).ToJson() });

    [KotlinInteropFact]
    public async Task The_csharp_client_syncs_through_the_kotlin_relay()
    {
        var dataDir = _temp.File("relay");
        var port = FreePort();
        var link = PairFromCli(dataDir); // creates the relay's identity and database
        Serve(dataDir, port);
        var baseUrl = $"https://127.0.0.1:{port}";
        await WaitUntilServingAsync(baseUrl, link.Fingerprint);

        using var anonymous = new HubApi(baseUrl, link.Fingerprint);
        var info = await anonymous.InfoAsync();
        Assert.Equal(link.HubId, info.HubId);
        Assert.Equal(HubKind.Relay, info.Kind);
        var laptop = await anonymous.PairAsync(link.Token, "C# laptop", "linux");
        var bad = await Assert.ThrowsAsync<HubApiException>(() => anonymous.PairAsync(link.Token, "again", "linux"));
        Assert.Equal("invalid_code", bad.Code);

        using var api = new HubApi(baseUrl, link.Fingerprint, laptop.DeviceToken);
        var audio = Enumerable.Range(0, 150_000).Select(i => (byte)(i * 13 % 256)).ToArray();
        var song = Song("cShArPcShAr", audio, "Café ♫ 🎵");
        var push = await api.PushAsync([song]);
        Assert.Equal(PushStatus.Accepted, push.Results.Single().Status);
        Assert.Equal(["cShArPcShAr.m4a"], push.NeedBlobs);
        var file = _temp.File("up.m4a");
        await File.WriteAllBytesAsync(file, audio);
        await api.UploadBlobAsync("cShArPcShAr.m4a", file, HubApi.Sha256Of(file));
        Assert.Equal(HubApi.Sha256Of(file), await api.BlobHashAsync("cShArPcShAr.m4a"));
        Assert.Empty((await api.PushAsync([song])).NeedBlobs);

        var part = _temp.File(".down");
        await File.WriteAllBytesAsync(part, audio[..60_000]);
        await api.DownloadBlobAsync("cShArPcShAr.m4a", part, HubApi.Sha256Of(file));
        Assert.Equal(audio, await File.ReadAllBytesAsync(part));

        var pulled = (await api.ChangesAsync(0)).Records.Single();
        Assert.Equal(laptop.DeviceId, pulled.DeviceId);
        // The relay stores and returns the fields exactly as kotlinx printed them: the fingerprints agree.
        Assert.Equal(SyncJson.Fingerprint(song.Fields), SyncJson.Fingerprint(pulled.Fields));
        Assert.Equal(SyncJson.Print(song.Fields), SyncJson.Print(pulled.Fields));

        var older = song with { ModifiedAt = 1_000, FieldsOrNull = new JsonObject { ["title"] = "old" } };
        var lost = (await api.PushAsync([older])).Results.Single();
        Assert.Equal(PushStatus.Superseded, lost.Status);
        Assert.Equal("Café ♫ 🎵", lost.Winner!.Fields.GetString("title"));

        await api.RemoveThisDeviceAsync();
        Assert.True((await Assert.ThrowsAsync<HubApiException>(() => api.ChangesAsync(0))).IsUnauthorized);
    }

    [KotlinInteropFact]
    public async Task A_jvm_client_like_the_phone_syncs_with_the_csharp_hub()
    {
        using var host = new HubHost(new HubConfig(_temp.File("hub"), "C# hub", HubKind.Pc, 0, "127.0.0.1", DetectAddresses: _ => []));
        host.Start();
        var link = host.CreatePairingLink();
        var java = Path.Combine(AppContext.BaseDirectory, "Sync", "Interop", "JavaHubClient.java");
        var classpath = Path.Combine(RelayHome(), "lib", "*");
        var output = Run("java", "-Dstdout.encoding=UTF-8", "-Dfile.encoding=UTF-8", "-cp", classpath, java, $"https://127.0.0.1:{host.Port}", host.Fingerprint, link.Token);
        var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Contains('=', StringComparison.Ordinal)).ToList();
        string Value(string key) => lines.First(l => l.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..];

        Assert.Equal("true", Value("done"));
        Assert.Equal(host.HubId, Value("info.hubId"));
        Assert.Equal("pc", Value("info.kind"));
        Assert.Equal("C# hub", Value("info.name"));
        Assert.Equal("200", Value("pair.status"));
        Assert.Equal("accepted", Value("push.status"));
        Assert.Equal("jAvAjAvAjAv.m4a", Value("push.needBlobs"));
        Assert.Equal("204", Value("put.status"));
        Assert.Equal("206", Value("range.status"));
        Assert.Equal("true", Value("range.ok"));
        Assert.Equal("401", Value("unauth.status"));
        // What kotlinx printed for the record the C# hub stored is what C# prints: one canonical form.
        var stored = host.Store.Record(RecordTypes.Song, "jAvAjAvAjAv")!;
        Assert.Equal($"song|jAvAjAvAjAv|{SyncJson.Print(stored.Fields)}", Value("record"));
        Assert.Equal("Café ♫", stored.Fields.GetString("title"));
        Assert.Equal("Java phone", Assert.Single(host.Devices()).Name);
        Assert.True(File.Exists(Path.Combine(host.Config.BlobDirectory, "jAvAjAvAjAv.m4a")));
    }

    [KotlinInteropFact]
    public async Task A_hub_folder_moves_between_the_kotlin_relay_and_the_csharp_hub_keeping_its_identity_and_devices()
    {
        // Kotlin made it: the C# hub opens it with the same pin, hub id and paired devices.
        var kotlinMade = _temp.File("kotlin-made");
        var link = PairFromCli(kotlinMade);
        PairResponse phone;
        using (var host = new HubHost(new HubConfig(kotlinMade, "C# hub", HubKind.Pc, 0, "127.0.0.1", DetectAddresses: _ => [])))
        {
            Assert.Equal(link.Fingerprint, host.Fingerprint);
            Assert.Equal(link.HubId, host.HubId);
            host.Start();
            using var anonymous = new HubApi($"https://127.0.0.1:{host.Port}", link.Fingerprint);
            phone = await anonymous.PairAsync(link.Token, "Phone", "android"); // the relay's code, redeemed by the C# hub
            using var api = new HubApi($"https://127.0.0.1:{host.Port}", link.Fingerprint, phone.DeviceToken);
            await api.PushAsync([Song("mOvEdmOvEdX", [1, 2, 3], "Moved")]);
        }

        // ... and back: the Kotlin relay serves it again, and the phone's token still works.
        var port = FreePort();
        Serve(kotlinMade, port);
        await WaitUntilServingAsync($"https://127.0.0.1:{port}", link.Fingerprint);
        using (var api = new HubApi($"https://127.0.0.1:{port}", link.Fingerprint, phone.DeviceToken))
            Assert.Equal("mOvEdmOvEdX", (await api.ChangesAsync(0)).Records.Single().Key);

        // C# made it: the Kotlin relay loads the C# identity.p12/identity.pass and hub.db.
        var csharpMade = _temp.File("csharp-made");
        string fingerprint, hubId;
        PairResponse local;
        using (var host = new HubHost(new HubConfig(csharpMade, "C# hub", HubKind.Pc, 0, "127.0.0.1", DetectAddresses: _ => [])))
        {
            fingerprint = host.Fingerprint;
            hubId = host.HubId;
            local = host.RegisterLocalDevice("This PC");
        }
        var devices = Run(RelayBin, "devices", "--data-dir", csharpMade);
        Assert.Contains("This PC", devices, StringComparison.Ordinal);
        var relayLink = PairFromCli(csharpMade);
        Assert.Equal(fingerprint, relayLink.Fingerprint);
        Assert.Equal(hubId, relayLink.HubId);
        var port2 = FreePort();
        Serve(csharpMade, port2);
        await WaitUntilServingAsync($"https://127.0.0.1:{port2}", fingerprint);
        using var pcApi = new HubApi($"https://127.0.0.1:{port2}", fingerprint, local.DeviceToken);
        Assert.Empty((await pcApi.ChangesAsync(0)).Records);
    }
    [KotlinInteropFact]
    public async Task Two_csharp_engines_sync_a_library_through_the_kotlin_relay()
    {
        var dataDir = _temp.File("relay-engines");
        var port = FreePort();
        var bootstrap = PairFromCli(dataDir); // creates the relay's identity
        Serve(dataDir, port);
        await WaitUntilServingAsync($"https://127.0.0.1:{port}", bootstrap.Fingerprint);
        // Links made now carry the address the relay serves on, as a phone would scan them.
        var first = PairFromCli(dataDir);
        var second = PairFromCli(dataDir);
        Assert.Contains(new HubAddress("127.0.0.1", port), first.Addresses);

        using var a = new Engine.Device("A");
        using var b = new Engine.Device("B");
        Assert.IsType<global::MusicApp.Core.Sync.Engine.PairResult.Success>(await a.Engine.PairAsync(first, "A", "linux"));
        Assert.IsType<global::MusicApp.Core.Sync.Engine.PairResult.Success>(await b.Engine.PairAsync(second, "B", "linux"));

        var song = await a.AddSongAsync("dQw4w9WgXcQ", Engine.SyncWorld.Audio(1, 200_000), "Ünïcødé ♫");
        var playlist = await a.Store.CreatePlaylistAsync("Road trip");
        await a.Store.AddToPlaylistAsync(playlist.Id, song.Id);
        a.Prefs.Set("accent", "TEAL");
        var pushed = await a.SyncAsync();
        Assert.Equal(1, pushed.AudioUploaded);

        var pulled = await b.SyncAsync();
        Assert.Equal(1, pulled.AudioDownloaded);
        Assert.Equal(["Ünïcødé ♫"], b.Rows("SELECT title FROM songs"));
        Assert.Equal(["Road trip"], b.Rows("SELECT name FROM playlists WHERE name = 'Road trip'"));
        Assert.Equal(1, b.Exec("SELECT COUNT(*) FROM playlist_song_cross_ref"));
        Assert.Equal("TEAL", b.Prefs["accent"]);
        Assert.Equal(Engine.SyncWorld.Audio(1, 200_000), await File.ReadAllBytesAsync(Path.Combine(b.MusicDir, "dQw4w9WgXcQ.m4a")));

        // A conflict the relay decides: B renames later and pushes while A is between its pull and its push.
        a.Tick(); await a.Store.RenamePlaylistAsync(playlist.Id, "Older name");
        b.Tick(5_000); await b.Store.RenamePlaylistAsync((await b.Store.GetPlaylistsAsync()).Single(p => p.Name == "Road trip").Id, "Newer name");
        a.Engine.BeforePush = async () => await b.SyncAsync();
        var lost = await a.SyncAsync();
        a.Engine.BeforePush = null;
        Assert.Equal(1, lost.ConflictsLost);
        Assert.Contains("Newer name", a.Rows("SELECT name FROM playlists"));

        // A delete travels; the song's file goes with it.
        await b.Store.DeleteSongAsync((await b.Store.GetSongsAsync()).Single().Id, deleteFile: true);
        await b.SyncAsync();
        await a.SyncAsync();
        Assert.Empty(a.Rows("SELECT title FROM songs"));
        Assert.False(File.Exists(Path.Combine(a.MusicDir, "dQw4w9WgXcQ.m4a")));
    }
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "gradlew"))) return dir.FullName;
        throw new InvalidOperationException("Run from a checkout: gradlew not found");
    }

    /// <summary>
    /// The phone's own sync engine (shared/src/jvmCommonMain/.../sync, run by CSharpHubInteropTest.kt through
    /// Gradle) against this app's hub on a computer: blob GET, a resumed download (Range), upload, the hub's hash
    /// (HEAD) and kept-alive connections, then the computer picks up what the phones did.
    /// </summary>
    [KotlinInteropFact]
    public async Task The_kotlin_engine_syncs_through_the_csharp_hub()
    {
        using var pc = new Engine.Device("PC");
        HubHost? hub = null;
        var host = new SyncHostController(pc.Engine, () => { }, () => false, _ => { }, _temp.File("hub"), pc.MusicDir, () => "C# PC",
            new SyncHostOptions
            {
                DefaultPort = FreePort(),
                HubFactory = c => hub = new HubHost(c with { BindHost = "127.0.0.1", DetectAddresses = _ => [] }),
                DetectAddresses = _ => [],
            });
        try
        {
        await host.SetEnabledAsync(true);
        Assert.True(host.State.Running, host.State.Error);

        var audio = Engine.SyncWorld.Audio(9, 150_000);
        await pc.AddSongAsync("cShArPsOnG1", audio, "From C#");
        await pc.SyncAsync();

        var exchange = _temp.File("exchange");
        Directory.CreateDirectory(exchange);
        await File.WriteAllBytesAsync(Path.Combine(exchange, "csharp-song.m4a"), audio);
        await File.WriteAllTextAsync(Path.Combine(exchange, "link-a.txt"), hub!.CreatePairingLink().Encode());
        await File.WriteAllTextAsync(Path.Combine(exchange, "link-b.txt"), hub.CreatePairingLink().Encode());

        var root = RepoRoot();
        var psi = new ProcessStartInfo(Path.Combine(root, OperatingSystem.IsWindows() ? "gradlew.bat" : "gradlew"))
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var a in new[] { ":shared:desktopTest", "--tests", "com.crazyman28.musicapp.sync.CSharpHubInteropTest", "--rerun", "--console=plain" })
            psi.ArgumentList.Add(a);
        psi.Environment["MUSICAPP_CSHARP_HUB_DIR"] = exchange;
        using (var gradle = Process.Start(psi)!)
        {
            var output = gradle.StandardOutput.ReadToEndAsync();
            var errors = gradle.StandardError.ReadToEndAsync();
            if (!gradle.WaitForExit(30 * 60_000)) { gradle.Kill(true); throw new TimeoutException("Gradle timed out"); }
            Assert.True(gradle.ExitCode == 0, $"the Kotlin engine's test failed:\n{await output}\n{await errors}");
        }

        // The computer gets what the phones' engine did: the song (its file was uploaded straight into the
        // music folder), the newer title from B, and the playlist with both songs.
        await pc.SyncAsync();
        Assert.Contains("kOtLiNsOnG1|From Kotlin, seen on B", pc.Rows("SELECT sourceVideoId, title FROM songs"));
        Assert.True(File.Exists(Path.Combine(pc.MusicDir, "kOtLiNsOnG1.m4a")));
        Assert.Equal(["kOtLiNsOnG1", "cShArPsOnG1"], pc.Rows(
            "SELECT s.sourceVideoId FROM playlist_song_cross_ref x JOIN playlists p ON p.id = x.playlistId JOIN songs s ON s.id = x.songId WHERE p.name = 'Kotlin mix' ORDER BY x.position"));
        Assert.Equal(0, (await pc.SyncAsync()).RecordsPushed);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }
}
