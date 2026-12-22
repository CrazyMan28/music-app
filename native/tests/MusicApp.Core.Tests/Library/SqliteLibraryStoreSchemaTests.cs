using System.Security.Cryptography;
using MusicApp.Core.Library;
using MusicApp.Core.Tests.Support;
using static MusicApp.Core.Tests.Support.RoomSchemas;

namespace MusicApp.Core.Tests.Library;

/// <summary>The native store must leave the file exactly as Room v3 expects it, whatever it started as.</summary>
public class SqliteLibraryStoreSchemaTests
{
    private static string RoomV3Description(TempDir dir)
    {
        var reference = dir.File("reference-v3.db");
        CreateFixture(reference, 3);
        using var c = Open(reference);
        return Describe(c);
    }

    [Fact]
    public void A_missing_database_is_created_with_exactly_the_room_v3_schema()
    {
        using var dir = new TempDir();
        var file = dir.File("music-app.db");

        using (var store = SqliteLibraryStore.Open(file)) Assert.False(store.IsReadOnly);

        using var c = Open(file);
        Assert.Equal(RoomV3Description(dir), Describe(c));
        Assert.Equal(3L, Scalar<long>(c, "PRAGMA user_version"));
        Assert.Equal(Load(3).IdentityHash, Scalar<string>(c, "SELECT identity_hash FROM room_master_table WHERE id = 42"));
        Assert.Equal("wal", Scalar<string>(c, "PRAGMA journal_mode"));
    }

    [Fact]
    public void The_create_statements_match_room_v3_text_exactly()
    {
        using var dir = new TempDir();
        var file = dir.File("music-app.db");
        SqliteLibraryStore.Open(file).Dispose();

        using var c = Open(file);
        foreach (var e in Load(3).Entities)
        {
            // SQLite stores CREATE TABLE text without "IF NOT EXISTS".
            var expected = e.CreateSql.Replace("CREATE TABLE IF NOT EXISTS", "CREATE TABLE");
            Assert.Equal(expected, Scalar<string>(c, "SELECT sql FROM sqlite_master WHERE type='table' AND name=$n", ("$n", e.Table)));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Older_databases_are_upgraded_additively_like_room_auto_migrations_and_keep_their_data(int version)
    {
        using var dir = new TempDir();
        var file = dir.File("music-app.db");
        CreateFixture(file, version, c =>
        {
            Exec(c, "INSERT INTO songs (id,title,artist,sourceVideoId,localUri,durationMs,addedAt,thumbnailUrl,sourceFormat) VALUES (7,'Old','Band','vid0000001','file:/m/vid0000001.m4a',1000,1700000000000,NULL,'m4a')");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (3,'Mix',1700000000001)");
            Exec(c, "INSERT INTO playlist_song_cross_ref (playlistId,songId,position,addedAt) VALUES (3,7,0,1700000000002)");
        });

        using (var store = SqliteLibraryStore.Open(file))
        {
            var songs = await store.GetSongsAsync();
            Assert.Equal("Old", Assert.Single(songs).Title);
            Assert.Equal("Old", Assert.Single(await store.GetPlaylistSongsAsync(3)).Title);
        }

        using var c = Open(file);
        Assert.Equal(RoomV3Description(dir), Describe(c));
        Assert.Equal(3L, Scalar<long>(c, "PRAGMA user_version"));
        Assert.Equal(Load(3).IdentityHash, Scalar<string>(c, "SELECT identity_hash FROM room_master_table WHERE id = 42"));
        Assert.Equal("<null>", Column(c, "SELECT syncId FROM playlists WHERE id = 3").Single());
    }

    [Fact]
    public void A_v3_database_is_opened_without_changing_its_schema()
    {
        using var dir = new TempDir();
        var file = dir.File("music-app.db");
        CreateFixture(file, 3);
        string before;
        using (var c = Open(file)) before = Describe(c);

        SqliteLibraryStore.Open(file).Dispose();

        using var after = Open(file);
        Assert.Equal(before, Describe(after));
    }

    [Fact]
    public async Task A_database_from_a_newer_app_is_opened_read_only_and_never_changed()
    {
        using var dir = new TempDir();
        var file = dir.File("music-app.db");
        CreateFixture(file, 3, c =>
        {
            Exec(c, "INSERT INTO songs (title,artist,sourceVideoId,localUri,durationMs,addedAt,sourceFormat) VALUES ('Future','X','vid0000009','file:/m/a.m4a',0,1,'m4a')");
            Exec(c, "PRAGMA user_version = 4");
            Exec(c, "PRAGMA wal_checkpoint(TRUNCATE)");
        });
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var hashBefore = SHA256.HashData(File.ReadAllBytes(file));

        using (var store = SqliteLibraryStore.Open(file))
        {
            Assert.True(store.IsReadOnly);
            Assert.Contains("newer", store.Problem, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Future", Assert.Single(await store.GetSongsAsync()).Title);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreatePlaylistAsync("No"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddSongAsync(new NewSong("a", "b", "vid0000010", "/m/x.m4a", 0, null)));
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Equal(hashBefore, SHA256.HashData(File.ReadAllBytes(file)));
        using var c = Open(file);
        Assert.Equal(4L, Scalar<long>(c, "PRAGMA user_version"));
    }
}
