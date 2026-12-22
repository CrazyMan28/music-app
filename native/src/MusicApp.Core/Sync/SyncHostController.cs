using System.Net;
using System.Net.Sockets;
using MusicApp.Core.Sync.Engine;
using MusicApp.Core.Sync.Hub;

namespace MusicApp.Core.Sync;

/// <summary>A one-time pairing code on screen: the link (what a paste-only device needs) and its QR code.</summary>
public sealed record PairingOffer(string Link, QrMatrix Qr, long ExpiresAt, string Token)
{
    /// <summary>Without the link and token: either lets a device read the whole library, so neither belongs in a log.</summary>
    public override string ToString() => $"PairingOffer {{ ExpiresAt = {ExpiresAt}, Link = <redacted>, Token = <redacted> }}";
}

/// <param name="IsThisComputer">The computer's own client of its hub: it cannot be removed from here.</param>
public sealed record PairedDevice(string Id, string Name, string Platform, long LastSeenAt, bool IsThisComputer);

/// <summary>What the "Host sync on this computer" section shows.</summary>
public sealed record HostState
{
    /// <summary>The user's choice, remembered across launches.</summary>
    public bool Enabled { get; init; }

    /// <summary>Starting or stopping.</summary>
    public bool Busy { get; init; }

    public bool Running { get; init; }
    public int? Port { get; init; }

    /// <summary>Where other devices can reach this computer, as <c>host:port</c>.</summary>
    public IReadOnlyList<string> Addresses { get; init; } = [];

    public IReadOnlyList<PairedDevice> Devices { get; init; } = [];
    public PairingOffer? Offer { get; init; }

    /// <summary>The name of the device that just used a code, shown once.</summary>
    public string? JustPaired { get; init; }

    public string? Error { get; init; }
}

/// <summary>Replaceable parts of <see cref="SyncHostController"/>.</summary>
public sealed record SyncHostOptions
{
    public Func<long>? Now { get; init; }
    public int DefaultPort { get; init; } = HubConfig.DefaultPort;
    public Func<HubConfig, HubHost>? HubFactory { get; init; }

    /// <summary>The addresses shown for this computer; defaults to <see cref="NetworkAddresses.Detect"/>.</summary>
    public Func<int, IReadOnlyList<HubAddress>>? DetectAddresses { get; init; }
}

/// <summary>
/// "Host sync on this computer" (SyncHostController.kt of the old PC app): runs the sync hub inside
/// the app and makes this computer a client of it, so it syncs through exactly the same code as the
/// phones that join. The hub runs only while the app is open; for sync that is always there, the
/// standalone relay on a server is the answer. A computer is either a host or a client of someone
/// else's hub, never both. Hub data lives where the old app kept it, so its devices stay paired.
/// </summary>
public sealed class SyncHostController : IAsyncDisposable
{
    private readonly ISyncConnectionManager _connections;
    private readonly Action _syncNow;
    private readonly Action<bool> _saveEnabled;
    private readonly string _hubDirectory;
    private readonly string _musicDirectory;
    private readonly Func<string> _hostName;
    private readonly Func<long> _now;
    private readonly int _defaultPort;
    private readonly Func<HubConfig, HubHost> _hubFactory;
    private readonly Func<int, IReadOnlyList<HubAddress>> _detectAddresses;
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly Lock _stateLock = new();
    private HostState _state;
    private HubHost? _host;
    private HashSet<string> _deviceIdsWhenOffered = [];
    private bool _disposed;

    public SyncHostController(
        ISyncConnectionManager connections,
        Action syncNow,
        Func<bool> loadEnabled,
        Action<bool> saveEnabled,
        string hubDirectory,
        string musicDirectory,
        Func<string> hostName,
        SyncHostOptions? options = null)
    {
        options ??= new SyncHostOptions();
        _connections = connections;
        _syncNow = syncNow;
        _saveEnabled = saveEnabled;
        _hubDirectory = hubDirectory;
        _musicDirectory = musicDirectory;
        _hostName = hostName;
        _now = options.Now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _defaultPort = options.DefaultPort;
        _hubFactory = options.HubFactory ?? (c => new HubHost(c));
        _detectAddresses = options.DetectAddresses ?? (p => NetworkAddresses.Detect(p));
        _state = new HostState { Enabled = loadEnabled() };
    }

    public event EventHandler<HostState>? StateChanged;

    public HostState State
    {
        get { lock (_stateLock) return _state; }
    }

    /// <summary>The hub this computer runs, while it runs.</summary>
    public HubHost? Hub => _host;

    /// <summary>This computer's name for other devices: its host name, or "Desktop computer".</summary>
    public static string DeviceName(Func<string>? hostName = null)
    {
        try
        {
            var name = (hostName ?? Dns.GetHostName)().Trim();
            return name.Length == 0 || name.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? "Desktop computer" : name;
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidOperationException)
        {
            return "Desktop computer";
        }
    }

