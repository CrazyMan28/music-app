using Microsoft.Data.Sqlite;

namespace MusicApp.Core.Ai;

public sealed record ChatStoreOptions
{
    /// <summary>Clock for createdAt/updatedAt (epoch milliseconds in the file). Defaults to <see cref="DateTimeOffset.UtcNow"/>.</summary>
    public Func<DateTimeOffset>? Clock { get; init; }

    /// <summary>Open read-only (the library was written by a newer app); every change throws <see cref="InvalidOperationException"/>.</summary>
    public bool ReadOnly { get; init; }
}

/// <summary>
/// <see cref="IChatStore"/> and <see cref="ILabelStore"/> over the library file the old PC app and the phone share
/// (Room schema v3: <c>chat_sessions</c>, <c>chat_messages</c>, <c>labels</c>, <c>song_labels</c>). Opens its own
/// connection to the file the library store already created and upgraded (WAL, so both can work at once); it
/// never creates, alters or drops anything. Semantics follow ChatRepository.kt, ChatDao.kt and LabelRepository.kt.
/// One operation at a time, so every member is thread-safe.
/// </summary>
public sealed class SqliteChatStore : IChatStore, ILabelStore, IDisposable
{
    public const string DefaultTitle = "New chat";

    private readonly SqliteConnection _db;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<DateTimeOffset> _clock;
    private readonly bool _readOnly;
    private bool _disposed;

    private SqliteChatStore(SqliteConnection db, ChatStoreOptions options)
    {
        _db = db;
        _readOnly = options.ReadOnly;
        _clock = options.Clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Opens <paramref name="databaseFile"/>, which must already hold the library schema.</summary>
    public static SqliteChatStore Open(string databaseFile, ChatStoreOptions? options = null)
    {
        options ??= new ChatStoreOptions();
        var mode = options.ReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite;
        var cs = new SqliteConnectionStringBuilder { DataSource = databaseFile, Mode = mode, Pooling = false, ForeignKeys = options.ReadOnly ? null : true };
        var db = new SqliteConnection(cs.ToString());
        db.Open();
        try
        {
            Execute(db, options.ReadOnly ? "PRAGMA query_only = ON" : "PRAGMA busy_timeout = 5000");
            return new SqliteChatStore(db, options);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public event EventHandler<long>? Changed;

    /// <summary>Rows were written through another connection (sync): tells listeners with session id 0, "any".</summary>
    internal void NotifyChangedElsewhere() => Changed?.Invoke(this, 0);

    private long Now => _clock().ToUnixTimeMilliseconds();

    // ---- sessions -------------------------------------------------------------------------------

    public Task<IReadOnlyList<ChatSession>> GetSessionsAsync(CancellationToken ct = default) =>
        Read<IReadOnlyList<ChatSession>>(ct, () => QuerySessions("SELECT id, title, createdAt, updatedAt FROM chat_sessions ORDER BY updatedAt DESC"));

    public Task<ChatSession?> FindSessionAsync(long id, CancellationToken ct = default) =>
        Read(ct, () => FindSession(id));

    public Task<long> CreateSessionAsync(string title = DefaultTitle, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            var now = Now;
            var id = Insert("INSERT INTO chat_sessions (title, createdAt, updatedAt) VALUES ($t, $n, $n)", ("$t", title), ("$n", now));
            return (id, id);
        });

    public Task RenameSessionAsync(long id, string title, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            var clean = title.Trim();
            NonQuery("UPDATE chat_sessions SET title = $t, updatedAt = $n WHERE id = $id",
                ("$t", clean.Length == 0 ? DefaultTitle : clean), ("$n", Now), ("$id", id));
            return (id, true);
        });

    public Task DeleteSessionAsync(long id, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            NonQuery("DELETE FROM chat_messages WHERE sessionId = $id", ("$id", id));
            NonQuery("DELETE FROM chat_sessions WHERE id = $id", ("$id", id));
            return (id, true);
        });

