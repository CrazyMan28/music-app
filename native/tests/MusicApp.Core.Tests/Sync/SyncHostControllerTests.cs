using System.Net;
using System.Net.Sockets;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>"Host sync on this computer" against a real hub on loopback (SyncHostControllerTest.kt).</summary>
public sealed class SyncHostControllerTests : IAsyncDisposable
{
    private sealed class MemoryConnections(HubConnection? current = null) : ISyncConnectionManager
    {
        public HubConnection? Connection { get; set; } = current;
        public int Adopted { get; private set; }
        public Exception? FailOnAdopt { get; set; }

        public Task AdoptAsync(HubConnection connection, CancellationToken ct = default)
        {
            if (FailOnAdopt is { } e) throw e;
            Adopted++;
            Connection = connection;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(bool tellHub = true, CancellationToken ct = default)
        {
            Connection = null;
            return Task.CompletedTask;
        }
    }

    private readonly TempDir _root = new();
    private readonly MemoryConnections _connections = new();
    private readonly List<HubHost> _hubs = [];
    private readonly List<TcpListener> _blockers = [];
    private readonly List<SyncHostController> _controllers = [];
    private bool _enabled;
    private int _syncs;

    public async ValueTask DisposeAsync()
    {
        foreach (var c in _controllers) await c.DisposeAsync();
        foreach (var b in _blockers) b.Stop();
        foreach (var h in _hubs) h.Dispose();
        _root.Dispose();
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private SyncHostController Controller(int? port = null, MemoryConnections? connections = null)
    {
        var controller = new SyncHostController(
            connections ?? _connections,
            syncNow: () => Interlocked.Increment(ref _syncs),
            loadEnabled: () => _enabled,
            saveEnabled: v => _enabled = v,
            hubDirectory: _root.File("hub"),
            musicDirectory: _root.File("music"),
            hostName: () => "Test PC",
            new SyncHostOptions
            {
                DefaultPort = port ?? FreePort(),
                HubFactory = config =>
                {
                    var hub = new HubHost(config with { BindHost = "127.0.0.1", DetectAddresses = _ => [] });
                    _hubs.Add(hub);
                    return hub;
                },
                DetectAddresses = p => [new HubAddress("127.0.0.1", p)],
            });
        _controllers.Add(controller);
        return controller;
    }

    private static void AssertPortFree(int port)
    {
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Start();
        l.Stop();
    }

    [Fact]
    public async Task Switching_it_on_starts_the_hub_and_makes_this_computer_its_first_device()
    {
        var host = Controller();
        await host.SetEnabledAsync(true);
        var running = host.State;

        Assert.True(running.Running);
        Assert.True(running.Enabled);
        Assert.NotNull(running.Port);
        Assert.True(_enabled, "the choice is remembered");
        Assert.Equal([$"127.0.0.1:{running.Port}"], running.Addresses);

        var local = _connections.Connection!;
        Assert.True(local.IsLocalHost);
        Assert.Equal([$"127.0.0.1:{running.Port}"], local.Addresses);
        Assert.Equal("pc", local.Kind);
        Assert.Equal("Test PC", local.Name);
        // The credentials really work against the hub, so this computer syncs like any other device.
        Assert.Equal(local.DeviceId, _hubs[^1].Store.Authenticate(local.DeviceToken)!.Id);
        Assert.True(Assert.Single(running.Devices).IsThisComputer);
        Assert.Equal(1, _syncs);
        Assert.Equal(_root.File("music"), _hubs[^1].Config.BlobDirectory);
    }

    [Fact]
    public async Task A_pairing_code_is_a_single_use_link_that_the_hub_accepts()
    {
        var host = Controller();
        var changes = new List<HostState>();
        host.StateChanged += (_, s) => changes.Add(s);
        await host.SetEnabledAsync(true);
        await host.ShowPairingCodeAsync();
        var offer = host.State.Offer!;
        var link = PairingLink.Parse(offer.Link);
        Assert.Equal(_hubs[^1].HubId, link.HubId);
        Assert.Equal(_hubs[^1].Fingerprint, link.Fingerprint);
        Assert.Equal(offer.Token, link.Token);
        Assert.True(offer.Qr.Size > 20, "a real QR code was made");
        Assert.True(offer.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Assert.Contains(changes, s => s.Offer != null);

        Assert.NotNull(_hubs[^1].Store.RedeemPairingToken(link.Token, "Pixel", "android"));
        await host.RefreshAsync();
        Assert.Equal("Pixel", host.State.JustPaired);
        Assert.Null(host.State.Offer);
        Assert.Equal(["Pixel", "Test PC"], host.State.Devices.Select(d => d.Name).Order());
        Assert.Null(_hubs[^1].Store.RedeemPairingToken(link.Token, "Thief", "android"));
    }

    [Fact]
    public async Task An_expired_code_leaves_the_screen()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var host = new SyncHostController(_connections, () => { }, () => false, _ => { }, _root.File("hub"), _root.File("music"), () => "Test PC",
            new SyncHostOptions { DefaultPort = FreePort(), Now = () => now, HubFactory = c => { var h = new HubHost(c with { BindHost = "127.0.0.1" }); _hubs.Add(h); return h; }, DetectAddresses = _ => [] });
        _controllers.Add(host);
        await host.SetEnabledAsync(true);
        await host.ShowPairingCodeAsync();
        Assert.Equal(now + SyncProtocol.PairingTokenTtlMs, host.State.Offer!.ExpiresAt);
        now += SyncProtocol.PairingTokenTtlMs;
        await host.RefreshAsync();
        Assert.Null(host.State.Offer);
        Assert.Null(host.State.JustPaired);
    }

    [Fact]
    public async Task Hiding_the_code_withdraws_it_for_good()
    {
        var host = Controller();
        await host.SetEnabledAsync(true);
        await host.ShowPairingCodeAsync();
        var offer = host.State.Offer!;
        await host.HidePairingCodeAsync();
        Assert.Null(host.State.Offer);
        Assert.Null(_hubs[^1].Store.RedeemPairingToken(offer.Token, "Photographer", "android"));
        Assert.Equal(["Test PC"], host.State.Devices.Select(d => d.Name));
    }

    [Fact]
    public async Task Showing_a_new_code_withdraws_the_old_one()
    {
        var host = Controller();
        await host.SetEnabledAsync(true);
        await host.ShowPairingCodeAsync();
        var first = host.State.Offer!;
        await host.ShowPairingCodeAsync();
        var second = host.State.Offer!;
        Assert.NotEqual(first.Token, second.Token);
        Assert.Null(_hubs[^1].Store.RedeemPairingToken(first.Token, "Old", "android"));
        Assert.NotNull(_hubs[^1].Store.RedeemPairingToken(second.Token, "New", "android"));
    }

    [Fact]
    public async Task A_failure_after_the_hub_opened_does_not_leave_it_running()
    {
        var port = FreePort();
        _connections.FailOnAdopt = new IOException("disk full");
        var host = Controller(port);
        await host.SetEnabledAsync(true);
        var failed = host.State;
        Assert.False(failed.Running);
        Assert.False(failed.Busy);
        Assert.Contains("disk full", failed.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("already using", failed.Error, StringComparison.Ordinal);
        AssertPortFree(port);

        _connections.FailOnAdopt = null;
        await host.SetEnabledAsync(false);
        await host.SetEnabledAsync(true);
        Assert.True(host.State.Running);
        Assert.Null(host.State.Error);
    }

    [Fact]
    public async Task Removing_a_device_revokes_its_access_but_not_this_computers()
    {
        var host = Controller();
        await host.SetEnabledAsync(true);
        await host.ShowPairingCodeAsync();
        var link = PairingLink.Parse(host.State.Offer!.Link);
        var phone = _hubs[^1].Store.RedeemPairingToken(link.Token, "Pixel", "android")!;
        await host.RefreshAsync();
        Assert.Equal(2, host.State.Devices.Count);

        await host.RevokeAsync(_connections.Connection!.DeviceId);
        Assert.Equal(2, host.State.Devices.Count);

        await host.RevokeAsync(phone.DeviceId);
        Assert.Equal(["Test PC"], host.State.Devices.Select(d => d.Name));
        Assert.Null(_hubs[^1].Store.Authenticate(phone.DeviceToken));
    }

    [Fact]
    public async Task Switching_it_off_stops_the_hub_and_forgets_the_local_connection()
    {
        var host = Controller();
        await host.SetEnabledAsync(true);
        var port = host.State.Port!.Value;
        var own = _connections.Connection!;
        await host.ShowPairingCodeAsync();
        var offer = host.State.Offer!;

        await host.SetEnabledAsync(false);
        Assert.False(host.State.Running);
        Assert.False(host.State.Enabled);
        Assert.Null(host.State.Offer);
        Assert.Empty(host.State.Devices);
        Assert.Null(_connections.Connection);
        Assert.False(_enabled);
        AssertPortFree(port);

        using var store = new HubStore(Path.Combine(_root.File("hub"), "hub.db"));
        Assert.Null(store.Authenticate(own.DeviceToken));
        Assert.Null(store.RedeemPairingToken(offer.Token, "Late", "android"));
    }

    [Fact]
    public async Task Hosting_resumes_at_next_launch_on_the_same_port_without_adding_another_device()
    {
        var first = Controller();
        await first.SetEnabledAsync(true);
        var port = first.State.Port!.Value;
        await first.ShowPairingCodeAsync();
        var offer = first.State.Offer!;
        await first.DisposeAsync(); // the app closes; the choice stays
        Assert.True(_enabled);

        var second = Controller(FreePort());
        Assert.True(second.State.Enabled);
        await second.StartIfEnabledAsync();
        Assert.True(second.State.Running);
        Assert.Equal(port, second.State.Port);
        Assert.Equal(1, _connections.Adopted);
        Assert.Single(second.State.Devices);
        Assert.Null(_hubs[^1].Store.RedeemPairingToken(offer.Token, "Late", "android")); // a code never outlives the app
    }

    [Fact]
    public async Task Nothing_starts_at_launch_when_hosting_is_off()
    {
        var host = Controller();
        await host.StartIfEnabledAsync();
        Assert.False(host.State.Running);
        Assert.Empty(_hubs);
    }

    [Fact]
    public async Task A_taken_port_on_the_first_run_moves_to_a_free_one()
    {
        var taken = new TcpListener(IPAddress.Loopback, 0); // the same address the test hub binds: Windows lets a specific address bind over a wildcard one
        taken.Start();
        _blockers.Add(taken);
        var host = Controller(((IPEndPoint)taken.LocalEndpoint).Port);
        await host.SetEnabledAsync(true);
        Assert.True(host.State.Running);
        Assert.NotEqual(((IPEndPoint)taken.LocalEndpoint).Port, host.State.Port);
        Assert.Null(host.State.Error);
    }

    [Fact]
    public async Task A_taken_port_after_devices_paired_is_reported_not_moved()
    {
        var first = Controller();
        await first.SetEnabledAsync(true);
        var port = first.State.Port!.Value;
        await first.DisposeAsync();

        var blocker = new TcpListener(IPAddress.Loopback, port);
        blocker.Start();
        _blockers.Add(blocker);
        var second = Controller(port);
        await second.StartIfEnabledAsync();
        Assert.False(second.State.Running);
        Assert.Equal($"Another program is already using this computer's sync port ({port}). Close it, then try again.", second.State.Error);
    }

    [Fact]
    public async Task It_refuses_while_this_computer_is_syncing_with_someone_elses_hub()
    {
        var other = new HubConnection("other", "relay", "Server relay", "fp", ["10.0.0.2:8443"], "dev", "token");
        var connections = new MemoryConnections(other);
        var host = Controller(connections: connections);
        await host.SetEnabledAsync(true);
        Assert.False(host.State.Running);
        Assert.Equal("This computer is already syncing with \"Server relay\". Disconnect from it first, then host sync here.", host.State.Error);
        Assert.Same(other, connections.Connection);
        Assert.Empty(_hubs);
    }

    [Fact]
    public void The_computer_is_named_after_its_host_name()
    {
        Assert.Equal("Desktop computer", SyncHostController.DeviceName(() => "localhost"));
        Assert.Equal("Desktop computer", SyncHostController.DeviceName(() => "  "));
        Assert.Equal("Desktop computer", SyncHostController.DeviceName(() => throw new System.Net.Sockets.SocketException()));
        Assert.Equal("studio-pc", SyncHostController.DeviceName(() => "studio-pc"));
    }
    [Fact]
    public async Task Showing_a_code_returns_to_the_caller_at_once_while_addresses_are_worked_out()
    {
        using var gate = new ManualResetEventSlim();
        var detecting = 0;
        var host = new SyncHostController(_connections, () => { }, () => false, _ => { }, _root.File("hub"), _root.File("music"), () => "Test PC",
            new SyncHostOptions
            {
                DefaultPort = FreePort(),
                HubFactory = config =>
                {
                    // Working out addresses asks Tailscale, which can take seconds.
                    var hub = new HubHost(config with { BindHost = "127.0.0.1", DetectAddresses = _ => { Interlocked.Increment(ref detecting); gate.Wait(TimeSpan.FromSeconds(3)); return []; } });
                    _hubs.Add(hub);
                    return hub;
                },
                DetectAddresses = _ => [],
            });
        _controllers.Add(host);
        await host.SetEnabledAsync(true);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var showing = host.ShowPairingCodeAsync();
        var returnedAfter = watch.Elapsed;
        gate.Set();
        await showing;
        Assert.True(returnedAfter < TimeSpan.FromSeconds(1), $"the caller (the UI thread) was held for {returnedAfter}");
        Assert.Equal(1, detecting);
        Assert.NotNull(host.State.Offer);
    }
}
