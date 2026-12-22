using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MusicApp.Core.Tests.Support;

/// <summary>
/// Reads the old app's exported Room schemas (shared/schemas/.../N.json) so tests can build fixture
/// databases exactly as Room wrote them, and compare what the native store creates against Room's v3.
/// </summary>
public static class RoomSchemas
{
    public static string SchemaDirectory { get; } = FindSchemaDirectory();

    private static string FindSchemaDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "shared", "schemas", "com.crazyman28.musicapp.data.db.AppDatabase");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("shared/schemas not found above " + AppContext.BaseDirectory);
    }

    public sealed record Entity(string Table, string CreateSql, IReadOnlyList<string> IndexSql);

    public sealed record Schema(int Version, string IdentityHash, IReadOnlyList<Entity> Entities, IReadOnlyList<string> SetupQueries);

    public static Schema Load(int version)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(SchemaDirectory, $"{version}.json")));
        var db = doc.RootElement.GetProperty("database");
        var entities = db.GetProperty("entities").EnumerateArray().Select(e =>
        {
            var table = e.GetProperty("tableName").GetString()!;
            var indices = e.TryGetProperty("indices", out var idx)
                ? idx.EnumerateArray().Select(i => i.GetProperty("createSql").GetString()!.Replace("${TABLE_NAME}", table)).ToList()
                : new List<string>();
            return new Entity(table, e.GetProperty("createSql").GetString()!.Replace("${TABLE_NAME}", table), indices);
        }).ToList();
        var setup = db.GetProperty("setupQueries").EnumerateArray().Select(q => q.GetString()!).ToList();
        return new Schema(db.GetProperty("version").GetInt32(), db.GetProperty("identityHash").GetString()!, entities, setup);
    }

    /// <summary>Creates a database file exactly as Room would have for <paramref name="version"/>.</summary>
    public static void CreateFixture(string file, int version, Action<SqliteConnection>? seed = null)
    {
        var schema = Load(version);
        using var c = Open(file);
        Exec(c, "PRAGMA journal_mode=WAL");
        foreach (var e in schema.Entities)
        {
            Exec(c, e.CreateSql);
            foreach (var i in e.IndexSql) Exec(c, i);
        }
        foreach (var q in schema.SetupQueries) Exec(c, q);
        Exec(c, $"PRAGMA user_version = {version}");
        seed?.Invoke(c);
    }

    public static SqliteConnection Open(string file, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = mode, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    public static void Exec(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public static T Scalar<T>(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        var result = cmd.ExecuteScalar();
        return (T)Convert.ChangeType(result!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static List<string> Column(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.IsDBNull(0) ? "<null>" : Convert.ToString(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        return list;
    }

    /// <summary>
    /// Everything Room checks about a table (columns with type/notnull/pk, foreign keys, indices),
    /// as comparable text, independent of how the CREATE statement was spelled.
    /// </summary>
    public static string Describe(SqliteConnection c)
    {
        var lines = new List<string>();
        foreach (var table in Column(c, "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name"))
        {
            lines.Add("TABLE " + table);
            lines.AddRange(Column(c, $"SELECT name || ' ' || type || ' nn=' || \"notnull\" || ' pk=' || pk || ' dflt=' || ifnull(dflt_value,'') FROM pragma_table_info('{table}') ORDER BY name").Select(s => "  COL " + s));
            lines.AddRange(Column(c, $"SELECT \"table\" || '.' || \"to\" || ' <- ' || \"from\" || ' del=' || on_delete || ' upd=' || on_update FROM pragma_foreign_key_list('{table}') ORDER BY \"from\"").Select(s => "  FK " + s));
            foreach (var index in Column(c, $"SELECT name || '|' || \"unique\" || '|' || origin FROM pragma_index_list('{table}') ORDER BY name"))
            {
                var name = index.Split('|')[0];
                var cols = string.Join(",", Column(c, $"SELECT name FROM pragma_index_info('{name}') ORDER BY seqno"));
                lines.Add($"  IDX {index} ({cols})");
            }
        }
        return string.Join("\n", lines);
    }
}
