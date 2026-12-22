using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A port of relay/src/test/.../HubHostTest.kt.</summary>
public sealed class HubHostTests
{
    private static HubConfig Config(string dir, int port = 0, IReadOnlyList<HubAddress>? addresses = null) =>
        new(dir, "My PC", HubKind.Pc, port, "127.0.0.1", PublicAddresses: addresses, DetectAddresses: _ => []);

    [Fact]
    public void A_pairing_link_carries_everything_and_survives_the_qr_round_trip()
    {
        using var temp = new TempDir();
        using var host = new HubHost(Config(temp.File("hub")));
        host.Start();
        var link = host.CreatePairingLink();
        var back = PairingLink.Parse(link.Encode());
        Assert.Equal(host.HubId, back.HubId);
        Assert.Equal(host.Fingerprint, back.Fingerprint);
        Assert.Equal("My PC", back.Name);
        Assert.Equal(HubKind.Pc, back.Kind);
        Assert.Equal(host.Port, back.Addresses.Single().Port);
        Assert.NotEqual(0, host.Port);
        Assert.NotEqual(link.Token, host.CreatePairingLink().Token);
        Assert.True(QrCode.Encode(link.Encode()).Size > 21);
    }

    [Fact]
    public void Explicit_addresses_are_used_in_links()
    {
        using var temp = new TempDir();
        using var host = new HubHost(Config(temp.File("hub"), addresses: [new HubAddress("relay.example.net", 8443)]));
        Assert.Equal("relay.example.net:8443", host.CreatePairingLink().Addresses.Single().ToString());
    }

    [Fact]
    public void A_new_data_directory_and_everything_in_it_is_private()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new TempDir();
        var dir = temp.File("hub");
        using (var host = new HubHost(Config(dir))) host.Start();
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(dir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(dir, "hub.db")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(dir, "identity")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(dir, "blobs")));
    }

    [Fact]
    public void Identity_hub_id_and_paired_devices_survive_a_restart()
    {
        using var temp = new TempDir();
        string id, fingerprint;
        PairResponse local;
        using (var host = new HubHost(Config(temp.File("hub"))))
        {
            host.Start();
            id = host.HubId;
            fingerprint = host.Fingerprint;
            local = host.RegisterLocalDevice("This PC");
        }
        using var again = new HubHost(Config(temp.File("hub")));
        again.Start();
        Assert.Equal(id, again.HubId);
        Assert.Equal(fingerprint, again.Fingerprint);
        Assert.Equal("This PC", again.Store.Authenticate(local.DeviceToken)?.Name);
        Assert.True(again.Revoke(local.DeviceId));
        Assert.True(Assert.Single(again.Devices()).IsRevoked);
    }

    [Fact]
    public void Stored_settings_are_read_back_and_overrides_win()
    {
        using var temp = new TempDir();
        var dir = temp.File("hub");
        var defaults = Config(dir, port: 9000);
        Assert.Equal(defaults, HubHost.StoredConfig(dir, defaults));
        using (var host = new HubHost(defaults with { Port = 0, PublicAddresses = [new HubAddress("a.example", 1)] })) host.Start();
        var stored = HubHost.StoredConfig(dir, defaults);
        Assert.Equal(0, stored.Port);
        Assert.Equal(["a.example:1"], stored.PublicAddresses!.Select(a => a.ToString()));
        Assert.Equal("Renamed", HubHost.StoredConfig(dir, defaults, c => c with { Name = "Renamed" }).Name);
    }

    [Fact]
    public void Starting_twice_is_refused_and_stopping_is_idempotent()
    {
        using var temp = new TempDir();
        using var host = new HubHost(Config(temp.File("hub")));
        host.Start();
        Assert.Throws<InvalidOperationException>(host.Start);
        host.Stop();
        host.Stop();
        Assert.Equal(1, host.CancelAllPairingCodes() + 1);
    }

    [Fact]
    public void A_port_in_use_is_reported_as_such()
    {
        using var temp = new TempDir();
        using var first = new HubHost(Config(temp.File("a")));
        first.Start();
        using var second = new HubHost(Config(temp.File("b"), port: first.Port));
        var e = Assert.ThrowsAny<Exception>(second.Start);
        Assert.True(HubHost.IsAddressInUse(e));
    }
    private static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public void A_program_already_on_127_0_0_1_makes_the_hubs_port_in_use()
    {
        using var temp = new TempDir();
        var port = FreePort();
        using var other = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        other.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
        other.Listen();
        // The app's real configuration: every address, so phones on the network can reach it.
        using var host = new HubHost(new HubConfig(temp.File("hub"), "My PC", HubKind.Pc, port, DetectAddresses: _ => []));
        var e = Assert.ThrowsAny<Exception>(host.Start);
        Assert.True(HubHost.IsAddressInUse(e), e.ToString());
    }

    [Fact]
    public void While_the_hub_runs_no_other_program_can_take_its_port_on_127_0_0_1()
    {
        using var temp = new TempDir();
        var port = FreePort();
        using var host = new HubHost(new HubConfig(temp.File("hub"), "My PC", HubKind.Pc, port, DetectAddresses: _ => []));
        host.Start();
        using var other = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        var e = Assert.Throws<System.Net.Sockets.SocketException>(() => other.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port)));
        Assert.True(HubHost.IsAddressInUse(e), e.ToString());
    }
}
