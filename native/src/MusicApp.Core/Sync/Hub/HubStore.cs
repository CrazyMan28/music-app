using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace MusicApp.Core.Sync.Hub;

/// <summary>A device paired with this hub.</summary>
public sealed record HubDevice(string Id, string Name, string Platform, long CreatedAt, long LastSeenAt, long? RevokedAt)
{
    public bool IsRevoked => RevokedAt != null;
}

/// <summary>A push the hub refuses outright (as opposed to one record losing a conflict).</summary>
public sealed class InvalidRecordException(string message) : ArgumentException(message);

/// <summary>
/// Everything the hub remembers, in one SQLite file (<c>hub.db</c>, the same schema as the Kotlin
/// relay's HubStore so the old app's file opens as it is): records, paired devices, pairing codes, meta
/// and the audio hash cache. Records are opaque last-writer-wins entries keyed by (type, key).
/// WAL with a busy timeout, every write in one transaction under one lock. Thread-safe.
/// </summary>
public sealed class HubStore : IDisposable
{
    public const string MetaName = "cfg.name";
    public const string MetaPort = "cfg.port";
    public const string MetaAddresses = "cfg.addresses";
    private const string MetaHubId = "hub_id";
    private const string MetaSeq = "seq";

    private const long DayMs = 24L * 60 * 60 * 1000;
    private const long LastSeenResolutionMs = 60_000;
    private const int MaxName = 64;
    public const int MinIdPrefix = 6;
    private const int MaxKey = 512;
    private const int MaxFieldsChars = 256 * 1024;

    private const string DeviceSelect = "SELECT id, name, platform, created_at, last_seen_at, revoked_at FROM devices";
    private const string RecordSelect = "SELECT type, key, modified_at, device_id, deleted, fields, seq FROM records";

    private static readonly string[] Schema =
    [
        "CREATE TABLE IF NOT EXISTS records (type TEXT NOT NULL, key TEXT NOT NULL, modified_at INTEGER NOT NULL, device_id TEXT NOT NULL, deleted INTEGER NOT NULL, fields TEXT NOT NULL, seq INTEGER NOT NULL, PRIMARY KEY (type, key))",
        "CREATE UNIQUE INDEX IF NOT EXISTS records_seq ON records (seq)",
        "CREATE TABLE IF NOT EXISTS devices (id TEXT PRIMARY KEY, name TEXT NOT NULL, platform TEXT NOT NULL, token_hash TEXT NOT NULL UNIQUE, created_at INTEGER NOT NULL, last_seen_at INTEGER NOT NULL, revoked_at INTEGER)",
        "CREATE TABLE IF NOT EXISTS pairing_tokens (hash TEXT PRIMARY KEY, expires_at INTEGER NOT NULL, used_at INTEGER)",
        "CREATE TABLE IF NOT EXISTS meta (k TEXT PRIMARY KEY, v TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS blob_hashes (name TEXT PRIMARY KEY, bytes INTEGER NOT NULL, mtime INTEGER NOT NULL, sha256 TEXT NOT NULL)",
    ];

    private readonly Lock _lock = new();
    private readonly SqliteConnection _db;
    private readonly Func<long> _now;
    private bool _closed;

    public HubStore(string dbFile, Func<long>? now = null)
    {
        _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        // The library's records (AI chats included) are in here: the folder is 0700 and the file 0600 before SQLite opens it.
        var full = Path.GetFullPath(dbFile);
        if (Path.GetDirectoryName(full) is { Length: > 0 } dir) OwnerOnlyFiles.CreateDirectory(dir);
        if (!File.Exists(full)) OwnerOnlyFiles.Write(full, []);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = full, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL");
        Exec("PRAGMA busy_timeout=5000");
        Exec("PRAGMA synchronous=NORMAL");
        foreach (var sql in Schema) Exec(sql);
        HubId = MetaGet(MetaHubId) ?? NewHubId();
    }

    private string NewHubId()
    {
        var id = Guid.NewGuid().ToString();
        MetaPut(MetaHubId, id);
        return id;
    }

    public string HubId { get; }

    // ---- meta -------------------------------------------------------------------------------------

