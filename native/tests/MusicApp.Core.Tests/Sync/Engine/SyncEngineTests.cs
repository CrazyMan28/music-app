using System.Text.Json.Nodes;
using MusicApp.Core.Library;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Client;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Core.Tests.Sync.Engine;

/// <summary>The engine against a real hub, two devices with their own library databases (SyncEngineTest.kt).</summary>
public sealed class SyncEngineTests : IDisposable
{
    private readonly SyncWorld _world = new();
    public void Dispose() => _world.Dispose();

    // ---- pairing ---------------------------------------------------------------------------------

    [Fact]
    public async Task Pairing_saves_the_connection_and_a_used_code_is_explained()
    {
        var device = _world.UnpairedDevice("Laptop");
        var link = _world.Hub.CreatePairingLink();
        Assert.False(device.Engine.IsConnected);

        var paired = Assert.IsType<PairResult.Success>(await device.Engine.PairAsync(link, "Laptop", "linux"));

        Assert.True(device.Engine.IsConnected);
        Assert.Equal(_world.Hub.HubId, paired.Connection.HubId);
        Assert.Equal("Test hub", paired.Connection.Name);
        Assert.Equal(_world.Hub.Fingerprint, paired.Connection.Fingerprint);
        Assert.False(paired.Connection.IsLocalHost);
        Assert.Equal(link.Addresses[0].ToString(), paired.Connection.LastGoodAddress);
        var stored = HubConnection.FromJson(device.Credentials.ConnectionJson)!;
        Assert.Equal(paired.Connection.DeviceToken, stored.DeviceToken);
        Assert.Equal("linux", Assert.Single(_world.Hub.Devices()).Platform);

        var other = _world.UnpairedDevice("Other");
        var failure = Assert.IsType<PairResult.Failure>(await other.Engine.PairAsync(link, "Other", "linux"));
        Assert.StartsWith("That pairing code has already been used or has expired", failure.Message, StringComparison.Ordinal);
        Assert.False(other.Engine.IsConnected);
    }

    [Fact]
    public async Task Pairing_with_an_unreachable_or_impostor_hub_saves_nothing()
    {
        var device = _world.UnpairedDevice("Laptop");
        var real = _world.Hub.CreatePairingLink();
        var unreachable = new PairingLink(real.HubId, real.Fingerprint, real.Token, [new HubAddress("127.0.0.1", 1)], real.Name, real.Kind);
        var impostor = new PairingLink(real.HubId, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", real.Token, real.Addresses, real.Name, real.Kind);

        Assert.StartsWith("Couldn't reach \"Test hub\"", Assert.IsType<PairResult.Failure>(await device.Engine.PairAsync(unreachable, "L", "linux")).Message, StringComparison.Ordinal);
        Assert.IsType<PairResult.Failure>(await device.Engine.PairAsync(impostor, "L", "linux"));
        Assert.Null(device.Credentials.ConnectionJson);
        Assert.Empty(_world.Hub.Devices());
    }

    [Fact]
    public async Task Not_paired_means_not_connected()
    {
        var device = _world.UnpairedDevice("Laptop");
        Assert.IsType<SyncOutcome.NotConnected>(await device.Engine.RunOnceAsync());
    }

    // ---- what syncs ------------------------------------------------------------------------------

    [Fact]
    public async Task A_song_and_its_audio_reach_another_device()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var audio = SyncWorld.Audio(1);
        await a.AddSongAsync("aaaaaaaaaaa", audio, "Numb", "Linkin Park", 187_000);

        var pushed = await a.SyncAsync();
        var pulled = await b.SyncAsync();

        Assert.Equal(1, pushed.AudioUploaded);
        Assert.True(pushed.RecordsPushed >= 1);
        Assert.Equal(1, pulled.AudioDownloaded);
        Assert.Equal(0, pulled.WaitingForAudio);
        var song = Assert.Single(await b.Store.GetSongsAsync());
        Assert.Equal(("Numb", "Linkin Park", 187_000L, "https://i.ytimg.com/aaaaaaaaaaa"), (song.Title, song.Artist, song.DurationMs, song.ThumbnailUrl));
        var file = Path.Combine(b.MusicDir, "aaaaaaaaaaa.m4a");
        Assert.Equal(file, song.LocalPath);
        Assert.Equal(audio, await File.ReadAllBytesAsync(file));
        Assert.Equal((await a.Store.GetSongsAsync())[0].AddedAt, song.AddedAt);
        // Stored the way the old app stores it, so either app (and the old engine) reads it.
        Assert.Equal(LegacyFileUri.FromPath(file), Assert.Single(b.Rows("SELECT localUri FROM songs")));
        Assert.Equal("m4a", Assert.Single(b.Rows("SELECT sourceFormat FROM songs")));
        Assert.Empty(Directory.GetFiles(b.MusicDir, ".*"));
    }

