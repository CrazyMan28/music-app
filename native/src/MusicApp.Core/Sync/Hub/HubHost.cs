using System.Globalization;
using System.Net.Sockets;

namespace MusicApp.Core.Sync.Hub;

/// <summary>Where a hub keeps its data and how it presents itself (HubConfig in HubHost.kt).</summary>
/// <param name="BlobDirectoryOverride">Where audio files live; a PC host points this at the app's own music folder.</param>
/// <param name="PublicAddresses">Addresses for pairing links; null or empty means "work them out from the network".</param>
/// <param name="DetectAddresses">How addresses are worked out (tests replace it); defaults to <see cref="NetworkAddresses.Detect"/>.</param>
/// <param name="BlobsAreLibraryFiles">The audio store is a computer's music folder: a delete is left to that computer's own sync
/// (which knows whether it holds a newer version), and <paramref name="CommitBlob"/> guards every upload into it.</param>
/// <param name="CommitBlob">Runs an upload's final move into the audio store (name, the move); the computer hosting uses it so
/// a file written by the hub is not mistaken for an edit on the computer.</param>
public sealed record HubConfig(
    string DataDirectory,
    string Name,
    string Kind = HubKind.Relay,
    int Port = HubConfig.DefaultPort,
    string BindHost = "0.0.0.0",
    string? BlobDirectoryOverride = null,
    IReadOnlyList<HubAddress>? PublicAddresses = null,
    Func<int, IReadOnlyList<HubAddress>>? DetectAddresses = null,
    bool BlobsAreLibraryFiles = false,
    Func<string, Func<PutResult>, Task<PutResult>>? CommitBlob = null)
{
    public const int DefaultPort = 8443;

    public string BlobDirectory => BlobDirectoryOverride ?? Path.Combine(DataDirectory, "blobs");
}

/// <summary>
/// A sync hub: TLS identity, record store, audio store and the HTTPS server, plus what the host needs to
/// pair devices (HubHost.kt). The data directory has the same layout as the Kotlin relay's and the old
/// PC app's (<c>identity/</c>, <c>hub.db</c>), so an existing hub keeps its identity and its devices.
/// </summary>
public sealed class HubHost : IDisposable
{
    private readonly HubServer _server;
    private readonly Lock _lock = new();
    private bool _running;
    private bool _closed;

    public HubHost(HubConfig config, Func<long>? now = null) : this(config, now, null)
    {
    }

    internal HubHost(HubConfig config, Func<long>? now, HubServerLimits? limits)
    {
        Config = config;
        OwnerOnlyFiles.CreateDirectory(config.DataDirectory);
        Identity = HubIdentity.LoadOrCreate(Path.Combine(config.DataDirectory, "identity"));
        try
        {
            Store = new HubStore(Path.Combine(config.DataDirectory, "hub.db"), now);
            Blobs = new BlobStore(config.BlobDirectory, Store);
        }
        catch
        {
            Store?.Dispose();
            Identity.Dispose();
            throw;
        }
        _server = new HubServer(Store, Blobs, Identity, config.Kind, () => Config.Name, config.Port, config.BindHost, now, null, limits)
        {
            DeleteBlobsOfDeletedSongs = !config.BlobsAreLibraryFiles,
            CommitBlob = config.CommitBlob,
        };
    }

    public HubConfig Config { get; }
    public HubIdentity Identity { get; }
    public HubStore Store { get; }
    public BlobStore Blobs { get; }

    public string Fingerprint => Identity.Fingerprint;
    public string HubId => Store.HubId;

    /// <summary>The real bound port while running (it differs from the configured one when that is 0).</summary>
    public int Port
    {
        get { lock (_lock) return _running ? _server.BoundPort : Config.Port; }
    }

    public bool IsRunning
    {
        get { lock (_lock) return _running; }
    }

    public void Start()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (_running) throw new InvalidOperationException("The hub is already running");
            // Remember how this hub presents itself, so a later process builds the same links.
            Store.MetaPut(HubStore.MetaName, Config.Name);
            Store.MetaPut(HubStore.MetaPort, Config.Port.ToString(CultureInfo.InvariantCulture));
            Store.MetaPut(HubStore.MetaAddresses, string.Join(",", (Config.PublicAddresses ?? []).Select(a => a.ToString())));
            _server.Start();
            _running = true;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (_running) _server.Stop();
            _running = false;
        }
    }

    /// <summary>A new one-time pairing link. It is a secret until used or expired: it lets a device read the whole library.</summary>
    public PairingLink CreatePairingLink(long ttlMs = SyncProtocol.PairingTokenTtlMs)
    {
        var port = Port;
        IReadOnlyList<HubAddress> addresses = Config.PublicAddresses is { Count: > 0 } given ? given
            : (Config.DetectAddresses ?? (p => NetworkAddresses.Detect(p)))(port);
        // No network at all (or a test): loopback keeps the link well formed.
        if (addresses.Count == 0) addresses = [new HubAddress("127.0.0.1", port)];
        return new PairingLink(HubId, Fingerprint, Store.CreatePairingToken(ttlMs), addresses, Config.Name, Config.Kind);
    }

    /// <summary>Withdraws one pairing code before it is used or expires (the host's "Hide code").</summary>
    public bool CancelPairingCode(string token) => Store.CancelPairingToken(token);

    public int CancelAllPairingCodes() => Store.CancelAllPairingTokens();

    /// <summary>Pairs the computer hosting the hub with itself, so it syncs through the same code path as every other device.</summary>
    public PairResponse RegisterLocalDevice(string name) => Store.RegisterLocalDevice(name);

    public IReadOnlyList<HubDevice> Devices() => Store.Devices();

    public bool Revoke(string idOrPrefix) => Store.RevokeDevice(idOrPrefix);

    /// <summary>True when starting failed because the port is taken.</summary>
    public static bool IsAddressInUse(Exception e) => e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied };

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            if (_running) _server.Stop();
            _running = false;
        }
        _server.Dispose();
        // A request that would not end still uses the store and the certificate: leave them to the finalizer.
        if (!_server.Drained) return;
        Store.Dispose();
        Identity.Dispose();
    }

    /// <summary>Reads back what a previous run stored (name, port, addresses); anything in <paramref name="overrides"/> wins.</summary>
    public static HubConfig StoredConfig(string dataDirectory, HubConfig defaults, Func<HubConfig, HubConfig>? overrides = null)
    {
        overrides ??= c => c;
        var dbFile = Path.Combine(dataDirectory, "hub.db");
        if (!File.Exists(dbFile)) return overrides(defaults);
        using var store = new HubStore(dbFile);
        var stored = defaults with
        {
            Name = store.MetaGet(HubStore.MetaName) ?? defaults.Name,
            Port = int.TryParse(store.MetaGet(HubStore.MetaPort), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p) ? p : defaults.Port,
            PublicAddresses = (store.MetaGet(HubStore.MetaAddresses) ?? "").Split(',').Select(HubAddress.TryParse).OfType<HubAddress>().ToList(),
        };
        return overrides(stored);
    }
}
