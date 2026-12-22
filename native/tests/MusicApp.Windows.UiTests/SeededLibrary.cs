using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MusicApp.Windows.UiTests;

/// <summary>
/// A temp data folder with a library exactly as the old PC app (Room, schema v3) left it: the tables
/// from shared/schemas/.../3.json, two songs and their audio files in music\.
/// </summary>
public sealed class SeededLibrary : IDisposable
{
    public static readonly (string VideoId, string Title, string Artist)[] Songs =
    [
        ("uiTestVid01", "Morning Light", "The Test Band"),
        ("uiTestVid02", "Evening Rain", "Fixture Singer"),
    ];

    public SeededLibrary()
    {
        DataDirectory = Directory.CreateTempSubdirectory("musicapp-ui-test-").FullName;
        var music = Directory.CreateDirectory(Path.Combine(DataDirectory, "music")).FullName;
        var database = Path.Combine(DataDirectory, "music-app.db");

        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        db.Open();
        foreach (var sql in SchemaV3Statements()) Exec(db, sql);
        Exec(db, "PRAGMA user_version = 3");

        var addedAt = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
        foreach (var (videoId, title, artist) in Songs)
        {
            var file = Path.Combine(music, videoId + ".m4a");
            // Not playable audio: these tests never press play. Only the file's existence matters.
            File.WriteAllBytes(file, new byte[2048]);
            Exec(db,
                "INSERT INTO songs (title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat) " +
                "VALUES ($title, $artist, $videoId, $uri, 185000, $addedAt, NULL, 'm4a')",
                ("$title", title), ("$artist", artist), ("$videoId", videoId), ("$uri", JavaFileUri(file)), ("$addedAt", addedAt++));
        }
    }

    public string DataDirectory { get; }

    public void Dispose()
    {
        KeepLogs();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(DataDirectory, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(300); // the app may still be letting go of the database
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(300);
            }
        }
    }

    /// <summary>Copies the app's log to MUSICAPP_UI_TEST_LOG_DIR (CI uploads it when a test fails).</summary>
    private void KeepLogs()
    {
        var target = Environment.GetEnvironmentVariable("MUSICAPP_UI_TEST_LOG_DIR");
        var logs = Path.Combine(DataDirectory, "logs");
        if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(logs)) return;
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(logs))
        {
            try { File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true); }
            catch (IOException) { }
        }
    }

    /// <summary>Java's File.toURI(): file:/C:/Users/me/a%20b.m4a.</summary>
    private static string JavaFileUri(string path) => "file:/" + path.Replace('\\', '/').Replace(" ", "%20");

    private static IEnumerable<string> SchemaV3Statements()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(FindSchema()));
        var database = schema.RootElement.GetProperty("database");
        foreach (var entity in database.GetProperty("entities").EnumerateArray())
        {
            var table = entity.GetProperty("tableName").GetString()!;
            yield return entity.GetProperty("createSql").GetString()!.Replace("${TABLE_NAME}", table);
            if (entity.TryGetProperty("indices", out var indices))
            {
                foreach (var index in indices.EnumerateArray())
                {
                    yield return index.GetProperty("createSql").GetString()!.Replace("${TABLE_NAME}", table);
                }
            }
        }
        foreach (var query in database.GetProperty("setupQueries").EnumerateArray()) yield return query.GetString()!;
    }

    private static string FindSchema()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "shared", "schemas", "com.crazyman28.musicapp.data.db.AppDatabase", "3.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("shared/schemas/.../3.json not found above " + AppContext.BaseDirectory);
    }

    private static void Exec(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