    public string? MetaGet(string key)
    {
        lock (_lock) return Scalar("SELECT v FROM meta WHERE k = $k", ("$k", key)) as string;
    }

    public void MetaPut(string key, string value)
    {
        lock (_lock) Exec("INSERT INTO meta (k, v) VALUES ($k, $v) ON CONFLICT(k) DO UPDATE SET v = excluded.v", ("$k", key), ("$v", value));
    }

    // ---- pairing and devices ----------------------------------------------------------------------

    /// <summary>A one-time pairing code, valid for <paramref name="ttlMs"/>. Only its hash is stored.</summary>
    public string CreatePairingToken(long ttlMs = SyncProtocol.PairingTokenTtlMs)
    {
        lock (_lock)
        {
            var token = RandomToken(16);
            var current = _now();
            Exec("DELETE FROM pairing_tokens WHERE expires_at < $t", ("$t", current - DayMs));
            Exec("INSERT INTO pairing_tokens (hash, expires_at, used_at) VALUES ($h, $e, NULL)", ("$h", SyncJson.Sha256Hex(token)), ("$e", current + ttlMs));
            return token;
        }
    }

    /// <summary>
    /// Exchanges a pairing code for a device token; null when the code is unknown, used or expired
    /// (the caller must not say which). The claim is one conditional UPDATE, so a code works once.
    /// </summary>
    public PairResponse? RedeemPairingToken(string token, string deviceName, string platform)
    {
        lock (_lock)
        {
            var now = _now();
            var claimed = InTransaction(() => Exec("UPDATE pairing_tokens SET used_at = $u WHERE hash = $h AND used_at IS NULL AND expires_at > $n",
                ("$u", now), ("$h", SyncJson.Sha256Hex(token.Trim())), ("$n", now)) == 1);
            return claimed ? NewDevice(deviceName, platform) : null;
        }
    }

    /// <summary>Withdraws an unused code (the host's "Hide code"). True if a live code was withdrawn.</summary>
    public bool CancelPairingToken(string token)
    {
        lock (_lock)
            return Exec("UPDATE pairing_tokens SET used_at = $u WHERE hash = $h AND used_at IS NULL", ("$u", _now()), ("$h", SyncJson.Sha256Hex(token.Trim()))) == 1;
    }

    /// <summary>Withdraws every unused, unexpired code.</summary>
    public int CancelAllPairingTokens()
    {
        lock (_lock)
        {
            var now = _now();
            return Exec("UPDATE pairing_tokens SET used_at = $u WHERE used_at IS NULL AND expires_at > $n", ("$u", now), ("$n", now));
        }
    }

    /// <summary>Pairs the computer that hosts the hub with itself, without a code.</summary>
    public PairResponse RegisterLocalDevice(string name, string platform = "desktop")
    {
        lock (_lock) return NewDevice(name, platform);
    }

    private PairResponse NewDevice(string name, string platform)
    {
        var deviceId = Guid.NewGuid().ToString();
        var deviceToken = RandomToken(32);
        var current = _now();
        Exec("INSERT INTO devices (id, name, platform, token_hash, created_at, last_seen_at, revoked_at) VALUES ($i, $n, $p, $h, $c, $c, NULL)",
            ("$i", deviceId), ("$n", Bounded(name, "Device")), ("$p", Bounded(platform, "unknown")), ("$h", SyncJson.Sha256Hex(deviceToken)), ("$c", current));
        return new PairResponse(deviceId, deviceToken, HubId, MetaGet(MetaName) ?? "MusicApp hub");
    }

    private static string Bounded(string value, string fallback)
    {
        var trimmed = value.Trim();
        if (trimmed.Length > MaxName) trimmed = trimmed[..MaxName];
        return trimmed.Length == 0 ? fallback : trimmed;
    }

    /// <summary>The device a bearer token belongs to, or null for an unknown or revoked token.</summary>
    public HubDevice? Authenticate(string deviceToken)
    {
        lock (_lock)
        {
            var device = QueryDevices(DeviceSelect + " WHERE token_hash = $h", ("$h", SyncJson.Sha256Hex(deviceToken))).FirstOrDefault();
            if (device == null || device.IsRevoked) return null;
            var current = _now();
            if (current - device.LastSeenAt > LastSeenResolutionMs)
                Exec("UPDATE devices SET last_seen_at = $t WHERE id = $i", ("$t", current), ("$i", device.Id));
            return device;
        }
    }

