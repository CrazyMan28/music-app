using MusicApp.Core.Library;
using MusicApp.Core.Tests.Support;
using static MusicApp.Core.Tests.Support.RoomSchemas;

namespace MusicApp.Core.Tests.Library;

/// <summary>Behaviour of the library, matching the old app's DAOs and PlaylistRepository.</summary>
public sealed class SqliteLibraryStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemoryLikedPlaylist _liked = new();
    private DateTimeOffset _now = DateTimeOffset.FromUnixTimeMilliseconds(1_750_000_000_000);
    private readonly SqliteLibraryStore _store;

    public SqliteLibraryStoreTests()
    {
        _store = SqliteLibraryStore.Open(DbFile, new LibraryStoreOptions { LikedPlaylist = _liked, Clock = () => _now });
    }

    private string DbFile => _dir.File("music-app.db");

    public void Dispose()
    {
        _store.Dispose();
        _dir.Dispose();
    }

    private Task<Song> Add(string videoId, string? path = null, string title = "T") =>
        _store.AddSongAsync(new NewSong(title, "A", videoId, path ?? _dir.File(videoId + ".m4a"), 1234, "https://i.ytimg.com/" + videoId));

    private T Raw<T>(string sql, params (string, object?)[] args)
    {
        using var c = Open(DbFile);
        return Scalar<T>(c, sql, args);
    }

    [Fact]
    public async Task Adding_a_song_stores_it_like_the_old_desktop_app()
    {
        var path = _dir.File("My Song.m4a");
        var song = await _store.AddSongAsync(new NewSong("Title", "Artist", "abcdefghijk", path, 215000, "https://thumb"));

        Assert.Equal("Title", song.Title);
        Assert.Equal(path, song.LocalPath);
        Assert.Equal(_now, song.AddedAt);
        Assert.Equal(LegacyFileUri.FromPath(path), Raw<string>("SELECT localUri FROM songs WHERE id=$i", ("$i", song.Id)));
        Assert.StartsWith("file:/", Raw<string>("SELECT localUri FROM songs WHERE id=$i", ("$i", song.Id)));
        Assert.Equal(1_750_000_000_000L, Raw<long>("SELECT addedAt FROM songs WHERE id=$i", ("$i", song.Id)));
        Assert.Equal("m4a", Raw<string>("SELECT sourceFormat FROM songs WHERE id=$i", ("$i", song.Id)));
        Assert.Equal(215000L, Raw<long>("SELECT durationMs FROM songs WHERE id=$i", ("$i", song.Id)));
    }

    [Fact]
    public async Task Adding_the_same_video_twice_returns_the_existing_song()
    {
        var first = await Add("abcdefghijk", title: "First");
        var second = await Add("abcdefghijk", title: "Second");

        Assert.Equal(first, second);
        Assert.Single(await _store.GetSongsAsync());
    }

    [Fact]
    public async Task Songs_are_newest_first_and_found_by_video_id()
    {
        await Add("vid0000001");
        _now = _now.AddSeconds(1);
        await Add("vid0000002");

        Assert.Equal(["vid0000002", "vid0000001"], (await _store.GetSongsAsync()).Select(s => s.SourceVideoId));
        Assert.Equal("vid0000001", (await _store.FindByVideoIdAsync("vid0000001"))!.SourceVideoId);
        Assert.Null(await _store.FindByVideoIdAsync("missing0001"));
    }

    [Fact]
    public async Task Rows_written_by_the_old_app_or_as_plain_paths_both_read_as_paths()
    {
        using (var c = Open(DbFile))
        {
            Exec(c, "INSERT INTO songs (title,artist,sourceVideoId,localUri,durationMs,addedAt,sourceFormat) VALUES ('U','A','vid0000001','file:/home/me/My%20Music/vid0000001.m4a',0,2,'m4a')");
            Exec(c, "INSERT INTO songs (title,artist,sourceVideoId,localUri,durationMs,addedAt,sourceFormat) VALUES ('P','A','vid0000002','/home/me/plain.webm',0,1,'webm')");
        }

        var songs = await _store.GetSongsAsync();

        Assert.Equal(LegacyFileUri.ToPath("file:/home/me/My%20Music/vid0000001.m4a"), songs[0].LocalPath);
        Assert.Equal("/home/me/plain.webm", songs[1].LocalPath);
    }

    [Fact]
    public async Task Deleting_a_song_removes_it_from_every_playlist_and_label_and_keeps_the_file_unless_asked()
    {
        var path = _dir.File("vid0000001.m4a");
        await File.WriteAllTextAsync(path, "audio");
        var song = await Add("vid0000001", path);
        var p = await _store.CreatePlaylistAsync("Mix");
        await _store.AddToPlaylistAsync(p.Id, song.Id);
        await _store.ToggleLikeAsync(song.Id);
        using (var c = Open(DbFile))
        {
            Exec(c, "INSERT INTO labels (id,name,createdAt) VALUES (1,'chill',1)");
            Exec(c, "INSERT INTO song_labels (songId,labelId,addedAt) VALUES ($s,1,1)", ("$s", song.Id));
        }

        await _store.DeleteSongAsync(song.Id, deleteFile: false);

        Assert.Empty(await _store.GetSongsAsync());
        Assert.Equal(0L, Raw<long>("SELECT COUNT(*) FROM playlist_song_cross_ref"));
        Assert.Equal(0L, Raw<long>("SELECT COUNT(*) FROM song_labels"));
        Assert.True(File.Exists(path));
        Assert.Equal(2, (await _store.GetPlaylistsAsync()).Count);
    }

    [Fact]
    public async Task Deleting_a_song_with_its_file_deletes_the_file()
    {
        var path = _dir.File("vid0000001.m4a");
        await File.WriteAllTextAsync(path, "audio");
        var song = await Add("vid0000001", path);

        await _store.DeleteSongAsync(song.Id, deleteFile: true);

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task New_playlists_have_a_millisecond_timestamp_and_no_sync_id_until_sync_assigns_one()
    {
        var p = await _store.CreatePlaylistAsync("Road trip");

        Assert.Equal("Road trip", p.Name);
        Assert.Equal(_now, p.CreatedAt);
        Assert.Equal(0, p.SongCount);
        Assert.Equal(1_750_000_000_000L, Raw<long>("SELECT createdAt FROM playlists WHERE id=$i", ("$i", p.Id)));
        Assert.Equal(1L, Raw<long>("SELECT syncId IS NULL FROM playlists WHERE id=$i", ("$i", p.Id)));
    }

    [Fact]
    public async Task Songs_are_appended_at_the_next_position_and_listed_in_position_order()
    {
        var p = await _store.CreatePlaylistAsync("Mix");
        var a = await Add("vid000000a");
        var b = await Add("vid000000b");
        var c = await Add("vid000000c");

        await _store.AddToPlaylistAsync(p.Id, b.Id);
        await _store.AddToPlaylistAsync(p.Id, a.Id);
        await _store.AddToPlaylistAsync(p.Id, c.Id);
        await _store.AddToPlaylistAsync(p.Id, a.Id); // already there: ignored, like OnConflictStrategy.IGNORE

        Assert.Equal([b.Id, a.Id, c.Id], (await _store.GetPlaylistSongsAsync(p.Id)).Select(s => s.Id));
        using (var conn = Open(DbFile))
            Assert.Equal(["0", "1", "2"], Column(conn, $"SELECT position FROM playlist_song_cross_ref WHERE playlistId={p.Id} ORDER BY position"));

        await _store.RemoveFromPlaylistAsync(p.Id, a.Id);
        var d = await Add("vid000000d");
        await _store.AddToPlaylistAsync(p.Id, d.Id);

        Assert.Equal([b.Id, c.Id, d.Id], (await _store.GetPlaylistSongsAsync(p.Id)).Select(s => s.Id));
        Assert.Equal(3L, Raw<long>($"SELECT position FROM playlist_song_cross_ref WHERE playlistId={p.Id} AND songId={d.Id}"));
        Assert.Equal(3, (await _store.GetPlaylistsAsync()).Single().SongCount);
    }

    [Fact]
    public async Task Playlists_are_renamed_deleted_and_listed_newest_first_with_liked_songs_on_top()
    {
        var song = await Add("vid0000001");
        await _store.ToggleLikeAsync(song.Id);
        _now = _now.AddSeconds(1);
        var older = await _store.CreatePlaylistAsync("Older");
        _now = _now.AddSeconds(1);
        var newer = await _store.CreatePlaylistAsync("Newer");

        Assert.Equal([Playlist.LikedName, "Newer", "Older"], (await _store.GetPlaylistsAsync()).Select(p => p.Name));

        await _store.RenamePlaylistAsync(older.Id, "Renamed");
        await _store.AddToPlaylistAsync(newer.Id, song.Id);
        await _store.DeletePlaylistAsync(newer.Id);

        Assert.Equal([Playlist.LikedName, "Renamed"], (await _store.GetPlaylistsAsync()).Select(p => p.Name));
        Assert.Equal(1L, Raw<long>("SELECT COUNT(*) FROM playlist_song_cross_ref"));
        Assert.Single(await _store.GetSongsAsync());
    }

    [Fact]
    public async Task Liking_creates_liked_songs_once_and_remembers_it()
    {
        var a = await Add("vid000000a");
        var b = await Add("vid000000b");

        Assert.False(await _store.IsLikedAsync(a.Id));
        Assert.True(await _store.ToggleLikeAsync(a.Id));
        Assert.True(await _store.ToggleLikeAsync(b.Id));
        Assert.True(await _store.IsLikedAsync(a.Id));
        Assert.False(await _store.ToggleLikeAsync(a.Id));
        Assert.False(await _store.IsLikedAsync(a.Id));

        var liked = Assert.Single(await _store.GetPlaylistsAsync());
        Assert.True(liked.IsLiked);
        Assert.Equal(liked.Id, _liked.LikedPlaylistId);
        Assert.Equal([b.Id], (await _store.GetPlaylistSongsAsync(liked.Id)).Select(s => s.Id));
    }

    [Fact]
    public async Task A_remembered_id_of_a_playlist_not_named_liked_songs_is_ignored()
    {
        // After a damaged database is moved aside, ids restart: the remembered id may now be "Workout".
        var song = await Add("vid000000a");
        var workout = await _store.CreatePlaylistAsync("Workout");
        _liked.LikedPlaylistId = workout.Id;

        Assert.False(await _store.IsLikedAsync(song.Id));
        Assert.True(await _store.ToggleLikeAsync(song.Id));

        Assert.Empty(await _store.GetPlaylistSongsAsync(workout.Id));
        var liked = (await _store.GetPlaylistsAsync()).Single(p => p.IsLiked);
        Assert.Equal(liked.Id, _liked.LikedPlaylistId);
        Assert.Equal([song.Id], (await _store.GetPlaylistSongsAsync(liked.Id)).Select(s => s.Id));
        Assert.Equal(liked.Id, (await _store.GetPlaylistsAsync())[0].Id);
    }

    [Fact]
    public void A_new_database_forgets_a_remembered_liked_id()
    {
        var liked = new InMemoryLikedPlaylist { LikedPlaylistId = 7 };

        using var store = SqliteLibraryStore.Open(_dir.File("fresh.db"), new LibraryStoreOptions { LikedPlaylist = liked });

        Assert.Null(liked.LikedPlaylistId);
    }

    [Fact]
    public async Task Without_a_remembered_id_the_oldest_liked_songs_playlist_is_adopted()
    {
        var song = await Add("vid000000a");
        var first = await _store.CreatePlaylistAsync(Playlist.LikedName);
        _now = _now.AddSeconds(1);
        await _store.CreatePlaylistAsync(Playlist.LikedName);
        _liked.LikedPlaylistId = 999; // points at a playlist that no longer exists

        Assert.True(await _store.ToggleLikeAsync(song.Id));

        Assert.Equal(first.Id, _liked.LikedPlaylistId);
        Assert.Equal([song.Id], (await _store.GetPlaylistSongsAsync(first.Id)).Select(s => s.Id));
        Assert.Equal(2, (await _store.GetPlaylistsAsync()).Count);
    }

    [Fact]
    public async Task A_like_that_fails_and_rolls_back_does_not_remember_the_liked_playlist_id()
    {
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => _store.ToggleLikeAsync(999)); // no such song

        Assert.Null(_liked.LikedPlaylistId);
        Assert.Empty(await _store.GetPlaylistsAsync());
    }

    private sealed class UnsavableLiked : ILikedPlaylistPreference
    {
        public long? LikedPlaylistId { get => null; set => throw new IOException("disk full"); }
    }

    [Fact]
    public async Task A_like_is_kept_even_when_the_liked_id_cannot_be_saved()
    {
        using var store = SqliteLibraryStore.Open(_dir.File("other.db"), new LibraryStoreOptions { LikedPlaylist = new UnsavableLiked() });
        var song = await store.AddSongAsync(new NewSong("T", "A", "abcdefghijk", _dir.File("abcdefghijk.m4a"), 1, null));

        Assert.True(await store.ToggleLikeAsync(song.Id));

        Assert.True(await store.IsLikedAsync(song.Id));
    }

    [Fact]
    public async Task Deleting_the_liked_playlist_forgets_it()
    {
        var song = await Add("vid000000a");
        await _store.ToggleLikeAsync(song.Id);
        var id = _liked.LikedPlaylistId!.Value;

        await _store.DeletePlaylistAsync(id);

        Assert.Null(_liked.LikedPlaylistId);
        Assert.False(await _store.IsLikedAsync(song.Id));
    }

    [Fact]
    public async Task Changed_is_raised_after_every_change()
    {
        var count = 0;
        _store.Changed += (_, _) => Interlocked.Increment(ref count);

        var song = await Add("vid000000a");
        var p = await _store.CreatePlaylistAsync("Mix");
        await _store.RenamePlaylistAsync(p.Id, "Mix 2");
        await _store.AddToPlaylistAsync(p.Id, song.Id);
        await _store.RemoveFromPlaylistAsync(p.Id, song.Id);
        await _store.ToggleLikeAsync(song.Id);
        await _store.DeletePlaylistAsync(p.Id);
        await _store.DeleteSongAsync(song.Id, false);

        Assert.Equal(8, count);
        await _store.GetSongsAsync();
        Assert.Equal(8, count);
    }

    [Fact]
    public async Task Concurrent_adds_from_many_threads_are_all_stored()
    {
        var ids = Enumerable.Range(0, 64).Select(i => $"vid{i:D7}").ToList();

        await Task.WhenAll(ids.Concat(ids).Select(id => Task.Run(() => Add(id))));

        Assert.Equal(ids.Order(), (await _store.GetSongsAsync()).Select(s => s.SourceVideoId).Order());
    }

    [Fact]
    public async Task Changes_never_write_sync_state_the_sync_engine_detects_them_itself()
    {
        var song = await Add("vid000000a");
        var p = await _store.CreatePlaylistAsync("Mix");
        await _store.AddToPlaylistAsync(p.Id, song.Id);
        await _store.ToggleLikeAsync(song.Id);
        await _store.DeleteSongAsync(song.Id, false);

        Assert.Equal(0L, Raw<long>("SELECT COUNT(*) FROM sync_state"));
        Assert.Equal(0L, Raw<long>("SELECT COUNT(*) FROM sync_meta"));
    }
}
