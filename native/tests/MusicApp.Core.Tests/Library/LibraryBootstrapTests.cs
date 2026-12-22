using Microsoft.Data.Sqlite;
using MusicApp.Core.Library;
using MusicApp.Core.Platform;
using MusicApp.Core.Tests.Support;
using static MusicApp.Core.Tests.Support.RoomSchemas;

namespace MusicApp.Core.Tests.Library;

/// <summary>Startup: back the library up, then rebuild songs that are in the music folder but not in the database.</summary>
public sealed class LibraryBootstrapTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly AppPaths _paths;
    private readonly FakeTags _tags = new();
    private DateTimeOffset _now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    public LibraryBootstrapTests() => _paths = new AppPaths(Path.Combine(_dir.Path, "data"));

    public void Dispose() => _dir.Dispose();

    /// <summary>Every file is playable audio of one second without tags, unless told otherwise.</summary>
    private sealed class FakeTags : IAudioTagReader
    {
        public Dictionary<string, AudioTags?> ByName { get; } = new();
        public AudioTags? Read(string file) =>
            ByName.TryGetValue(Path.GetFileName(file), out var tags) ? tags : new AudioTags(null, null, 1000);
    }

    private LibraryBootstrapOptions Options(ILikedPlaylistPreference? liked = null) =>
        new() { Clock = () => _now, Tags = _tags, LikedPlaylist = liked ?? new InMemoryLikedPlaylist(), DeleteFile = DeleteFile };

    /// <summary>Deletes files like the app, unless the file is "in use" (as on Windows while it plays).</summary>
    private bool _filesInUse;

    private void DeleteFile(string file)
    {
        if (_filesInUse) throw new IOException("The process cannot access the file because it is being used by another process.");
        File.Delete(file);
    }

    private async Task<(SqliteLibraryStore Store, LibraryStartupReport Report)> Boot(ILikedPlaylistPreference? liked = null)
    {
        var result = await LibraryBootstrap.OpenAsync(_paths, Options(liked));
        _now = _now.AddMinutes(1);
        return result;
    }

    private string MusicFile(string name, string content = "audio")
    {
        Directory.CreateDirectory(_paths.MusicDirectory);
        var f = Path.Combine(_paths.MusicDirectory, name);
        File.WriteAllText(f, content);
        return f;
    }

    private static void InsertSong(SqliteConnection c, long id, string videoId, string title, string localUri = "file:/old/place.m4a", long addedAt = 1_600_000_000_000) =>
        Exec(c, "INSERT INTO songs (id,title,artist,sourceVideoId,localUri,durationMs,addedAt,thumbnailUrl,sourceFormat) VALUES ($id,$t,'The Artist',$v,$u,215000,$a,'https://i.ytimg.com/x.jpg','m4a')",
            ("$id", id), ("$t", title), ("$v", videoId), ("$u", localUri), ("$a", addedAt));

    private string[] Backups() =>
        Directory.Exists(_paths.BackupsDirectory) ? Directory.GetFiles(_paths.BackupsDirectory).Select(f => Path.GetFileName(f)).Order().ToArray() : [];

    [Fact]
    public async Task A_first_start_creates_an_empty_library_without_a_backup()
    {
        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(new LibraryStartupReport(null, 0, 0, null), report);
            Assert.True(File.Exists(_paths.DatabaseFile));
            Assert.Empty(Backups());
        }
    }

    [Fact]
    public async Task The_database_is_backed_up_before_opening_including_changes_still_in_the_wal()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3);
        using var holder = Open(_paths.DatabaseFile);
        Exec(holder, "PRAGMA wal_autocheckpoint = 0");
        InsertSong(holder, 1, "vid0000001", "Only in the WAL");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.NotNull(report.BackupFile);
            Assert.Equal(_paths.BackupsDirectory, Path.GetDirectoryName(report.BackupFile));
            Assert.Equal(1, report.SongCount);
            using var backup = Open(report.BackupFile!, SqliteOpenMode.ReadOnly);
            Assert.Equal("Only in the WAL", Scalar<string>(backup, "SELECT title FROM songs"));
            Assert.Equal("delete", Scalar<string>(backup, "PRAGMA journal_mode"));
        }
        Assert.All(Backups(), name => Assert.EndsWith(".db", name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_the_newest_five_backups_are_kept()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => InsertSong(c, 1, "vid0000001", "Song"));

        var made = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            var (store, report) = await Boot();
            store.Dispose();
            made.Add(Path.GetFileName(report.BackupFile!));
        }

        Assert.Equal(made.TakeLast(5).Order(), Backups());
    }

    [Fact]
    public async Task The_newest_backup_that_still_has_songs_is_never_rotated_away()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => InsertSong(c, 1, "vid0000001", "Song"));
        var (first, firstReport) = await Boot();
        await first.DeleteSongAsync(1, deleteFile: false); // the library is now empty
        first.Dispose();

        var later = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            var (store, report) = await Boot();
            store.Dispose();
            later.Add(Path.GetFileName(report.BackupFile!));
        }

        Assert.Equal(later.TakeLast(5).Append(Path.GetFileName(firstReport.BackupFile!)).Order(), Backups());
    }

    [Fact]
    public async Task Songs_missing_from_the_database_are_restored_from_the_newest_backup_with_their_playlists()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        var older = Path.Combine(_paths.BackupsDirectory, "music-app-20260101-000000000.db");
        CreateFixture(older, 3, c => InsertSong(c, 1, "abcdefghijk", "Stale title"));
        var newer = Path.Combine(_paths.BackupsDirectory, "music-app-20261201-000000000.db");
        CreateFixture(newer, 3, c =>
        {
            InsertSong(c, 1, "zzzzzzzzzzz", "Not on disk");
            InsertSong(c, 2, "abcdefghijk", "Real title", addedAt: 1_700_000_000_000);
            InsertSong(c, 3, "lmnopqrstuv", "Second");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (10,'Road trip',1650000000000), (11,'Liked Songs',1640000000000)");
            Exec(c, "INSERT INTO playlist_song_cross_ref VALUES (10,1,0,1),(10,3,1,1),(10,2,2,1),(11,2,0,1)");
        });
        CreateFixture(_paths.DatabaseFile, 3); // the library came back empty
        var file = MusicFile("abcdefghijk.m4a");
        MusicFile("lmnopqrstuv.webm");
        var liked = new InMemoryLikedPlaylist();

        var (store, report) = await Boot(liked);
        using (store)
        {
            Assert.Equal(2, report.RecoveredSongs);
            Assert.Equal(2, report.SongCount);
            Assert.Null(report.Problem);

            var song = (await store.FindByVideoIdAsync("abcdefghijk"))!;
            Assert.Equal(("Real title", "The Artist", 215000L, "https://i.ytimg.com/x.jpg"), (song.Title, song.Artist, song.DurationMs, song.ThumbnailUrl));
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), song.AddedAt);
            Assert.Equal(file, song.LocalPath);

            var playlists = await store.GetPlaylistsAsync();
            var road = playlists.Single(p => p.Name == "Road trip");
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_650_000_000_000), road.CreatedAt);
            Assert.Equal(["lmnopqrstuv", "abcdefghijk"], (await store.GetPlaylistSongsAsync(road.Id)).Select(s => s.SourceVideoId));
            Assert.True(await store.IsLikedAsync(song.Id));
            Assert.Equal(playlists.Single(p => p.IsLiked).Id, liked.LikedPlaylistId);
            Assert.Equal(2, playlists.Count);
        }
    }

    [Fact]
    public async Task Recovery_adds_to_existing_playlists_with_the_same_name()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        CreateFixture(Path.Combine(_paths.BackupsDirectory, "music-app-20261201-000000000.db"), 3, c =>
        {
            InsertSong(c, 1, "abcdefghijk", "Lost");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (10,'Mix',1)");
            Exec(c, "INSERT INTO playlist_song_cross_ref VALUES (10,1,0,1)");
        });
        CreateFixture(_paths.DatabaseFile, 3, c =>
        {
            InsertSong(c, 5, "keptkeptkep", "Kept", localUri: "file:/elsewhere/keptkeptkep.m4a");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (1,'Mix',2)");
            Exec(c, "INSERT INTO playlist_song_cross_ref VALUES (1,5,0,1)");
        });
        MusicFile("abcdefghijk.m4a");
        MusicFile("keptkeptkep.m4a"); // already in the library: not added twice

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(1, report.RecoveredSongs);
            Assert.Equal(2, report.SongCount);
            var mix = Assert.Single(await store.GetPlaylistsAsync());
            Assert.Equal(["keptkeptkep", "abcdefghijk"], (await store.GetPlaylistSongsAsync(mix.Id)).Select(s => s.SourceVideoId));
        }
    }

    [Fact]
    public async Task The_old_apps_bak_v_file_is_used_when_no_backup_has_the_song()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile + ".bak-v4", 3, c =>
        {
            InsertSong(c, 1, "abcdefghijk", "From the newer app");
            Exec(c, "PRAGMA user_version = 4");
        });
        MusicFile("abcdefghijk.opus");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(1, report.RecoveredSongs);
            Assert.Equal("From the newer app", (await store.FindByVideoIdAsync("abcdefghijk"))!.Title);
        }
        Assert.True(File.Exists(_paths.DatabaseFile + ".bak-v4"));
    }

    [Fact]
    public async Task Without_a_backup_tags_are_read_and_the_video_id_is_the_last_resort()
    {
        var tagged = MusicFile("abcdefghijk.mp3");
        MusicFile("local-0123456789abcdef0123456789.flac");
        _tags.ByName["abcdefghijk.mp3"] = new AudioTags("Tagged", "Tag Artist", 181000);
        var mtime = new DateTime(2025, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(tagged, mtime);

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(2, report.RecoveredSongs);
            var a = (await store.FindByVideoIdAsync("abcdefghijk"))!;
            Assert.Equal(("Tagged", "Tag Artist", 181000L), (a.Title, a.Artist, a.DurationMs));
            Assert.Equal(new DateTimeOffset(mtime), a.AddedAt);
            var b = (await store.FindByVideoIdAsync("local-0123456789abcdef0123456789"))!;
            Assert.Equal(("local-0123456789abcdef0123456789", "", 1000L), (b.Title, b.Artist, b.DurationMs));
        }
    }

    [Fact]
    public async Task Files_that_are_not_downloaded_songs_are_ignored_and_no_file_is_ever_deleted()
    {
        MusicFile("notes.txt");
        MusicFile("short.m4a");
        MusicFile(".abcdefghijk.m4a.import-part");
        MusicFile("abcdefghijk.part");
        MusicFile("abcdefghijk.m4a.part");
        MusicFile("abcdefghijk.0123456789abcdef0123456789abcdef.part"); // a download in progress
        MusicFile("Abc Def Ghi.mp3");
        Directory.CreateDirectory(Path.Combine(_paths.MusicDirectory, "abcdefghijk.m4a"));
        var before = Directory.GetFileSystemEntries(_paths.MusicDirectory).Order().ToArray();

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(0, report.RecoveredSongs);
            Assert.Equal(0, report.SongCount);
        }
        Assert.Equal(before, Directory.GetFileSystemEntries(_paths.MusicDirectory).Order().ToArray());
    }

    [Fact]
    public async Task Empty_or_unplayable_files_are_never_recovered_even_when_a_backup_knows_them()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        CreateFixture(Path.Combine(_paths.BackupsDirectory, "music-app-20261201-000000000.db"), 3, c =>
        {
            InsertSong(c, 1, "aaaaaaaaaaa", "Empty");
            InsertSong(c, 2, "bbbbbbbbbbb", "Unreadable");
            InsertSong(c, 3, "ccccccccccc", "No duration");
            InsertSong(c, 4, "ddddddddddd", "Good");
        });
        CreateFixture(_paths.DatabaseFile, 3); // the library came back empty
        MusicFile("aaaaaaaaaaa.m4a", content: ""); // a download that never got any bytes
        MusicFile("bbbbbbbbbbb.m4a");
        MusicFile("ccccccccccc.m4a");
        MusicFile("eeeeeeeeeee.m4a", content: "");
        MusicFile("ddddddddddd.m4a");
        _tags.ByName["bbbbbbbbbbb.m4a"] = null; // a cancelled download TagLib cannot parse
        _tags.ByName["ccccccccccc.m4a"] = new AudioTags("Half", "Way", 0);

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(1, report.RecoveredSongs);
            Assert.Equal(["ddddddddddd"], (await store.GetSongsAsync()).Select(s => s.SourceVideoId));
        }
    }

    [Fact]
    public async Task A_stray_empty_file_next_to_an_existing_library_is_not_recovered()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => InsertSong(c, 1, "keptkeptkep", "Kept", localUri: "file:/elsewhere/keptkeptkep.m4a"));
        MusicFile("abcdefghijk.m4a", content: "");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(0, report.RecoveredSongs);
            Assert.Equal(1, report.SongCount);
        }
    }

    [Fact]
    public async Task With_songs_in_the_library_a_file_no_backup_knows_is_left_alone()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => InsertSong(c, 1, "keptkeptkep", "Kept", localUri: "file:/elsewhere/keptkeptkep.m4a"));
        MusicFile("abcdefghijk.m4a");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(0, report.RecoveredSongs);
            Assert.Null(await store.FindByVideoIdAsync("abcdefghijk"));
        }
    }

    [Fact]
    public async Task With_songs_in_the_library_recovered_songs_only_go_back_into_playlists_that_still_exist()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        CreateFixture(Path.Combine(_paths.BackupsDirectory, "music-app-20261201-000000000.db"), 3, c =>
        {
            InsertSong(c, 1, "abcdefghijk", "Lost");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (10,'Mix',1), (11,'Deleted since',2), (12,'Liked Songs',3)");
            Exec(c, "INSERT INTO playlist_song_cross_ref VALUES (10,1,0,1),(11,1,0,1),(12,1,0,1)");
        });
        CreateFixture(_paths.DatabaseFile, 3, c =>
        {
            InsertSong(c, 5, "keptkeptkep", "Kept", localUri: "file:/elsewhere/keptkeptkep.m4a");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (1,'Mix',2)");
        });
        MusicFile("abcdefghijk.m4a");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Equal(1, report.RecoveredSongs);
            var song = (await store.FindByVideoIdAsync("abcdefghijk"))!;
            var playlists = await store.GetPlaylistsAsync();
            Assert.Equal(["Liked Songs", "Mix"], playlists.Select(p => p.Name).Order());
            Assert.Equal([song.Id], (await store.GetPlaylistSongsAsync(playlists.Single(p => p.Name == "Mix").Id)).Select(s => s.Id));
            Assert.True(await store.IsLikedAsync(song.Id));
        }
    }

    [Fact]
    public async Task A_song_whose_file_could_not_be_deleted_stays_deleted_and_the_file_goes_later()
    {
        var file = MusicFile("abcdefghijk.m4a");
        MusicFile("keptkeptkep.m4a");
        var (first, _) = await Boot();
        var song = (await first.FindByVideoIdAsync("abcdefghijk"))!;
        var mix = await first.CreatePlaylistAsync("Mix");
        await first.AddToPlaylistAsync(mix.Id, song.Id);
        await first.AddToPlaylistAsync(mix.Id, (await first.FindByVideoIdAsync("keptkeptkep"))!.Id);
        await first.ToggleLikeAsync(song.Id);
        first.Dispose();
        var (second, _) = await Boot(); // its backup has the song, in Mix and Liked Songs
        _filesInUse = true;
        await second.DeleteSongAsync(song.Id, deleteFile: true);
        second.Dispose();

        var (third, report) = await Boot();
        using (third)
        {
            Assert.Equal(0, report.RecoveredSongs);
            Assert.Null(await third.FindByVideoIdAsync("abcdefghijk"));
            foreach (var p in await third.GetPlaylistsAsync())
                Assert.DoesNotContain("abcdefghijk", (await third.GetPlaylistSongsAsync(p.Id)).Select(s => s.SourceVideoId));
            Assert.True(File.Exists(file));
        }

        _filesInUse = false;
        var (fourth, _) = await Boot();
        using (fourth) Assert.Null(await fourth.FindByVideoIdAsync("abcdefghijk"));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task A_song_removed_from_the_library_while_keeping_its_file_is_not_recovered()
    {
        MusicFile("abcdefghijk.m4a");
        var (first, _) = await Boot();
        await first.DeleteSongAsync((await first.FindByVideoIdAsync("abcdefghijk"))!.Id, deleteFile: false);
        first.Dispose();

        var (second, report) = await Boot(); // the library is empty again, the file and a backup still there
        using (second)
        {
            Assert.Equal(0, report.RecoveredSongs);
            Assert.Equal(0, report.SongCount);
        }
    }

    [Fact]
    public async Task Downloading_a_song_again_cancels_its_pending_file_delete()
    {
        var file = MusicFile("abcdefghijk.m4a");
        var (first, _) = await Boot();
        _filesInUse = true;
        await first.DeleteSongAsync((await first.FindByVideoIdAsync("abcdefghijk"))!.Id, deleteFile: true);
        await first.AddSongAsync(new NewSong("Again", "A", "abcdefghijk", file, 1000, null));
        first.Dispose();

        _filesInUse = false;
        var (second, _) = await Boot();
        using (second) Assert.NotNull(await second.FindByVideoIdAsync("abcdefghijk"));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task A_second_start_recovers_nothing()
    {
        MusicFile("abcdefghijk.m4a");
        var (first, r1) = await Boot();
        first.Dispose();

        var (second, r2) = await Boot();
        using (second)
        {
            Assert.Equal(1, r1.RecoveredSongs);
            Assert.Equal(0, r2.RecoveredSongs);
            Assert.Equal(1, r2.SongCount);
        }
    }

    [Fact]
    public async Task A_database_from_a_newer_app_is_left_alone_and_reported()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => { InsertSong(c, 1, "vid0000001", "Future"); Exec(c, "PRAGMA user_version = 4"); });
        MusicFile("abcdefghijk.m4a");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.True(store.IsReadOnly);
            Assert.NotNull(report.Problem);
            Assert.NotNull(report.BackupFile);
            Assert.Equal(0, report.RecoveredSongs);
            Assert.Equal(1, report.SongCount);
        }
    }

    [Fact]
    public async Task A_damaged_database_is_kept_aside_and_the_library_is_rebuilt()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(_paths.DatabaseFile, "this is not a database, just some bytes that are long enough to look like a header....");
        MusicFile("abcdefghijk.m4a");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.False(store.IsReadOnly);
            Assert.Contains("damaged", report.Problem, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, report.RecoveredSongs);
            Assert.Equal(1, report.SongCount);
        }
        var aside = Assert.Single(Directory.GetFiles(_paths.DataDirectory, "music-app.db.damaged-*"));
        Assert.StartsWith("this is not a database", await File.ReadAllTextAsync(aside), StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_damaged_database_is_moved_aside_liked_songs_do_not_merge_into_another_playlist()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        CreateFixture(Path.Combine(_paths.BackupsDirectory, "music-app-20261201-000000000.db"), 3, c =>
        {
            InsertSong(c, 1, "zzzzzzzzzzz", "Liked one");
            InsertSong(c, 2, "lmnopqrstuv", "Workout one");
            Exec(c, "INSERT INTO playlists (id,name,createdAt) VALUES (1,'Liked Songs',1), (2,'Workout',2)");
            Exec(c, "INSERT INTO playlist_song_cross_ref VALUES (1,1,0,1),(2,2,0,1)");
        });
        await File.WriteAllTextAsync(_paths.DatabaseFile, "this is not a database, just some bytes that are long enough to look like a header....");
        MusicFile("zzzzzzzzzzz.m4a");
        MusicFile("lmnopqrstuv.m4a");
        var liked = new InMemoryLikedPlaylist { LikedPlaylistId = 1 }; // the old database's id

        var (store, report) = await Boot(liked);
        using (store)
        {
            Assert.Equal(2, report.RecoveredSongs);
            var playlists = await store.GetPlaylistsAsync();
            var likedList = playlists.Single(p => p.IsLiked);
            var workout = playlists.Single(p => p.Name == "Workout");
            Assert.Equal(["zzzzzzzzzzz"], (await store.GetPlaylistSongsAsync(likedList.Id)).Select(s => s.SourceVideoId));
            Assert.Equal(["lmnopqrstuv"], (await store.GetPlaylistSongsAsync(workout.Id)).Select(s => s.SourceVideoId));
            Assert.Equal(likedList.Id, liked.LikedPlaylistId);
            Assert.False(await store.IsLikedAsync((await store.FindByVideoIdAsync("lmnopqrstuv"))!.Id));
        }
    }

    [Fact]
    public async Task A_backup_that_cannot_be_written_is_reported_and_the_library_still_opens()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => InsertSong(c, 1, "vid0000001", "Song"));
        await File.WriteAllTextAsync(_paths.BackupsDirectory, "a file where the backups folder should be");

        var (store, report) = await Boot();
        using (store)
        {
            Assert.Null(report.BackupFile);
            Assert.Contains("backup", report.Problem, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, report.SongCount);
        }
    }

    [Fact]
    public async Task A_backup_that_fails_half_way_leaves_no_partial_file()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3, c => InsertSong(c, 1, "vid0000001", "Song"));

        var (store, report) = await LibraryBootstrap.OpenAsync(_paths, Options() with { AfterBackupWritten = _ => throw new IOException("disk full") });
        using (store)
        {
            Assert.Null(report.BackupFile);
            Assert.Contains("disk full", report.Problem, StringComparison.Ordinal);
            Assert.Equal(1, report.SongCount);
        }
        Assert.Empty(Backups());
    }

    [Fact]
    public async Task A_database_busy_in_another_process_is_waited_for_and_backed_up_consistently()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3);
        var holder = Open(_paths.DatabaseFile);
        Exec(holder, "PRAGMA journal_mode = WAL");
        Exec(holder, "PRAGMA locking_mode = EXCLUSIVE");
        InsertSong(holder, 1, "vid0000001", "Written while busy");
        var release = Task.Run(async () => { await Task.Delay(400); holder.Dispose(); });

        var (store, report) = await Boot();
        await release;
        using (store)
        {
            Assert.NotNull(report.BackupFile);
            using var backup = Open(report.BackupFile!, SqliteOpenMode.ReadOnly);
            Assert.Equal("delete", Scalar<string>(backup, "PRAGMA journal_mode"));
            Assert.Equal("Written while busy", Scalar<string>(backup, "SELECT title FROM songs"));
        }
    }

    [Fact]
    public async Task A_damaged_database_is_backed_up_raw_together_with_its_wal()
    {
        Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(_paths.DatabaseFile, "this is not a database, just some bytes that are long enough to look like a header....");
        await File.WriteAllTextAsync(_paths.DatabaseFile + "-wal", "wal bytes");

        var (store, report) = await Boot();
        store.Dispose();

        Assert.StartsWith("this is not a database", await File.ReadAllTextAsync(report.BackupFile!), StringComparison.Ordinal);
        Assert.Equal("wal bytes", await File.ReadAllTextAsync(report.BackupFile + "-wal"));
    }

    [Fact]
    public void Donor_databases_are_read_from_an_owner_only_temporary_copy_that_is_removed_afterwards()
    {
        if (OperatingSystem.IsWindows()) return;
        var donor = _dir.File("donor.db");
        CreateFixture(donor, 3, c => InsertSong(c, 1, "abcdefghijk", "Song"));
        string? copyDir = null;
        UnixFileMode? mode = null;

        var count = DonorDatabase.Read<long?>(donor, c =>
        {
            copyDir = Path.GetDirectoryName(c.DataSource);
            mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(copyDir!);
            return Scalar<long>(c, "SELECT COUNT(*) FROM songs");
        });

        Assert.Equal(1, count);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, mode);
        Assert.False(Directory.Exists(copyDir));
    }

    [Fact]
    public async Task The_backups_folder_is_owner_only_on_linux()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(_paths.DataDirectory);
        CreateFixture(_paths.DatabaseFile, 3);

        var (store, _) = await Boot();
        store.Dispose();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_paths.BackupsDirectory));
    }

    [Fact]
    public void The_taglib_reader_reads_title_artist_and_duration_and_never_throws()
    {
        var wav = _dir.File("abcdefghijk.wav");
        TestAudio.WriteSilentWav(wav, seconds: 2);
        using (var f = TagLib.File.Create(wav))
        {
            f.Tag.Title = "Wave";
            f.Tag.Performers = ["Waver"];
            f.Save();
        }
        var junk = _dir.File("junk.m4a");
        File.WriteAllText(junk, "not audio");

        var reader = new TagLibAudioTagReader();

        Assert.Equal(new AudioTags("Wave", "Waver", 2000), reader.Read(wav));
        Assert.Null(reader.Read(junk));
        Assert.Null(reader.Read(_dir.File("missing.mp3")));
    }
}
