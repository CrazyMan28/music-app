using System.Security.Cryptography;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A port of relay/src/test/.../BlobStoreTest.kt.</summary>
public sealed class BlobStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly HubStore _store;
    private readonly BlobStore _blobs;
    private string BlobDir => Path.Combine(_dir.Path, "blobs");

    public BlobStoreTests()
    {
        _store = new HubStore(_dir.File("hub.db"));
        _blobs = new BlobStore(BlobDir, _store, maxBytes: 100_000);
    }

    public void Dispose()
    {
        _store.Dispose();
        _dir.Dispose();
    }

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    private PutResult Put(string name, byte[] data, string? sha = null, long? declared = null) =>
        _blobs.Put(name, sha ?? Sha(data), declared ?? data.Length, new MemoryStream(data));

    private static readonly byte[] Data = "some audio bytes"u8.ToArray();

    [Fact]
    public void A_verified_upload_becomes_visible_with_its_hash_even_in_upper_case()
    {
        Assert.Equal(PutResult.Stored, Put("dQw4w9WgXcQ.m4a", Data, Sha(Data).ToUpperInvariant()));
        Assert.True(_blobs.Exists("dQw4w9WgXcQ.m4a"));
        Assert.Equal(Data.Length, _blobs.Size("dQw4w9WgXcQ.m4a"));
        Assert.Equal(Sha(Data), _blobs.Sha256("dQw4w9WgXcQ.m4a"));
    }

    [Fact]
    public void Corrupt_cut_off_or_oversized_uploads_leave_nothing_behind()
    {
        Assert.Equal(PutResult.HashMismatch, Put("dQw4w9WgXcQ.m4a", Data, Sha("other"u8.ToArray())));
        Assert.Equal(PutResult.Incomplete, Put("dQw4w9WgXcQ.m4a", Data, declared: Data.Length + 1));
        Assert.Equal(PutResult.TooLarge, Put("dQw4w9WgXcQ.m4a", Data, declared: Data.Length - 1));
        Assert.Equal(PutResult.TooLarge, Put("dQw4w9WgXcQ.m4a", new byte[100_001]));
        Assert.False(_blobs.Exists("dQw4w9WgXcQ.m4a"));
        Assert.Empty(Directory.GetFiles(BlobDir));
    }

    [Fact]
    public void An_abandoned_upload_cleans_up_and_half_an_upload_is_never_visible()
    {
        using (var upload = _blobs.BeginUpload("dQw4w9WgXcQ.m4a")!)
        {
            Assert.True(upload.Write(Data, 0, 4));
            Assert.False(_blobs.Exists("dQw4w9WgXcQ.m4a"));
        }
        Assert.Empty(Directory.GetFiles(BlobDir));
    }

    [Fact]
    public void Uploading_again_replaces_the_file_but_a_failed_reupload_keeps_the_good_one()
    {
        Put("dQw4w9WgXcQ.m4a", Data);
        var newer = "newer bytes"u8.ToArray();
        Assert.Equal(PutResult.Stored, Put("dQw4w9WgXcQ.m4a", newer));
        Assert.Equal(Sha(newer), _blobs.Sha256("dQw4w9WgXcQ.m4a"));
        Assert.Equal(PutResult.HashMismatch, Put("dQw4w9WgXcQ.m4a", Data, Sha(newer)));
        Assert.Equal(newer, File.ReadAllBytes(_blobs.FileFor("dQw4w9WgXcQ.m4a")!));
    }

    [Fact]
    public void A_file_the_hub_did_not_write_is_hashed_once_then_cached_until_it_changes()
    {
        var file = Path.Combine(BlobDir, "dQw4w9WgXcQ.m4a");
        File.WriteAllBytes(file, Data);
        Assert.Equal(Sha(Data), _blobs.Sha256("dQw4w9WgXcQ.m4a"));
        var info = new FileInfo(file);
        Assert.Equal(Sha(Data), _store.CachedBlobHash("dQw4w9WgXcQ.m4a", info.Length, new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds()));
        var changed = "changed!changed!"u8.ToArray();
        File.WriteAllBytes(file, changed);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(Sha(changed), _blobs.Sha256("dQw4w9WgXcQ.m4a"));
    }

    [Fact]
    public void Deleting_removes_the_file_and_its_hash()
    {
        Put("dQw4w9WgXcQ.m4a", Data);
        _blobs.Sha256("dQw4w9WgXcQ.m4a");
        Assert.True(_blobs.Delete("dQw4w9WgXcQ.m4a"));
        Assert.False(_blobs.Exists("dQw4w9WgXcQ.m4a"));
        Assert.Null(_blobs.Sha256("dQw4w9WgXcQ.m4a"));
        Assert.False(_blobs.Delete("dQw4w9WgXcQ.m4a"));
    }

    [Theory]
    [InlineData("../escape.m4a")]
    [InlineData("..%2Fescape.m4a")]
    [InlineData("/etc/passwd")]
    [InlineData("sub/dQw4w9WgXcQ.m4a")]
    [InlineData("dQw4w9WgXcQ.m4a/")]
    [InlineData("")]
    [InlineData(".hidden.m4a")]
    public void Hostile_names_never_reach_the_file_system(string name)
    {
        Assert.Null(_blobs.FileFor(name));
        Assert.Null(_blobs.BeginUpload(name));
        Assert.False(_blobs.Exists(name));
        Assert.False(_blobs.Delete(name));
    }

    [Fact]
    public void Stale_temp_files_from_a_crashed_upload_are_swept_at_start_up()
    {
        var stale = Path.Combine(BlobDir, ".dQw4w9WgXcQ.m4a.part-1234");
        var fresh = Path.Combine(BlobDir, ".dQw4w9WgXcQ.m4a.part-5678");
        File.WriteAllBytes(stale, Data);
        File.WriteAllBytes(fresh, Data);
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));
        _ = new BlobStore(BlobDir, _store);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
    }
}