    public IReadOnlyList<HubDevice> Devices()
    {
        lock (_lock) return QueryDevices(DeviceSelect + " ORDER BY created_at ASC");
    }

    /// <summary>Revokes by full id or an unambiguous prefix of at least <see cref="MinIdPrefix"/> characters.</summary>
    public bool RevokeDevice(string idOrPrefix)
    {
        lock (_lock)
        {
            var active = QueryDevices(DeviceSelect + " ORDER BY created_at ASC").Where(d => !d.IsRevoked).ToList();
            var target = active.FirstOrDefault(d => d.Id == idOrPrefix);
            if (target == null && idOrPrefix.Length >= MinIdPrefix)
            {
                var matches = active.Where(d => d.Id.StartsWith(idOrPrefix, StringComparison.Ordinal)).ToList();
                if (matches.Count == 1) target = matches[0];
            }
            if (target == null) return false;
            return Exec("UPDATE devices SET revoked_at = $t WHERE id = $i AND revoked_at IS NULL", ("$t", _now()), ("$i", target.Id)) == 1;
        }
    }

    // ---- records ----------------------------------------------------------------------------------

    /// <summary>Pull: records changed after <paramref name="since"/>, oldest first. Tombstones are never purged.</summary>
    public ChangesResponse ChangesSince(long since, int limit)
    {
        lock (_lock)
        {
            var pageSize = Math.Clamp(limit, 1, SyncProtocol.MaxRecordsPerPull);
            var rows = QueryRecords(RecordSelect + " WHERE seq > $s ORDER BY seq ASC LIMIT $l", ("$s", since), ("$l", pageSize + 1));
            var page = rows.Take(pageSize).ToList();
            return new ChangesResponse(page, page.Count > 0 ? page[^1].Seq : since, rows.Count > pageSize);
        }
    }

    /// <summary>
    /// Push: each record wins or loses by version; a loser reports the winner. Validated up front, one
    /// transaction, so a bad record rejects the whole push. The authenticated device authors the change.
    /// </summary>
    public IReadOnlyList<PushResult> Push(string deviceId, IReadOnlyList<SyncRecord> records)
    {
        lock (_lock)
        {
            if (records.Count > SyncProtocol.MaxRecordsPerPush) throw new InvalidRecordException("Too many records in one push");
            var current = _now();
            var prepared = records.Select(r =>
            {
                Validate(r);
                return r with
                {
                    DeviceId = deviceId,
                    ModifiedAt = RecordVersion.ClampModifiedAt(r.ModifiedAt, current),
                    FieldsOrNull = r.Deleted ? [] : r.Fields,
                    Seq = 0,
                };
            }).ToList();
            return InTransaction(() => prepared.Select(incoming =>
            {
                var existing = QueryRecords(RecordSelect + " WHERE type = $t AND key = $k", ("$t", incoming.Type), ("$k", incoming.Key)).FirstOrDefault();
                if (existing == null || incoming.Version.IsNewerThan(existing.Version))
                {
                    Upsert(incoming with { Seq = NextSeq() });
                    return new PushResult(incoming.Type, incoming.Key, PushStatus.Accepted);
                }
                // The very same version again (a retry after a lost response): nothing to do.
                if (incoming.Version == existing.Version) return new PushResult(incoming.Type, incoming.Key, PushStatus.Accepted);
                return new PushResult(incoming.Type, incoming.Key, PushStatus.Superseded, existing);
            }).ToList());
        }
    }

    /// <summary>The record stored for (type, key), tombstones included.</summary>
    public SyncRecord? Record(string type, string key)
    {
        lock (_lock) return QueryRecords(RecordSelect + " WHERE type = $t AND key = $k", ("$t", type), ("$k", key)).FirstOrDefault();
    }

    // ---- audio hash cache ---------------------------------------------------------------------------

