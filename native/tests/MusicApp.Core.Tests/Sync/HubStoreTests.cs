using System.Text;
using System.Text.Json.Nodes;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A port of relay/src/test/.../HubStoreTest.kt.</summary>
public sealed class HubStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private long _clock = 1_000_000_000L;
    private readonly HubStore _store;

    public HubStoreTests() => _store = new HubStore(_dir.File("hub.db"), () => _clock);

    public void Dispose()
    {
        _store.Dispose();
        _dir.Dispose();
    }

    private static SyncRecord Record(string key, long at, string device = "dev-a", string type = RecordTypes.Song, string title = "t", bool deleted = false) =>
        new(type, key, at, device, deleted, deleted ? [] : new JsonObject { ["title"] = title });

    [Fact]
    public void A_new_record_is_accepted_and_shows_up_in_the_change_log_with_a_sequence_number()
    {
        var results = _store.Push("dev-a", [Record("song-1", 100)]);
        Assert.Equal(PushStatus.Accepted, Assert.Single(results).Status);
        var page = _store.ChangesSince(0, 100);
        var r = Assert.Single(page.Records);
        Assert.Equal(1, r.Seq);
        Assert.Equal(1, page.NextSeq);
        Assert.False(page.HasMore);
    }

    [Fact]
    public void The_later_edit_wins_and_the_loser_is_told_who_won()
    {
        _store.Push("dev-a", [Record("k", 200, title: "newer")]);
        var result = Assert.Single(_store.Push("dev-b", [Record("k", 100, title: "older")]));
        Assert.Equal(PushStatus.Superseded, result.Status);
        Assert.Equal("newer", result.Winner!.Fields.GetString("title"));
        Assert.Equal("dev-a", result.Winner.DeviceId);
    }

    [Fact]
    public void A_winning_edit_moves_the_record_to_the_end_of_the_log_and_ties_go_to_the_higher_device_id()
    {
        _store.Push("dev-a", [Record("k", 100), Record("other", 100)]);
        _store.Push("dev-b", [Record("k", 100, title: "b")]); // same ms, higher device id wins
        var page = _store.ChangesSince(0, 100);
        Assert.Equal(["other", "k"], page.Records.Select(r => r.Key));
        Assert.Equal("b", page.Records[1].Fields.GetString("title"));
        Assert.Equal(PushStatus.Superseded, _store.Push("dev-a", [Record("k", 100, title: "a")])[0].Status);
    }

    [Fact]
    public void Retrying_the_same_push_changes_nothing()
    {
        _store.Push("dev-a", [Record("k", 100)]);
        Assert.Equal(PushStatus.Accepted, _store.Push("dev-a", [Record("k", 100)])[0].Status);
        Assert.Equal(1, _store.ChangesSince(0, 100).NextSeq);
    }

    [Fact]
    public void A_delete_is_a_tombstone_without_data_that_wins_over_older_edits()
    {
        _store.Push("dev-a", [Record("k", 100)]);
        _store.Push("dev-b", [Record("k", 200, title: "ignored") with { Deleted = true }]);
        var stored = _store.Record(RecordTypes.Song, "k")!;
        Assert.True(stored.Deleted);
        Assert.Empty(stored.Fields);
        Assert.Equal(PushStatus.Superseded, _store.Push("dev-a", [Record("k", 150)])[0].Status);
        Assert.Equal(PushStatus.Accepted, _store.Push("dev-a", [Record("k", 300)])[0].Status);
    }

    [Fact]
    public void The_authenticated_device_authors_the_change_and_future_stamps_are_clamped()
    {
        _store.Push("real-device", [Record("k", _clock + 10 * SyncProtocol.MaxFutureSkewMs, device: "forged")]);
        var stored = _store.Record(RecordTypes.Song, "k")!;
        Assert.Equal("real-device", stored.DeviceId);
        Assert.Equal(_clock + SyncProtocol.MaxFutureSkewMs, stored.ModifiedAt);
    }

    [Fact]
    public void Results_keep_the_order_of_the_records_and_types_separate_keys()
    {
        var results = _store.Push("d", [Record("b", 1), Record("a", 1), Record("a", 1, type: RecordTypes.Playlist)]);
        Assert.Equal(["b", "a", "a"], results.Select(r => r.Key));
        Assert.Equal(3, _store.ChangesSince(0, 10).Records.Count);
    }

    [Fact]
    public void Invalid_records_reject_the_whole_push_and_apply_nothing()
    {
        var huge = new string('x', 300 * 1024);
        foreach (var bad in new[] { Record("k", 1, type: "bogus"), Record("", 1), Record(new string('k', 513), 1), Record("k", -1), Record("k", 1, title: huge) })
        {
            Assert.Throws<InvalidRecordException>(() => _store.Push("d", [Record("good", 1), bad]));
        }
        Assert.Empty(_store.ChangesSince(0, 10).Records);
        Assert.Throws<InvalidRecordException>(() => _store.Push("d", Enumerable.Range(0, 201).Select(i => Record("k" + i, 1)).ToList()));
    }

    [Fact]
    public void Pulling_pages_through_the_log_in_order_and_an_empty_pull_keeps_the_cursor()
    {
        _store.Push("d", Enumerable.Range(0, 5).Select(i => Record("k" + i, 1)).ToList());
        var first = _store.ChangesSince(0, 2);
        Assert.Equal(["k0", "k1"], first.Records.Select(r => r.Key));
        Assert.True(first.HasMore);
        var second = _store.ChangesSince(first.NextSeq, 2);
        Assert.Equal(["k2", "k3"], second.Records.Select(r => r.Key));
        var last = _store.ChangesSince(second.NextSeq, 2);
        Assert.False(last.HasMore);
        var empty = _store.ChangesSince(last.NextSeq, 2);
        Assert.Empty(empty.Records);
        Assert.Equal(last.NextSeq, empty.NextSeq);
        Assert.Equal(5, _store.ChangesSince(0, 100_000).Records.Count);
        Assert.Single(_store.ChangesSince(0, 0).Records); // at least one
    }

    [Fact]
    public void The_log_survives_reopening_and_the_hub_id_is_stable()
    {
        _store.Push("d", [Record("k", 1)]);
        var id = _store.HubId;
        _store.Dispose();
        using var again = new HubStore(_dir.File("hub.db"), () => _clock);
        Assert.Equal(id, again.HubId);
        Assert.Single(again.ChangesSince(0, 10).Records);
        again.Push("d", [Record("k2", 1)]);
        Assert.Equal(2, again.ChangesSince(1, 10).Records[0].Seq);
    }

    [Fact]
    public void A_pairing_code_pairs_exactly_one_device()
    {
        var code = _store.CreatePairingToken();
        var paired = _store.RedeemPairingToken(code, "Phone", "android");
        Assert.NotNull(paired);
        Assert.Equal(_store.HubId, paired.HubId);
        Assert.Null(_store.RedeemPairingToken(code, "Second", "android"));
        Assert.Single(_store.Devices());
    }

    [Fact]
    public void Withdrawn_and_expired_codes_no_longer_work()
    {
        var a = _store.CreatePairingToken();
        Assert.True(_store.CancelPairingToken(a));
        Assert.False(_store.CancelPairingToken(a));
        Assert.Null(_store.RedeemPairingToken(a, "x", "y"));
        var b = _store.CreatePairingToken();
        var c = _store.CreatePairingToken(ttlMs: 60_000);
        Assert.Equal(2, _store.CancelAllPairingTokens());
        Assert.Null(_store.RedeemPairingToken(b, "x", "y"));
        var d = _store.CreatePairingToken(ttlMs: 60_000);
        _clock += 60_001;
        Assert.Null(_store.RedeemPairingToken(d, "Late", "test"));
        Assert.Null(_store.RedeemPairingToken(c, "Late", "test"));
    }

    [Fact]
    public void Two_devices_racing_with_the_same_code_cannot_both_win()
    {
        var code = _store.CreatePairingToken();
        var winners = 0;
        Parallel.For(0, 8, i => { if (_store.RedeemPairingToken(code, "Device " + i, "test") != null) Interlocked.Increment(ref winners); });
        Assert.Equal(1, winners);
        Assert.Single(_store.Devices());
    }

    [Fact]
    public void Unknown_tampered_or_empty_codes_pair_nothing_but_whitespace_is_forgiven()
    {
        var code = _store.CreatePairingToken();
        foreach (var bad in new[] { "", "   ", "not-a-real-code", code + "x", code[..^1] })
            Assert.Null(_store.RedeemPairingToken(bad, "Attacker", "test"));
        Assert.Empty(_store.Devices());
        Assert.NotNull(_store.RedeemPairingToken("  " + code + "\n", "Phone", "android"));
    }

    [Fact]
    public void Tokens_authenticate_and_only_their_hashes_are_stored()
    {
        var code = _store.CreatePairingToken();
        var paired = _store.RedeemPairingToken(code, "Phone", "android")!;
        var device = _store.Authenticate(paired.DeviceToken);
        Assert.Equal(paired.DeviceId, device?.Id);
        Assert.Equal("Phone", device?.Name);
        Assert.Null(_store.Authenticate(paired.DeviceToken + "x"));
        Assert.Null(_store.Authenticate(""));
        _store.Checkpoint();
        var raw = string.Concat(Directory.GetFiles(_dir.Path).Select(f => Encoding.Latin1.GetString(ReadShared(f))));
        Assert.DoesNotContain(paired.DeviceToken, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(code, raw, StringComparison.Ordinal);
        Assert.Contains(SyncJson.Sha256Hex(paired.DeviceToken), raw, StringComparison.Ordinal);
    }

    private static byte[] ReadShared(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    [Fact]
    public void Revoking_locks_a_device_out_by_id_or_unambiguous_prefix_only()
    {
        var a = _store.RegisterLocalDevice("A");
        var b = _store.RegisterLocalDevice("B");
        foreach (var bad in new[] { "", " ", a.DeviceId[..1], a.DeviceId[..(HubStore.MinIdPrefix - 1)], "zzzzzzzz" })
            Assert.False(_store.RevokeDevice(bad));
        Assert.True(_store.RevokeDevice(a.DeviceId[..HubStore.MinIdPrefix]) || _store.RevokeDevice(a.DeviceId));
        Assert.Null(_store.Authenticate(a.DeviceToken));
        Assert.NotNull(_store.Authenticate(b.DeviceToken));
        Assert.False(_store.RevokeDevice(a.DeviceId));
        Assert.Equal(["B"], _store.Devices().Where(d => !d.IsRevoked).Select(d => d.Name));
    }

    [Fact]
    public void Last_seen_is_updated_at_most_once_a_minute_and_names_are_bounded()
    {
        var paired = _store.RegisterLocalDevice("  " + new string('n', 500) + "  ");
        _store.RegisterLocalDevice("   ");
        var created = _store.Devices()[0].LastSeenAt;
        _clock += 10_000;
        _store.Authenticate(paired.DeviceToken);
        Assert.Equal(created, _store.Devices()[0].LastSeenAt);
        _clock += 120_000;
        _store.Authenticate(paired.DeviceToken);
        Assert.Equal(_clock, _store.Devices()[0].LastSeenAt);
        Assert.Equal([64, "Device".Length], _store.Devices().Select(d => d.Name.Length));
        Assert.Equal("desktop", _store.Devices()[0].Platform);
    }

    [Fact]
    public void Meta_values_and_blob_hashes_round_trip()
    {
        Assert.Null(_store.MetaGet(HubStore.MetaName));
        _store.MetaPut(HubStore.MetaName, "x");
        _store.MetaPut(HubStore.MetaName, "y");
        Assert.Equal("y", _store.MetaGet(HubStore.MetaName));
        _store.CacheBlobHash("a.m4a", 1, 2, "h");
        Assert.Equal("h", _store.CachedBlobHash("a.m4a", 1, 2));
        Assert.Null(_store.CachedBlobHash("a.m4a", 1, 3));
        _store.ForgetBlobHash("a.m4a");
        Assert.Null(_store.CachedBlobHash("a.m4a", 1, 2));
    }

    [Fact]
    public void The_database_file_is_owner_only_and_closing_twice_is_harmless()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_dir.File("hub.db")));
        _store.Dispose();
        _store.Dispose();
    }
}