    /// <summary>Called once at launch: hosting the user switched on stays on.</summary>
    public Task StartIfEnabledAsync() => State.Enabled ? Locked(StartLockedAsync) : Task.CompletedTask;

    public Task SetEnabledAsync(bool enabled) => Locked(async () =>
    {
        _saveEnabled(enabled);
        Update(s => s with { Enabled = enabled, Error = null, JustPaired = null });
        if (enabled) await StartLockedAsync().ConfigureAwait(false);
        else await StopLockedAsync(forgetLocalDevice: true).ConfigureAwait(false);
    });

    public Task ShowPairingCodeAsync() => Locked(() =>
    {
        if (_host is not { } running) return Task.CompletedTask;
        // One live code at a time: showing a new one withdraws the one still on screen.
        if (State.Offer is { } old) running.CancelPairingCode(old.Token);
        var link = running.CreatePairingLink();
        _deviceIdsWhenOffered = running.Devices().Where(d => !d.IsRevoked).Select(d => d.Id).ToHashSet();
        var text = link.Encode();
        Update(s => s with { Offer = new PairingOffer(text, QrCode.Encode(text), _now() + SyncProtocol.PairingTokenTtlMs, link.Token), JustPaired = null });
        return Task.CompletedTask;
    });

    /// <summary>Withdraws the code itself, not just its picture: a photo of the QR code must not pair after "Hide code".</summary>
    public Task HidePairingCodeAsync() => Locked(() =>
    {
        if (State.Offer is not { } offer) return Task.CompletedTask;
        try { _host?.CancelPairingCode(offer.Token); }
        catch (Exception e) when (IsStorageFailure(e)) { }
        Update(s => s with { Offer = null });
        return Task.CompletedTask;
    });

    public Task RevokeAsync(string deviceId) => Locked(() =>
    {
        if (deviceId == _connections.Connection?.DeviceId) return Task.CompletedTask;
        _host?.Revoke(deviceId);
        RefreshLocked();
        return Task.CompletedTask;
    });

    /// <summary>Re-reads the devices and notices a code being used or expiring; the screen calls this every few seconds while visible.</summary>
    public Task RefreshAsync() => Locked(() =>
    {
        RefreshLocked();
        return Task.CompletedTask;
    });

    // ---- internals (the mutex is held) -----------------------------------------------------------------

    private async Task StartLockedAsync()
    {
        if (_host != null) return;
        if (_connections.Connection is { IsLocalHost: false } existing)
        {
            Update(s => s with { Running = false, Error = $"This computer is already syncing with \"{existing.Name}\". Disconnect from it first, then host sync here." });
            return;
        }
        Update(s => s with { Busy = true, Error = null });
        HubHost? hosted = null;
        try
        {
            hosted = await Task.Run(OpenHub).ConfigureAwait(false);
            _host = hosted;
            await AdoptAsLocalClientAsync(hosted).ConfigureAwait(false);
            var port = hosted.Port;
            Update(s => s with { Port = port, Addresses = _detectAddresses(port).Select(a => a.ToString()).ToList() });
            // Fill in the devices before reporting "running", so the screen never shows a running host without any.
            RefreshLocked();
            Update(s => s with { Running = true });
            _syncNow();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _host = null;
            // Whatever failed after the hub opened must not leave it holding the port: a retry would be refused by this very app.
            hosted?.Dispose();
            Update(s => s with { Running = false, Port = null, Addresses = [], Error = DescribeStartFailure(e) });
        }
        finally
        {
            Update(s => s with { Busy = false });
        }
    }

    /// <summary>The port used before (paired devices remember it), 8443 the first time, or any free port if that is taken on the first run.</summary>
    private HubHost OpenHub()
    {
        Directory.CreateDirectory(_hubDirectory);
        Directory.CreateDirectory(_musicDirectory);
        var firstRun = !File.Exists(Path.Combine(_hubDirectory, "hub.db"));
        var name = _hostName();
        var defaults = new HubConfig(_hubDirectory, name, HubKind.Pc, _defaultPort, BlobDirectoryOverride: _musicDirectory);
        // The hub's audio store is this computer's music folder: deletes are left to this computer's own sync,
        // and uploads into it are recorded as synced, not mistaken for edits made here.
        Func<string, Func<PutResult>, Task<PutResult>>? commit = _connections is IHubFileGuard guard ? (n, c) => guard.CommitHubFileAsync(n, c) : null;
        var config = HubHost.StoredConfig(_hubDirectory, defaults, c => c with
        {
            Name = name, BlobDirectoryOverride = _musicDirectory, BlobsAreLibraryFiles = true, CommitBlob = commit,
        });
        try
        {
            return StartHub(config);
        }
        catch (Exception e) when (firstRun && IsAddressInUse(e))
        {
            // Only a hub that has never been paired may move: the stored port is part of every paired device's link.
            return StartHub(config with { Port = FreePort() });
        }
    }

