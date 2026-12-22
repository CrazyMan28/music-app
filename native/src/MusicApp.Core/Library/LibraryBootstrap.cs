using System.Globalization;
using Microsoft.Data.Sqlite;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Library;

/// <summary>Optional collaborators of <see cref="LibraryBootstrap.OpenAsync"/>.</summary>
public sealed record LibraryBootstrapOptions
{
    /// <summary>Where the "Liked Songs" id is remembered (e.g. <see cref="Settings.SettingsLikedPlaylist"/>).</summary>
    public ILikedPlaylistPreference? LikedPlaylist { get; init; }

    public Func<DateTimeOffset>? Clock { get; init; }

    /// <summary>Reads tags of recovered files that no backup knows. Defaults to <see cref="TagLibAudioTagReader"/>.</summary>
    public IAudioTagReader? Tags { get; init; }

    /// <summary>How many backups to keep (the newest one that still has songs is kept as well).</summary>
    public int BackupsToKeep { get; init; } = 5;

    /// <summary>Deletes a song's file; defaults to <see cref="File.Delete"/> (see <see cref="LibraryStoreOptions.DeleteFile"/>).</summary>
    public Action<string>? DeleteFile { get; init; }

    /// <summary>Test hook: runs on the finished backup file before it is accepted.</summary>
    internal Action<string>? AfterBackupWritten { get; init; }
}

/// <summary>
/// Opens the library at startup: backs the database up, opens it (upgrading or read-only as
/// needed, a damaged file is moved aside), then puts back songs whose audio is in the music folder
/// but which the database lost. Never deletes a music file or the user's database.
/// </summary>
public static class LibraryBootstrap
{
    internal const string BackupPrefix = "music-app-";
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    public static async Task<(SqliteLibraryStore Store, LibraryStartupReport Report)> OpenAsync(
        AppPaths paths, LibraryBootstrapOptions? options = null, CancellationToken ct = default)
    {
        options ??= new LibraryBootstrapOptions();
        var clock = options.Clock ?? (() => DateTimeOffset.UtcNow);
        var stamp = clock().UtcDateTime.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);
        paths.CreateDataDirectory();

        string? backup = null;
        string? backupProblem = null;
        if (File.Exists(paths.DatabaseFile))
        {
            (backup, backupProblem) = BackUp(paths, stamp, options.AfterBackupWritten);
            if (backup != null) Prune(paths.BackupsDirectory, Math.Max(1, options.BackupsToKeep));
        }