    public string? CachedBlobHash(string name, long bytes, long mtime)
    {
        lock (_lock) return Scalar("SELECT sha256 FROM blob_hashes WHERE name = $n AND bytes = $b AND mtime = $m", ("$n", name), ("$b", bytes), ("$m", mtime)) as string;
    }

    public void CacheBlobHash(string name, long bytes, long mtime, string sha256)
    {
        lock (_lock)
            Exec("INSERT INTO blob_hashes (name, bytes, mtime, sha256) VALUES ($n, $b, $m, $s) ON CONFLICT(name) DO UPDATE SET bytes = excluded.bytes, mtime = excluded.mtime, sha256 = excluded.sha256",
                ("$n", name), ("$b", bytes), ("$m", mtime), ("$s", sha256));
    }

    public void ForgetBlobHash(string name)
    {
        lock (_lock) Exec("DELETE FROM blob_hashes WHERE name = $n", ("$n", name));
    }

    /// <summary>Moves the write-ahead log into the main file (tests and shutdown).</summary>
    internal void Checkpoint()
    {
        lock (_lock) Exec("PRAGMA wal_checkpoint(TRUNCATE)");
    }

    /// <summary>Safe to call twice.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            _db.Dispose();
        }
    }

    // ---- internals ------------------------------------------------------------------------------------

    private static void Validate(SyncRecord record)
    {
        if (!RecordTypes.All.Contains(record.Type)) throw new InvalidRecordException("Unknown record type");
        if (record.Key.Length == 0 || record.Key.Length > MaxKey) throw new InvalidRecordException("Invalid record key");
        if (record.ModifiedAt < 0) throw new InvalidRecordException("Invalid timestamp");
        if (!record.Deleted && SyncJson.Print(record.Fields).Length > MaxFieldsChars) throw new InvalidRecordException("Record is too large");
    }

    private long NextSeq()
    {
        var next = (long.TryParse(MetaGet(MetaSeq), out var s) ? s : 0L) + 1;
        MetaPut(MetaSeq, next.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return next;
    }

    private void Upsert(SyncRecord r) =>
        Exec("""
            INSERT INTO records (type, key, modified_at, device_id, deleted, fields, seq) VALUES ($t, $k, $m, $d, $x, $f, $s)
            ON CONFLICT(type, key) DO UPDATE SET modified_at = excluded.modified_at, device_id = excluded.device_id,
                deleted = excluded.deleted, fields = excluded.fields, seq = excluded.seq
            """,
            ("$t", r.Type), ("$k", r.Key), ("$m", r.ModifiedAt), ("$d", r.DeviceId), ("$x", r.Deleted ? 1 : 0), ("$f", SyncJson.Print(r.Fields)), ("$s", r.Seq));

    private List<SyncRecord> QueryRecords(string sql, params (string, object)[] args)
    {
        using var cmd = Command(sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<SyncRecord>();
        while (r.Read())
            list.Add(new SyncRecord(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetInt64(4) == 1, SyncJson.ParseObject(r.GetString(5)), r.GetInt64(6)));
        return list;
    }

    private List<HubDevice> QueryDevices(string sql, params (string, object)[] args)
    {
        using var cmd = Command(sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<HubDevice>();
        while (r.Read())
            list.Add(new HubDevice(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4), r.IsDBNull(5) ? null : r.GetInt64(5)));
        return list;
    }

    private T InTransaction<T>(Func<T> work)
    {
        Exec("BEGIN IMMEDIATE");
        try
        {
            var result = work();
            Exec("COMMIT");
            return result;
        }
        catch
        {
            try { Exec("ROLLBACK"); } catch (SqliteException) { }
            throw;
        }
    }

    private SqliteCommand Command(string sql, (string Name, object Value)[] args)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        return cmd;
    }

    private int Exec(string sql, params (string, object)[] args)
    {
        using var cmd = Command(sql, args);
        return cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql, params (string, object)[] args)
    {
        using var cmd = Command(sql, args);
        return cmd.ExecuteScalar();
    }

    private static string RandomToken(int bytes) => PinnedTls.Base64Url(RandomNumberGenerator.GetBytes(bytes));
}