    private HubHost StartHub(HubConfig config)
    {
        var hub = _hubFactory(config);
        try
        {
            hub.Start();
            return hub;
        }
        catch
        {
            hub.Dispose();
            throw;
        }
    }

    /// <summary>Registers this computer in its own hub, unless it already is, and has the engine use it.</summary>
    private async Task AdoptAsLocalClientAsync(HubHost hub)
    {
        var address = $"127.0.0.1:{hub.Port}";
        var current = _connections.Connection;
        if (current != null && current.HubId == hub.HubId && current.Fingerprint == hub.Fingerprint && current.Addresses.SequenceEqual([address])) return;
        var name = _hostName();
        var registered = hub.RegisterLocalDevice(name);
        await _connections.AdoptAsync(new HubConnection(hub.HubId, HubKind.Pc, name, hub.Fingerprint, [address], registered.DeviceId, registered.DeviceToken, IsLocalHost: true)).ConfigureAwait(false);
    }

    private async Task StopLockedAsync(bool forgetLocalDevice)
    {
        var running = _host;
        _host = null;
        if (running != null)
        {
            try { running.CancelAllPairingCodes(); }
            catch (Exception e) when (IsStorageFailure(e)) { }
            if (forgetLocalDevice && _connections.Connection is { IsLocalHost: true } own)
            {
                try { running.Revoke(own.DeviceId); }
                catch (Exception e) when (IsStorageFailure(e)) { }
            }
            running.Dispose();
        }
        // The library stays; only the link to a hub that is no longer there goes.
        if (forgetLocalDevice && _connections.Connection is { IsLocalHost: true }) await _connections.DisconnectAsync(tellHub: false).ConfigureAwait(false);
        Update(s => s with { Running = false, Port = null, Addresses = [], Devices = [], Offer = null });
    }

    private void RefreshLocked()
    {
        if (_host is not { } running) return;
        IReadOnlyList<HubDevice> devices;
        try { devices = running.Devices(); }
        catch (Exception e) when (IsStorageFailure(e)) { return; }
        var own = _connections.Connection?.DeviceId;
        var active = devices.Where(d => !d.IsRevoked).ToList();
        var offer = State.Offer;
        var newcomer = offer != null ? active.FirstOrDefault(d => !_deviceIdsWhenOffered.Contains(d.Id)) : null;
        var expired = offer != null && _now() >= offer.ExpiresAt;
        Update(s => s with
        {
            Devices = active.Select(d => new PairedDevice(d.Id, d.Name, d.Platform, d.LastSeenAt, d.Id == own)).ToList(),
            // A code is single use: once used, or expired, it must not stay on screen.
            Offer = newcomer != null || expired ? null : s.Offer,
            JustPaired = newcomer?.Name ?? s.JustPaired,
        });
    }

    /// <summary>Runs <paramref name="work"/> on the thread pool, one at a time: it reads the hub's database, opens sockets and asks Tailscale, never on the UI thread.</summary>
    private async Task Locked(Func<Task> work)
    {
        await _mutex.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            await Task.Run(work).ConfigureAwait(false);
        }
        finally
        {
            _mutex.Release();
        }
    }

    private void Update(Func<HostState, HostState> change)
    {
        HostState now;
        lock (_stateLock)
        {
            _state = change(_state);
            now = _state;
        }
        StateChanged?.Invoke(this, now);
    }

    private static bool IsAddressInUse(Exception e)
    {
        for (var x = e; x != null; x = x.InnerException)
            if (HubHost.IsAddressInUse(x)) return true;
        return false;
    }

    private static bool IsStorageFailure(Exception e) => e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or ObjectDisposedException;

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private string DescribeStartFailure(Exception e) =>
        IsAddressInUse(e)
            ? $"Another program is already using this computer's sync port ({StoredPortHint()}). Close it, then try again."
            : $"Couldn't start sync hosting: {e.Message}";

    private int StoredPortHint()
    {
        try { return HubHost.StoredConfig(_hubDirectory, new HubConfig(_hubDirectory, _hostName(), Port: _defaultPort)).Port; }
        catch (Exception e) when (IsStorageFailure(e)) { return _defaultPort; }
    }

    /// <summary>
    /// The app is closing: stops serving but keeps the setting, so hosting resumes next launch. A code
    /// on screen must not outlive the app: it could still be used when hosting resumes.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _mutex.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            if (_host is { } running)
            {
                try { running.CancelAllPairingCodes(); }
                catch (Exception e) when (IsStorageFailure(e)) { }
                running.Dispose();
                _host = null;
            }
        }
        finally
        {
            _mutex.Release();
        }
    }
}