    [Fact]
    public async Task Song_records_have_exactly_the_kotlin_engines_fields()
    {
        var a = await _world.PairedDeviceAsync("A");
        var audio = SyncWorld.Audio(2, 1234);
        await a.AddSongAsync("bbbbbbbbbbb", audio, "Title", "Artist", 5_000);
        await a.SyncAsync();

        var record = _world.Hub.Store.Record(RecordTypes.Song, "bbbbbbbbbbb")!;
        var addedAt = (await a.Store.GetSongsAsync())[0].AddedAt.ToUnixTimeMilliseconds();
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(audio));
        Assert.Equal(
            $$$"""{"title":"Title","artist":"Artist","thumbnailUrl":"https://i.ytimg.com/bbbbbbbbbbb","durationMs":5000,"addedAt":{{{addedAt}}},"audio":{"ext":"m4a","bytes":1234,"sha256":"{{{sha}}}"}}""",
            SyncJson.Print(record.Fields));
        Assert.Equal(addedAt, record.ModifiedAt); // a never-synced row is stamped with its own creation time
        // What is remembered locally is the fingerprint of the row without the hash, as the Kotlin engine stores it.
        var local = $$$"""{"title":"Title","artist":"Artist","thumbnailUrl":"https://i.ytimg.com/bbbbbbbbbbb","durationMs":5000,"addedAt":{{{addedAt}}},"audio":{"ext":"m4a","bytes":1234}}""";
        Assert.Equal($"song|bbbbbbbbbbb|0|1|{SyncJson.Fingerprint(SyncJson.ParseObject(local))}",
            Assert.Single(a.Rows("SELECT recordType, recordKey, dirty, applied, fingerprint FROM sync_state WHERE recordType = 'song'")));
    }

    [Fact]
    public async Task Playlists_their_order_and_liked_songs_reach_another_device()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var s1 = await a.AddSongAsync("ccccccccccc", SyncWorld.Audio(3));
        var s2 = await a.AddSongAsync("ddddddddddd", SyncWorld.Audio(4));
        var mix = await a.Store.CreatePlaylistAsync("Road trip");
        await a.Store.AddToPlaylistAsync(mix.Id, s2.Id);
        await a.Store.AddToPlaylistAsync(mix.Id, s1.Id);
        await a.Store.ToggleLikeAsync(s1.Id);

        await a.SyncAsync();
        await b.SyncAsync();

        var playlists = await b.Store.GetPlaylistsAsync();
        Assert.Equal([Playlist.LikedName, "Road trip"], playlists.Select(p => p.Name));
        var road = playlists.Single(p => p.Name == "Road trip");
        Assert.Equal(["ddddddddddd", "ccccccccccc"], (await b.Store.GetPlaylistSongsAsync(road.Id)).Select(s => s.SourceVideoId));
        var bSong = (await b.Store.FindByVideoIdAsync("ccccccccccc"))!;
        Assert.True(await b.Store.IsLikedAsync(bSong.Id));
        Assert.NotNull(_world.Hub.Store.Record(RecordTypes.Playlist, RecordKeys.LikedPlaylist));
        Assert.NotNull(_world.Hub.Store.Record(RecordTypes.PlaylistItem, RecordKeys.Join(RecordKeys.LikedPlaylist, "ccccccccccc")));
        // The same playlist identity on both devices.
        Assert.Equal(a.Rows("SELECT syncId FROM playlists WHERE name = 'Road trip'"), b.Rows("SELECT syncId FROM playlists WHERE name = 'Road trip'"));
    }

    [Fact]
    public async Task Labels_chats_and_preferences_reach_another_device()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var song = await a.AddSongAsync("eeeeeeeeeee", SyncWorld.Audio(5));
        var label = a.Exec("INSERT INTO labels (name, createdAt) VALUES ('Gym', 10)");
        a.Exec("INSERT INTO song_labels (songId, labelId, addedAt) VALUES ($s, $l, 20)", ("$s", song.Id), ("$l", label));
        var session = a.Exec("INSERT INTO chat_sessions (title, createdAt, updatedAt, syncId) VALUES ('Workout ideas', 30, 40, NULL)");
        a.Exec("INSERT INTO chat_messages (sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt, syncId) VALUES ($s, 'user', 'Something fast ✨', NULL, NULL, NULL, 50, NULL)", ("$s", session));
        a.Exec("INSERT INTO chat_messages (sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt, syncId) VALUES ($s, 'tool', '{}', '[]', 'call-1', 'search', 60, NULL)", ("$s", session));
        a.Prefs.Set(SyncedPreferenceKeys.ThemeMode, "DARK");
        a.Prefs.Set(SyncedPreferenceKeys.Accent, "TEAL");

        await a.SyncAsync();
        await b.SyncAsync();

        Assert.Equal(["Gym|10"], b.Rows("SELECT name, createdAt FROM labels"));
        Assert.Equal(["eeeeeeeeeee|Gym|20"], b.Rows("SELECT s.sourceVideoId, l.name, sl.addedAt FROM song_labels sl JOIN songs s ON s.id = sl.songId JOIN labels l ON l.id = sl.labelId"));
        Assert.Equal(a.Rows("SELECT title, createdAt, updatedAt, syncId FROM chat_sessions"), b.Rows("SELECT title, createdAt, updatedAt, syncId FROM chat_sessions"));
        Assert.Equal(
            a.Rows("SELECT role, content, toolCallsJson, toolCallId, toolName, createdAt, syncId FROM chat_messages ORDER BY createdAt"),
            b.Rows("SELECT role, content, toolCallsJson, toolCallId, toolName, createdAt, syncId FROM chat_messages ORDER BY createdAt"));
        Assert.Equal(2, b.Rows("SELECT id FROM chat_messages").Count);
        Assert.Equal("DARK", b.Prefs[SyncedPreferenceKeys.ThemeMode]);
        Assert.Equal("TEAL", b.Prefs[SyncedPreferenceKeys.Accent]);
        // A default does not overwrite another device's choice.
        Assert.Equal("DARK", a.Prefs[SyncedPreferenceKeys.ThemeMode]);
    }

    [Fact]
    public async Task Untouched_defaults_never_beat_a_choice_made_elsewhere()
    {
        var a = await _world.PairedDeviceAsync("A");
        a.Prefs.Set(SyncedPreferenceKeys.DiscordPresence, "true");
        await a.SyncAsync();
        var b = await _world.PairedDeviceAsync("B"); // joins later, with every preference at its default
        b.Tick(60_000);

        await b.SyncAsync();
        await a.SyncAsync();

        Assert.Equal("true", b.Prefs[SyncedPreferenceKeys.DiscordPresence]);
        Assert.Equal("true", a.Prefs[SyncedPreferenceKeys.DiscordPresence]);
    }

    // ---- deletes and conflicts ---------------------------------------------------------------------

    [Fact]
    public async Task Deleting_a_song_or_playlist_on_one_device_removes_it_on_the_other()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var song = await a.AddSongAsync("fffffffffff", SyncWorld.Audio(6));
        var keep = await a.AddSongAsync("ggggggggggg", SyncWorld.Audio(7));
        var list = await a.Store.CreatePlaylistAsync("Gone soon");
        await a.Store.AddToPlaylistAsync(list.Id, keep.Id);
        await a.SyncAsync();
        await b.SyncAsync();
        Assert.Equal(2, (await b.Store.GetSongsAsync()).Count);

        a.Tick();
        await a.Store.DeleteSongAsync(song.Id, deleteFile: true);
        await a.Store.DeletePlaylistAsync(list.Id);
        await a.SyncAsync();
        await b.SyncAsync();

        Assert.Equal(["ggggggggggg"], (await b.Store.GetSongsAsync()).Select(s => s.SourceVideoId));
        Assert.False(File.Exists(Path.Combine(b.MusicDir, "fffffffffff.m4a")));
        Assert.Empty(await b.Store.GetPlaylistsAsync());
        Assert.True(_world.Hub.Store.Record(RecordTypes.Song, "fffffffffff")!.Deleted);
        Assert.False(File.Exists(Path.Combine(_world.Hub.Config.BlobDirectory, "fffffffffff.m4a")));
    }

    [Fact]
    public async Task The_later_edit_wins_on_every_device_and_the_loser_is_told()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var list = await a.Store.CreatePlaylistAsync("Mix");
        await a.SyncAsync();
        await b.SyncAsync();
        var bList = (await b.Store.GetPlaylistsAsync()).Single();

        // Both rename while apart; B's rename is later and lands on the hub between A's pull and A's push.
        a.Tick(1_000);
        await a.Store.RenamePlaylistAsync(list.Id, "Mix (A)");
        b.Clock = a.Clock + 5_000;
        await b.Store.RenamePlaylistAsync(bList.Id, "Mix (B)");
        a.Engine.BeforePush = async () => await b.SyncAsync();
        var lost = await a.SyncAsync();
        a.Engine.BeforePush = null;
        await b.SyncAsync();

        Assert.Equal(1, lost.ConflictsLost);
        Assert.Equal("Mix (B)", (await a.Store.GetPlaylistsAsync()).Single().Name);
        Assert.Equal("Mix (B)", (await b.Store.GetPlaylistsAsync()).Single().Name);
        Assert.Equal("Mix (B)", _world.Hub.Store.ChangesSince(0, 500).Records.Single(r => r.Type == RecordTypes.Playlist).Fields.GetString("name"));
    }

    [Fact]
    public async Task An_edit_made_offline_survives_an_older_edit_from_elsewhere()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var list = await a.Store.CreatePlaylistAsync("Mix");
        await a.SyncAsync();
        await b.SyncAsync();

        a.Tick(1_000);
        await a.Store.RenamePlaylistAsync(list.Id, "Older");
        await a.SyncAsync(); // older edit reaches the hub first
        b.Clock = a.Clock + 10_000;
        var bList = (await b.Store.GetPlaylistsAsync()).Single();
        await b.Store.RenamePlaylistAsync(bList.Id, "Newer"); // made offline, later
        await b.SyncAsync();
        await a.SyncAsync();

        Assert.Equal("Newer", (await b.Store.GetPlaylistsAsync()).Single().Name);
        Assert.Equal("Newer", (await a.Store.GetPlaylistsAsync()).Single().Name);
    }

    [Fact]
    public async Task Playlists_with_the_same_name_made_before_syncing_become_one()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        await a.Store.CreatePlaylistAsync("Chill");
        var song = await b.AddSongAsync("hhhhhhhhhhh", SyncWorld.Audio(8));
        var bChill = await b.Store.CreatePlaylistAsync("chill");
        await b.Store.AddToPlaylistAsync(bChill.Id, song.Id);

        await a.SyncAsync();
        await b.SyncAsync();
        await a.SyncAsync();

        var aLists = await a.Store.GetPlaylistsAsync();
        var bLists = await b.Store.GetPlaylistsAsync();
        Assert.Single(aLists);
        Assert.Single(bLists);
        Assert.Equal(a.Rows("SELECT syncId FROM playlists"), b.Rows("SELECT syncId FROM playlists"));
        Assert.Equal(["hhhhhhhhhhh"], (await a.Store.GetPlaylistSongsAsync(aLists[0].Id)).Select(s => s.SourceVideoId));
    }

    // ---- audio ---------------------------------------------------------------------------------------

    [Fact]
    public async Task A_song_whose_audio_is_not_on_the_hub_waits_and_arrives_later()
    {
        var b = await _world.PairedDeviceAsync("B");
        var audio = SyncWorld.Audio(9, 5_000);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(audio));
        var phone = _world.Hub.RegisterLocalDevice("Phone");
        using var api = new HubApi($"https://127.0.0.1:{_world.Hub.Port}", _world.Hub.Fingerprint, phone.DeviceToken);
        await api.PushAsync([new SyncRecord(RecordTypes.Song, "iiiiiiiiiii", 1_000, "x", false,
            new JsonObject { ["title"] = "Later", ["artist"] = "", ["durationMs"] = 1, ["addedAt"] = 1_000, ["audio"] = new SongAudio("m4a", audio.Length, sha).ToJson() })]);
        var list = new SyncRecord(RecordTypes.Playlist, "pl-1", 1_000, "x", false, new JsonObject { ["name"] = "Waiting", ["createdAt"] = 1 });
        var item = new SyncRecord(RecordTypes.PlaylistItem, RecordKeys.Join("pl-1", "iiiiiiiiiii"), 1_000, "x", false, new JsonObject { ["position"] = 0, ["addedAt"] = 1 });
        await api.PushAsync([list, item]);

        var first = await b.SyncAsync();
        Assert.Equal(1, first.WaitingForAudio);
        Assert.Empty(await b.Store.GetSongsAsync());
        Assert.Empty(Directory.GetFiles(b.MusicDir, ".*"));

        var file = Path.Combine(b.MusicDir, "..", "upload.m4a");
        await File.WriteAllBytesAsync(file, audio);
        await api.UploadBlobAsync("iiiiiiiiiii.m4a", file, sha);
        var second = await b.SyncAsync();

        Assert.Equal(0, second.WaitingForAudio);
        Assert.Equal(1, second.AudioDownloaded);
        var song = Assert.Single(await b.Store.GetSongsAsync());
        Assert.Equal(audio, await File.ReadAllBytesAsync(song.LocalPath));
        Assert.Equal(["iiiiiiiiiii"], (await b.Store.GetPlaylistSongsAsync((await b.Store.GetPlaylistsAsync()).Single().Id)).Select(s => s.SourceVideoId));
    }

    [Fact]
    public async Task A_matching_file_already_in_the_music_folder_is_adopted_without_a_download()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        var audio = SyncWorld.Audio(10);
        await a.AddSongAsync("jjjjjjjjjjj", audio);
        await a.SyncAsync();
        await File.WriteAllBytesAsync(Path.Combine(b.MusicDir, "jjjjjjjjjjj.m4a"), audio);

        var summary = await b.SyncAsync();

        Assert.Equal(0, summary.AudioDownloaded);
        Assert.Single(await b.Store.GetSongsAsync());
    }

    [Fact]
    public async Task Audio_the_hub_lost_is_sent_again()
    {
        var a = await _world.PairedDeviceAsync("A");
        var song = await a.AddSongAsync("kkkkkkkkkkk", SyncWorld.Audio(11));
        await a.SyncAsync();
        File.Delete(Path.Combine(_world.Hub.Config.BlobDirectory, "kkkkkkkkkkk.m4a"));
        _world.Hub.Store.ForgetBlobHash("kkkkkkkkkkk.m4a");

        a.Tick();
        a.Exec("UPDATE songs SET title = 'Renamed' WHERE id = $id", ("$id", song.Id));
        var summary = await a.SyncAsync();

        Assert.Equal(1, summary.AudioUploaded);
        Assert.True(File.Exists(Path.Combine(_world.Hub.Config.BlobDirectory, "kkkkkkkkkkk.m4a")));
    }

    // ---- bookkeeping --------------------------------------------------------------------------------

    [Fact]
    public async Task A_second_pass_with_nothing_new_changes_nothing()
    {
        var a = await _world.PairedDeviceAsync("A");
        await a.AddSongAsync("lllllllllll", SyncWorld.Audio(12));
        await a.Store.CreatePlaylistAsync("P");
        await a.SyncAsync();
        var before = _world.Hub.Store.ChangesSince(0, 500).NextSeq;

        var again = await a.SyncAsync();

        Assert.Equal(0, again.RecordsPushed);
        Assert.Equal(0, again.AudioUploaded);
        Assert.Equal(before, _world.Hub.Store.ChangesSince(0, 500).NextSeq);
        a.Restart();
        Assert.Equal(0, (await a.SyncAsync()).RecordsPushed);
    }

    [Fact]
    public async Task A_cursor_from_another_database_is_not_trusted()
    {
        var a = await _world.PairedDeviceAsync("A");
        var b = await _world.PairedDeviceAsync("B");
        await a.AddSongAsync("mmmmmmmmmmm", SyncWorld.Audio(13));
        await a.SyncAsync();
        await b.SyncAsync();
        // B's database is replaced (restored from an old backup) but its credentials and cursor survive.
        b.Engine.Dispose();
        b.Store.Dispose();
        File.Delete(b.DatabaseFile);
        File.Delete(Path.Combine(b.MusicDir, "mmmmmmmmmmm.m4a"));
        b.Restart();

        await b.SyncAsync();

        Assert.Single(await b.Store.GetSongsAsync());
    }

    [Fact]
    public async Task A_removed_device_is_told_so_and_an_unreachable_hub_is_offline()
    {
        var a = await _world.PairedDeviceAsync("A");
        var connection = a.Engine.Connection!;
        _world.Hub.Revoke(connection.DeviceId);
        Assert.IsType<SyncOutcome.Revoked>(await a.Engine.RunOnceAsync());
        Assert.IsType<SyncOutcome.Revoked>(a.Engine.State.LastOutcome);

        var b = await _world.PairedDeviceAsync("B");
        _world.Hub.Stop();
        var offline = Assert.IsType<SyncOutcome.Offline>(await b.Engine.RunOnceAsync());
        Assert.Contains("Test hub", offline.Message, StringComparison.Ordinal);
        Assert.False(b.Engine.State.Running);
    }

    [Fact]
    public async Task Disconnecting_forgets_the_hub_tells_it_and_keeps_the_library()
    {
        var a = await _world.PairedDeviceAsync("A");
        await a.AddSongAsync("nnnnnnnnnnn", SyncWorld.Audio(14));
        await a.SyncAsync();
        var changes = new List<HubConnection?>();
        a.Engine.ConnectionChanged += (_, c) => changes.Add(c);

        await a.Engine.DisconnectAsync();

        Assert.False(a.Engine.IsConnected);
        Assert.Null(a.Credentials.ConnectionJson);
        Assert.Null(a.Credentials.CursorJson);
        Assert.True(Assert.Single(_world.Hub.Devices()).IsRevoked);
        Assert.Single(await a.Store.GetSongsAsync());
        Assert.Empty(a.Rows("SELECT * FROM sync_state"));
        Assert.Equal([null], changes);
    }

    [Fact]
    public async Task A_record_this_version_cannot_use_is_ignored_and_never_deleted()
    {
        var a = await _world.PairedDeviceAsync("A");
        var phone = _world.Hub.RegisterLocalDevice("Phone");
        using var api = new HubApi($"https://127.0.0.1:{_world.Hub.Port}", _world.Hub.Fingerprint, phone.DeviceToken);
        await api.PushAsync([new SyncRecord(RecordTypes.Pref, "some_future_pref", 1_000, "x", false, new JsonObject { ["value"] = "1" }),
            new SyncRecord(RecordTypes.Song, "ooooooooooo", 1_000, "x", false, new JsonObject { ["artist"] = "no title" })]);

        await a.SyncAsync();
        await a.SyncAsync();

        Assert.Equal(["ignored", "ignored"], a.Rows("SELECT fingerprint FROM sync_state WHERE recordKey IN ('some_future_pref', 'ooooooooooo')"));
        Assert.False(_world.Hub.Store.Record(RecordTypes.Pref, "some_future_pref")!.Deleted);
    }

    [Fact]
    public async Task The_state_reports_each_pass()
    {
        var a = await _world.PairedDeviceAsync("A");
        var phases = new List<string?>();
        a.Engine.StateChanged += (_, s) => { lock (phases) phases.Add(s.Phase); };

        await a.SyncAsync();

        Assert.Contains("Receiving changes", phases);
        Assert.Contains("Sending changes", phases);
        Assert.False(a.Engine.State.Running);
        Assert.Equal(a.Clock, a.Engine.State.LastSuccessAt);
        Assert.IsType<SyncOutcome.Success>(a.Engine.State.LastOutcome);
    }

    [Fact]
    public async Task A_connection_adopted_directly_is_used_as_is()
    {
        var device = _world.UnpairedDevice("Host");
        var local = _world.Hub.RegisterLocalDevice("This PC");
        var connection = new HubConnection(_world.Hub.HubId, HubKind.Pc, "This PC", _world.Hub.Fingerprint, [$"127.0.0.1:{_world.Hub.Port}"],
            local.DeviceId, local.DeviceToken, IsLocalHost: true);

        await device.Engine.AdoptAsync(connection);
        await device.AddSongAsync("ppppppppppp", SyncWorld.Audio(15));

        await device.SyncAsync();
        Assert.True(device.Engine.Connection!.IsLocalHost);
        Assert.NotNull(_world.Hub.Store.Record(RecordTypes.Song, "ppppppppppp"));
    }
}