        var storeOptions = new LibraryStoreOptions { LikedPlaylist = options.LikedPlaylist, Clock = options.Clock, DeleteFile = options.DeleteFile };
        string? problem = null;
        SqliteLibraryStore store;
        try
        {
            store = SqliteLibraryStore.Open(paths.DatabaseFile, storeOptions);
        }
        catch (SqliteException e) when (e.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
        {
            // Only real damage: a busy or locked file (another copy of the app) must never be moved aside.
            var aside = MoveAside(paths.DatabaseFile, stamp);
            problem = $"The library database was damaged. It was kept as {Path.GetFileName(aside)} and your songs were brought back from the music folder.";
            store = SqliteLibraryStore.Open(paths.DatabaseFile, storeOptions);
        }

        try
        {
            problem ??= store.Problem;
            if (!store.IsReadOnly) store.RetryPendingFileDeletes();
            if (backupProblem != null) problem = problem == null ? backupProblem : $"{problem} {backupProblem}";
            var recovered = store.IsReadOnly
                ? 0
                : await LibraryRecovery.RecoverAsync(store, paths, options.Tags ?? new TagLibAudioTagReader(), ct).ConfigureAwait(false);
            var count = await store.CountSongsAsync(ct).ConfigureAwait(false);
            return (store, new LibraryStartupReport(backup, count, recovered, problem));
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A consistent copy (SQLite backup API, so changes still in the WAL are included) as a
    /// self-contained file; a damaged file is copied raw, with its WAL. Best effort: a backup that
    /// cannot be made (full disk, no permission) leaves no partial file and is reported, but never
    /// stops the library from opening.
    /// </summary>
    private static (string? File, string? Problem) BackUp(AppPaths paths, string stamp, Action<string>? afterWritten)
    {
        string? dest = null;
        try
        {
            AppPaths.CreateOwnerOnlyDirectory(paths.BackupsDirectory);
            dest = Path.Combine(paths.BackupsDirectory, $"{BackupPrefix}{stamp}.db");
            for (var n = 2; File.Exists(dest); n++) dest = Path.Combine(paths.BackupsDirectory, $"{BackupPrefix}{stamp}-{n}.db");
            try
            {
                CopyWithBackupApi(paths.DatabaseFile, dest);
            }
            catch (SqliteException e) when (e.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
            {
                // Not readable as a database: keep the raw bytes (and the WAL, which may hold the latest changes).
                DeleteBackupFiles(dest);
                File.Copy(paths.DatabaseFile, dest);
                if (File.Exists(paths.DatabaseFile + "-wal")) File.Copy(paths.DatabaseFile + "-wal", dest + "-wal");
            }
            afterWritten?.Invoke(dest);
            return (dest, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException)
        {
            if (dest != null) DeleteBackupFiles(dest);
            return (null, $"MusicApp could not make its startup backup of the library ({e.Message}). The library was opened as usual.");
        }
    }

    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(5);

    /// <summary>The backup API, waiting (busy_timeout, then retries) while another connection holds a lock.</summary>
    private static void CopyWithBackupApi(string db, string dest)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var src = Connect(db, SqliteOpenMode.ReadOnly);
                using var dst = Connect(dest, SqliteOpenMode.ReadWriteCreate);
                src.BackupDatabase(dst);
                using var cmd = dst.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode = DELETE";
                cmd.ExecuteNonQuery();
                return;
            }
            catch (SqliteException e) when (e.SqliteErrorCode is SqliteBusy or SqliteLocked && waited.Elapsed < BusyWait)
            {
                DeleteBackupFiles(dest);
                Thread.Sleep(100);
            }
        }
    }

    private static void DeleteBackupFiles(string backup)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try { File.Delete(backup + suffix); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Keeps the newest <paramref name="keep"/> backups, plus the newest one that still has songs.</summary>
    private static void Prune(string dir, int keep)
    {
        var all = Backups(dir);
        if (all.Count <= keep) return;
        var kept = all.Take(keep).ToList();
        var rest = all.Skip(keep).ToList();
        if (!kept.Any(f => SongCount(f) > 0))
        {
            var lastGood = rest.FirstOrDefault(f => SongCount(f) > 0);
            if (lastGood != null) rest.Remove(lastGood);
        }
        foreach (var f in rest) DeleteBackupFiles(f);
    }

    /// <summary>The backups in <paramref name="dir"/>, newest first (names carry a sortable UTC time).</summary>
    internal static List<string> Backups(string dir) =>
        Directory.Exists(dir)
            ? Directory.GetFiles(dir, BackupPrefix + "*.db").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToList()
            : [];

    private static long SongCount(string file) =>
        DonorDatabase.Read<long?>(file, c =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM songs";
            return (long)cmd.ExecuteScalar()!;
        }) ?? 0;

    private static string MoveAside(string db, string stamp)
    {
        var aside = $"{db}.damaged-{stamp}";
        SqliteConnection.ClearAllPools();
        File.Move(db, aside);
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            if (File.Exists(db + suffix)) File.Move(db + suffix, aside + suffix, overwrite: true);
        }
        return aside;
    }

    private static SqliteConnection Connect(string file, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = mode, Pooling = false }.ToString());
        try
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"PRAGMA busy_timeout = {(int)BusyWait.TotalMilliseconds}";
            cmd.ExecuteNonQuery();
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }
}

/// <summary>
/// Reads another database file (a backup, a <c>.bak-v</c> file) through a temporary copy, so the file
/// itself is never touched. The copy holds the user's library, so it lives in an owner-only (0700 on
/// Linux) temporary folder that is removed afterwards.
/// </summary>
internal static class DonorDatabase
{
    public static T? Read<T>(string file, Func<SqliteConnection, T> read)
    {
        string? temp = null;
        try
        {
            temp = Directory.CreateTempSubdirectory("musicapp-donor-").FullName;
            var copy = Path.Combine(temp, "donor.db");
            File.Copy(file, copy);
            if (File.Exists(file + "-wal")) File.Copy(file + "-wal", copy + "-wal");
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            c.Open();
            return read(c);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            return default;
        }
        finally
        {
            if (temp != null)
            {
                try { Directory.Delete(temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