    public Task MaybeAutoTitleAsync(long sessionId, string firstUserText, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            if (FindSession(sessionId) is not { Title: DefaultTitle }) return (sessionId, false);
            var title = firstUserText.Trim().Replace('\n', ' ');
            if (title.Length > 48) title = title[..48];
            if (string.IsNullOrWhiteSpace(title)) title = DefaultTitle;
            NonQuery("UPDATE chat_sessions SET title = $t, updatedAt = $n WHERE id = $id", ("$t", title), ("$n", Now), ("$id", sessionId));
            return (sessionId, true);
        });

    // ---- messages -------------------------------------------------------------------------------

    public Task<long> AppendMessageAsync(long sessionId, string role, string content, string? toolCallsJson = null,
        string? toolCallId = null, string? toolName = null, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            var now = Now;
            var id = Insert("""
                INSERT INTO chat_messages (sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt)
                VALUES ($s, $r, $c, $tc, $ti, $tn, $n)
                """, ("$s", sessionId), ("$r", role), ("$c", content), ("$tc", toolCallsJson), ("$ti", toolCallId), ("$tn", toolName), ("$n", now));
            NonQuery("UPDATE chat_sessions SET updatedAt = $n WHERE id = $id", ("$n", now), ("$id", sessionId));
            return (sessionId, id);
        });

    public Task DeleteMessageAsync(long id, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            var session = Scalar("SELECT sessionId FROM chat_messages WHERE id = $id", ("$id", id)) ?? -1;
            NonQuery("DELETE FROM chat_messages WHERE id = $id", ("$id", id));
            return (session, true);
        });

    public Task DeleteFromMessageAsync(long sessionId, long fromMessageId, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            NonQuery("DELETE FROM chat_messages WHERE sessionId = $s AND id >= $from", ("$s", sessionId), ("$from", fromMessageId));
            return (sessionId, true);
        });

    public Task<IReadOnlyList<StoredChatMessage>> GetMessagesAsync(long sessionId, CancellationToken ct = default) =>
        Read<IReadOnlyList<StoredChatMessage>>(ct, () =>
        {
            using var cmd = Command("""
                SELECT id, sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt
                FROM chat_messages WHERE sessionId = $s ORDER BY createdAt ASC, id ASC
                """, ("$s", sessionId));
            using var r = cmd.ExecuteReader();
            var list = new List<StoredChatMessage>();
            while (r.Read())
            {
                list.Add(new StoredChatMessage(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6),
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(7))));
            }
            return list;
        });

    // ---- labels ---------------------------------------------------------------------------------

    public Task<IReadOnlyList<SongLabel>> GetLabelsAsync(CancellationToken ct = default) =>
        Read<IReadOnlyList<SongLabel>>(ct, () =>
        {
            using var cmd = Command("SELECT id, name FROM labels ORDER BY name COLLATE NOCASE ASC");
            using var r = cmd.ExecuteReader();
            var list = new List<SongLabel>();
            while (r.Read()) list.Add(new SongLabel(r.GetInt64(0), r.GetString(1)));
            return list;
        });

    public Task<SongLabel> AddLabelToSongAsync(long songId, string labelName, CancellationToken ct = default)
    {
        var name = labelName.Trim();
        if (name.Length == 0) throw new ArgumentException("Label name cannot be blank.", nameof(labelName));
        return Write(ct, () =>
        {
            if (Scalar("SELECT id FROM songs WHERE id = $id", ("$id", songId)) is null)
                throw new InvalidOperationException($"Song {songId} not found.");
            var label = FindLabel(name);
            if (label is null)
            {
                var id = Insert("INSERT INTO labels (name, createdAt) VALUES ($n, $t)", ("$n", name), ("$t", Now));
                label = new SongLabel(id, name);
            }
            NonQuery("INSERT OR IGNORE INTO song_labels (songId, labelId, addedAt) VALUES ($s, $l, $t)", ("$s", songId), ("$l", label.Id), ("$t", Now));
            return (-1L, label);
        });
    }

    public Task<bool> RemoveLabelFromSongAsync(long songId, string labelName, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            if (FindLabel(labelName.Trim()) is not { } label) return (-1L, false);
            NonQuery("DELETE FROM song_labels WHERE songId = $s AND labelId = $l", ("$s", songId), ("$l", label.Id));
            return (-1L, true);
        });

    public Task<IReadOnlyList<long>> SongIdsWithLabelAsync(string labelName, CancellationToken ct = default) =>
        Read<IReadOnlyList<long>>(ct, () =>
        {
            if (FindLabel(labelName.Trim()) is not { } label) return [];
            using var cmd = Command("SELECT songId FROM song_labels WHERE labelId = $l", ("$l", label.Id));
            using var r = cmd.ExecuteReader();
            var ids = new List<long>();
            while (r.Read()) ids.Add(r.GetInt64(0));
            return ids;
        });

    private SongLabel? FindLabel(string name)
    {
        using var cmd = Command("SELECT id, name FROM labels WHERE name = $n COLLATE NOCASE LIMIT 1", ("$n", name));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new SongLabel(r.GetInt64(0), r.GetString(1)) : null;
    }

    // ---- plumbing -------------------------------------------------------------------------------

    private ChatSession? FindSession(long id) =>
        QuerySessions("SELECT id, title, createdAt, updatedAt FROM chat_sessions WHERE id = $id", ("$id", id)).FirstOrDefault();

    private List<ChatSession> QuerySessions(string sql, params (string, object?)[] args)
    {
        using var cmd = Command(sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<ChatSession>();
        while (r.Read())
        {
            list.Add(new ChatSession(r.GetInt64(0), r.GetString(1),
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3))));
        }
        return list;
    }

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private void NonQuery(string sql, params (string, object?)[] args)
    {
        using var cmd = Command(sql, args);
        cmd.ExecuteNonQuery();
    }

    private long Insert(string sql, params (string, object?)[] args)
    {
        NonQuery(sql, args);
        return Scalar("SELECT last_insert_rowid()") ?? throw new InvalidOperationException("Insert failed.");
    }

    private long? Scalar(string sql, params (string, object?)[] args)
    {
        using var cmd = Command(sql, args);
        return cmd.ExecuteScalar() is long v ? v : null;
    }

    private static void Execute(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private async Task<T> Read<T>(CancellationToken ct, Func<T> work)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return work();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Runs <paramref name="work"/> in a transaction; it returns the session it touched (-1 for none) and the result.</summary>
    private async Task<T> Write<T>(CancellationToken ct, Func<(long Session, T Result)> work)
    {
        if (_readOnly) throw new InvalidOperationException("The library is read-only: it was saved by a newer version of MusicApp.");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        (long Session, T Result) done;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var tx = _db.BeginTransaction();
            done = work();
            tx.Commit();
        }
        finally
        {
            _gate.Release();
        }
        if (done.Session >= 0) Changed?.Invoke(this, done.Session);
        return done.Result;
    }

    public void Dispose()
    {
        _gate.Wait();
        try
        {
            if (_disposed) return;
            _disposed = true;
            _db.Dispose();
        }
        finally
        {
            _gate.Release();
        }
    }
}
