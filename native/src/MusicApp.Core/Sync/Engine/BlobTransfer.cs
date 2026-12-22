using MusicApp.Core.Library;
using MusicApp.Core.Sync.Client;

namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// Each audio file's SHA-256, keyed by size and modification time, and whether the hub is known to
/// have it (BlobIndex in BlobTransfer.kt, the <c>sync_blob</c> table). Hashing runs outside the library lock.
/// </summary>
internal sealed class BlobIndex(SqliteLibraryStore library)
{
    public async Task<string> Sha256Async(string videoId, string ext, FileInfo file, CancellationToken ct)
    {
        file.Refresh();
        var bytes = file.Length;
        var modified = Hub.BlobStore.MtimeMs(file);
        var cached = await library.SyncReadAsync(a => a.Db.Blob(videoId), ct).ConfigureAwait(false);
        if (cached != null && cached.Ext == ext && cached.Bytes == bytes && cached.LastModified == modified) return cached.Sha256;
        var sha = await Task.Run(() => HubApi.Sha256Of(file.FullName), ct).ConfigureAwait(false);
        // New or changed content: whatever the hub has is no longer known to match.
        await library.SyncWriteAsync(a => { a.Db.UpsertBlob(new BlobRow(videoId, ext, bytes, modified, sha, OnHub: false)); return true; }, raiseChanged: false, ct).ConfigureAwait(false);
        return sha;
    }

    public async Task<bool> IsOnHubAsync(string videoId, CancellationToken ct) =>
        (await library.SyncReadAsync(a => a.Db.Blob(videoId), ct).ConfigureAwait(false))?.OnHub == true;

    public Task MarkOnHubAsync(string videoId, bool onHub, CancellationToken ct) =>
        library.SyncWriteAsync(a =>
        {
            if (a.Db.Blob(videoId) is { } blob && blob.OnHub != onHub) a.Db.UpsertBlob(blob with { OnHub = onHub });
            return true;
        }, raiseChanged: false, ct);
}

/// <summary>Moves audio files between the music folder and the hub (BlobTransfer.kt).</summary>
internal sealed class BlobTransfer(BlobIndex index, string musicDirectory)
{
    /// <summary>Makes sure the hub has this file, uploading it if not; true when an upload happened. <paramref name="force"/> skips the "known to be there" shortcut.</summary>
    public async Task<bool> EnsureOnHubAsync(HubApi api, string videoId, string ext, FileInfo file, bool force, CancellationToken ct)
    {
        var name = BlobNames.Of(videoId, ext);
        var sha = await index.Sha256Async(videoId, ext, file, ct).ConfigureAwait(false);
        if (!force && await index.IsOnHubAsync(videoId, ct).ConfigureAwait(false)) return false;
        if (string.Equals(await api.BlobHashAsync(name, ct).ConfigureAwait(false), sha, StringComparison.OrdinalIgnoreCase))
        {
            await index.MarkOnHubAsync(videoId, true, ct).ConfigureAwait(false);
            return false;
        }
        await api.UploadBlobAsync(name, file.FullName, sha, ct).ConfigureAwait(false);
        await index.MarkOnHubAsync(videoId, true, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The hub's audio for <paramref name="videoId"/> in the music folder: a file already there with the
    /// right hash is adopted; otherwise it is downloaded (resuming), verified and moved into place
    /// atomically, so the music folder never holds half a file.
    /// </summary>
    public async Task<FileInfo> FetchAsync(HubApi api, string videoId, SongAudio audio, CancellationToken ct)
    {
        var name = BlobNames.Of(videoId, audio.Ext);
        Directory.CreateDirectory(musicDirectory);
        var target = new FileInfo(Path.Combine(musicDirectory, name));
        if (target.Exists && string.Equals(await index.Sha256Async(videoId, audio.Ext, target, ct).ConfigureAwait(false), audio.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            await index.MarkOnHubAsync(videoId, true, ct).ConfigureAwait(false);
            return target;
        }
        var part = Path.Combine(musicDirectory, $".{name}.sync-part");
        await api.DownloadBlobAsync(name, part, audio.Sha256, ct: ct).ConfigureAwait(false);
        File.Move(part, target.FullName, overwrite: true);
        target.Refresh();
        await index.Sha256Async(videoId, audio.Ext, target, ct).ConfigureAwait(false);
        await index.MarkOnHubAsync(videoId, true, ct).ConfigureAwait(false);
        return target;
    }
}
