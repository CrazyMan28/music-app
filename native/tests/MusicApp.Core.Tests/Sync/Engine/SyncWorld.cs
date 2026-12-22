using Microsoft.Data.Sqlite;
using MusicApp.Core.Library;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync.Engine;

/// <summary>Synced preferences kept in memory, with the real defaults.</summary>
internal sealed class FakeSyncedPreferences : ISyncedPreferences
{
    private readonly Dictionary<string, string> _values = new()
    {
        [SyncedPreferenceKeys.LibrarySort] = "RECENT",
        [SyncedPreferenceKeys.ArtworkBackdrop] = "true",
        [SyncedPreferenceKeys.RecentSearches] = "",
        [SyncedPreferenceKeys.RecentPrompts] = "",
        [SyncedPreferenceKeys.ThemeMode] = "SYSTEM",
        [SyncedPreferenceKeys.DiscordPresence] = "false",
    };

    public event EventHandler? Changed;

    public IReadOnlyDictionary<string, string> Read()
    {
        lock (_values) return new Dictionary<string, string>(_values);
    }

    public void Apply(string key, string value)
    {
        lock (_values) _values[key] = value;
    }

    public void Set(string key, string value)
    {
        lock (_values) _values[key] = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string? this[string key] { get { lock (_values) return _values.GetValueOrDefault(key); } }
}

/// <summary>One device: its own library database and music folder, and an engine.</summary>
internal sealed class Device : IDisposable
{
    private readonly TempDir _dir = new();
    public long Clock = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public Device(string name)
    {
        Name = name;
        MusicDir = _dir.File("music");
        Directory.CreateDirectory(MusicDir);
        DatabaseFile = _dir.File("music-app.db");
        Store = SqliteLibraryStore.Open(DatabaseFile, new LibraryStoreOptions { Clock = () => DateTimeOffset.FromUnixTimeMilliseconds(Clock) });
        Engine = NewEngine();
    }

    public string Name { get; }
    public string MusicDir { get; }
    public string DatabaseFile { get; }
    public SqliteLibraryStore Store { get; private set; }
    public InMemorySyncCredentialStore Credentials { get; } = new();
    public FakeSyncedPreferences Prefs { get; } = new();
    public SyncEngine Engine { get; private set; }

    public SyncEngine NewEngine() => new(Store, Credentials, Prefs, MusicDir, new SyncEngineOptions { Now = () => Clock, ProbeTimeout = TimeSpan.FromSeconds(5) });

    /// <summary>Moves the clock on, so edits get distinct stamps.</summary>
    public void Tick(long ms = 1_000) => Clock += ms;

    public async Task<Song> AddSongAsync(string videoId, byte[] audio, string title = "Song", string artist = "Artist", long durationMs = 180_000)
    {
        var file = Path.Combine(MusicDir, videoId + ".m4a");
        await File.WriteAllBytesAsync(file, audio);
        return await Store.AddSongAsync(new NewSong(title, artist, videoId, file, durationMs, "https://i.ytimg.com/" + videoId));
    }

    public async Task<SyncSummary> SyncAsync()
    {
        var outcome = await Engine.RunOnceAsync();
        return Assert.IsType<SyncOutcome.Success>(outcome).Summary;
    }

    public SqliteConnection Sql()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabaseFile, Pooling = false }.ToString());
        c.Open();
        using var fk = c.CreateCommand();
        fk.CommandText = "PRAGMA foreign_keys = ON";
        fk.ExecuteNonQuery();
        return c;
    }

    public long Exec(string sql, params (string, object?)[] args)
    {
        using var c = Sql();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql + "; SELECT last_insert_rowid();";
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public List<string> Rows(string sql)
    {
        using var c = Sql();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read())
            rows.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "null" : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
        return rows;
    }

    /// <summary>Re-opens the database and the engine, like an app restart.</summary>
    public void Restart()
    {
        Engine.Dispose();
        Store.Dispose();
        Store = SqliteLibraryStore.Open(DatabaseFile, new LibraryStoreOptions { Clock = () => DateTimeOffset.FromUnixTimeMilliseconds(Clock) });
        Engine = NewEngine();
    }

    public void Dispose()
    {
        Engine.Dispose();
        Store.Dispose();
        _dir.Dispose();
    }
}

/// <summary>A hub on a loopback port and any number of devices paired with it.</summary>
internal sealed class SyncWorld : IDisposable
{
    private readonly TempDir _hubDir = new();
    private readonly List<Device> _devices = [];

    public SyncWorld()
    {
        Hub = new HubHost(new HubConfig(_hubDir.File("hub"), "Test hub", HubKind.Relay, 0, "127.0.0.1", DetectAddresses: _ => []));
        Hub.Start();
    }

    public HubHost Hub { get; }

    public async Task<Device> PairedDeviceAsync(string name)
    {
        var device = new Device(name);
        _devices.Add(device);
        var result = await device.Engine.PairAsync(Hub.CreatePairingLink(), name, "test");
        Assert.IsType<PairResult.Success>(result);
        return device;
    }

    public Device UnpairedDevice(string name)
    {
        var device = new Device(name);
        _devices.Add(device);
        return device;
    }

    public void Dispose()
    {
        foreach (var d in _devices) d.Dispose();
        Hub.Dispose();
        _hubDir.Dispose();
    }

    public static byte[] Audio(int seed, int size = 40_000) => Enumerable.Range(0, size).Select(i => (byte)((i * 31 + seed * 7) % 256)).ToArray();
}
