using System.Text.Json.Nodes;
using MusicApp.Core.Library;

namespace MusicApp.Core.Sync.Engine;

internal abstract record ApplyResult
{
    private ApplyResult() { }

    /// <summary>Written to the local tables; <see cref="Fingerprint"/> describes the row as it now is.</summary>
    public sealed record Applied(string Fingerprint) : ApplyResult;

    /// <summary>Cannot be applied yet (something it needs has not arrived, or its audio could not be fetched). Retried later.</summary>
    public sealed record Pending : ApplyResult;

    /// <summary>Not something this version can use.</summary>
    public sealed record Ignored : ApplyResult;
}

/// <summary>
/// Writes records from the hub into the library's tables, and deletes what the hub says is deleted
/// (RecordApplier.kt). Song and playlist deletes go through the library's own methods (the song's file
/// goes too; the liked playlist id is forgotten). Records that need others report Pending.
/// </summary>
internal sealed class RecordApplier(
    SqliteLibraryStore library,
    RecordMapper mapper,
    ISyncedPreferences preferences,
    string musicDirectory,
    BlobIndex index,
    Func<long> now)
{
    private enum Step { Done, Wait, Ignore }

    /// <summary>True once anything was written, so the caller can tell the screens once.</summary>
    public bool Wrote { get; set; }

    /// <summary>Set when a chat or message was written or removed (the chat store's own event does not see those writes).</summary>
    public bool WroteChats { get; set; }

    public async Task<ApplyResult> ApplyAsync(string type, string key, JsonObject fields, Func<string, SongAudio, Task<FileInfo?>> fetchAudio, CancellationToken ct)
    {
        Step outcome;
        if (type == RecordTypes.Song)
        {
            outcome = await ApplySongAsync(key, fields, fetchAudio, ct).ConfigureAwait(false);
        }
        else if (type == RecordTypes.Pref)
        {
            outcome = ApplyPref(key, fields);
        }
        else
        {
            outcome = await library.SyncWriteAsync(a => type switch
            {
                RecordTypes.Playlist => ApplyPlaylist(a, key, fields),
                RecordTypes.PlaylistItem => ApplyPlaylistItem(a, key, fields),
                RecordTypes.Label => ApplyLabel(a, key, fields),
                RecordTypes.SongLabel => ApplySongLabel(a, key, fields),
                RecordTypes.ChatSession => ApplyChatSession(a, key, fields),
                RecordTypes.ChatMessage => ApplyChatMessage(a, key, fields),
                _ => Step.Ignore,
            }, raiseChanged: false, ct).ConfigureAwait(false);
        }
        switch (outcome)
        {
            case Step.Done:
                Wrote = true;
                if (type is RecordTypes.ChatSession or RecordTypes.ChatMessage) WroteChats = true;
                var row = await library.SyncReadAsync(a => mapper.ReadOne(a, new RecordId(type, key)), ct).ConfigureAwait(false);
                return new ApplyResult.Applied(row?.Fingerprint ?? "");
            case Step.Wait:
                return new ApplyResult.Pending();
            default:
                return new ApplyResult.Ignored();
        }
    }

    public async Task ApplyDeleteAsync(string type, string key, CancellationToken ct)
    {
        switch (type)
        {
            case RecordTypes.Song:
                if (await library.SyncReadAsync(a => a.Db.SongByVideoId(key), ct).ConfigureAwait(false) is { } song)
                {
                    await library.DeleteSongAsync(song.Id, deleteFile: true, ct).ConfigureAwait(false); // the row, its entries and its file
                    await library.SyncWriteAsync(a => { a.Db.DeleteBlob(key); return true; }, raiseChanged: false, ct).ConfigureAwait(false);
                }
                break;
            case RecordTypes.Playlist:
                if (await library.SyncReadAsync(a => RecordMapper.PlaylistByKey(a, key), ct).ConfigureAwait(false) is { } playlist)
                    await library.DeletePlaylistAsync(playlist.Id, ct).ConfigureAwait(false);
                break;
            case RecordTypes.Pref:
                // Preferences are never deleted: another device's default is not an instruction to reset this one.
                break;
            default:
                await library.SyncWriteAsync(a =>
                {
                    var db = a.Db;
                    var parts = RecordKeys.Split(key);
                    switch (type)
                    {
                        case RecordTypes.PlaylistItem:
                            if (RecordMapper.PlaylistByKey(a, parts[0]) is { } p && parts.Length > 1 && db.SongByVideoId(parts[1]) is { } s) db.RemoveSongFromPlaylist(p.Id, s.Id);
                            break;
                        case RecordTypes.Label:
                            if (db.LabelByName(key) is { } label) db.DeleteLabel(label.Id);
                            break;
                        case RecordTypes.SongLabel:
                            if (db.LabelByName(parts[0]) is { } l && parts.Length > 1 && db.SongByVideoId(parts[1]) is { } song2) db.RemoveSongLabel(song2.Id, l.Id);
                            break;
                        case RecordTypes.ChatSession:
                            db.DeleteChatSessionBySyncId(key);
                            break;
                        case RecordTypes.ChatMessage:
                            db.DeleteChatMessageBySyncId(key);
                            break;
                    }
                    return true;
                }, raiseChanged: false, ct).ConfigureAwait(false);
                Wrote = true;
                if (type is RecordTypes.ChatSession or RecordTypes.ChatMessage) WroteChats = true;
                break;
        }
    }

    // ---- songs ------------------------------------------------------------------------------------------

    private async Task<Step> ApplySongAsync(string videoId, JsonObject f, Func<string, SongAudio, Task<FileInfo?>> fetchAudio, CancellationToken ct)
    {
        if (f.GetString("title") is not { } title) return Step.Ignore;
        var artist = f.GetString("artist") ?? "";
        SongAudio? audio;
        try { audio = SongAudio.Of(f); }
        catch (FormatException) { return Step.Ignore; }
        if (audio == null || BlobNames.Parse($"{videoId}.{audio.Ext}") == null) return Step.Ignore;
        var durationMs = f.GetLong("durationMs") ?? 0L;
        var thumbnailUrl = f.GetString("thumbnailUrl");

        var existing = await library.SyncReadAsync(a => a.Db.SongByVideoId(videoId), ct).ConfigureAwait(false);
        var existingFile = existing != null ? RecordMapper.SongFile(existing) : null;
        // Keep audio this device already has; otherwise take a matching file from the music folder, or download it.
        var file = existingFile
            ?? await AdoptFromDiskAsync(videoId, audio, ct).ConfigureAwait(false)
            ?? await fetchAudio(videoId, audio).ConfigureAwait(false);
        if (file == null) return Step.Wait;
        var uri = LegacyFileUri.FromPath(file.FullName);

        return await library.SyncWriteAsync(a =>
        {
            var current = a.Db.SongByVideoId(videoId);
            if (current == null)
            {
                a.Db.InsertSong(title, artist, videoId, uri, durationMs, f.GetLong("addedAt") ?? now(), thumbnailUrl, audio.Ext);
                a.SongAdded(videoId);
            }
            else
            {
                // A duration of 0 means "not known yet" on the other device; never replace a known one with it.
                a.Db.UpdateSongMetadata(current.Id, title, artist, durationMs > 0 ? durationMs : current.DurationMs, thumbnailUrl);
                if (RecordMapper.SongFile(current) == null) a.Db.UpdateSongFile(current.Id, uri, audio.Ext);
            }
            return Step.Done;
        }, raiseChanged: false, ct).ConfigureAwait(false);
    }

    private async Task<FileInfo?> AdoptFromDiskAsync(string videoId, SongAudio audio, CancellationToken ct)
    {
        var file = new FileInfo(Path.Combine(musicDirectory, $"{videoId}.{audio.Ext}"));
        if (!file.Exists) return null;
        var sha = await index.Sha256Async(videoId, audio.Ext, file, ct).ConfigureAwait(false);
        return string.Equals(sha, audio.Sha256, StringComparison.OrdinalIgnoreCase) ? file : null;
    }

    // ---- everything else (the library lock is held) ---------------------------------------------------------

    private Step ApplyPlaylist(LibrarySyncAccess a, string key, JsonObject f)
    {
        if (f.GetString("name") is not { } name) return Step.Ignore;
        if (key == RecordKeys.LikedPlaylist)
        {
            a.EnsureLikedPlaylist(DateTimeOffset.FromUnixTimeMilliseconds(now())); // created the way the app creates it
            return Step.Done;
        }
        var existing = a.Db.PlaylistBySyncId(key);
        if (existing != null)
        {
            if (existing.Name != name) a.Db.RenamePlaylist(existing.Id, name);
        }
        else if (FindAdoptablePlaylist(a, name) is { } adoptable)
        {
            Adopt(a, adoptable, key);
        }
        else
        {
            a.Db.InsertPlaylist(name, f.GetLong("createdAt") ?? now(), key);
        }
        return Step.Done;
    }

    /// <summary>
    /// Two devices that each made a playlist with the same name before ever syncing end up with one.
    /// Only a local playlist that has never been pushed qualifies: its state is still new and dirty.
    /// </summary>
    private static PlaylistRow? FindAdoptablePlaylist(LibrarySyncAccess a, string name)
    {
        var likedId = a.LikedPlaylistId();
        return a.Db.AllPlaylists()
            .Where(p => p.Id != likedId && p.SyncId != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            .Where(p => a.Db.State(RecordTypes.Playlist, p.SyncId!) is { Dirty: true, Deleted: false })
            .OrderBy(p => p.CreatedAt)
            .FirstOrDefault();
    }

    private static void Adopt(LibrarySyncAccess a, PlaylistRow playlist, string newKey)
    {
        var oldKey = playlist.SyncId!;
        a.Db.SetPlaylistSyncId(playlist.Id, newKey);
        // The old identity was never known to the hub: forget it and its entries; they are re-detected under the new key.
        a.Db.DeleteState(RecordTypes.Playlist, oldKey);
        a.Db.DeleteStatesWithKeyPrefix(RecordTypes.PlaylistItem, RecordKeys.Join(oldKey, ""));
    }

    private Step ApplyPlaylistItem(LibrarySyncAccess a, string key, JsonObject f)
    {
        var parts = RecordKeys.Split(key);
        if (parts.Length != 2) return Step.Ignore;
        if (RecordMapper.PlaylistByKey(a, parts[0]) is not { } playlist) return Step.Wait;
        if (a.Db.SongByVideoId(parts[1]) is not { } song) return Step.Wait;
        a.Db.UpsertPlaylistItem(new PlaylistItemRow(playlist.Id, song.Id, f.GetInt("position") ?? 0, f.GetLong("addedAt") ?? now()));
        return Step.Done;
    }

    private Step ApplyLabel(LibrarySyncAccess a, string key, JsonObject f)
    {
        if (f.GetString("name") is not { } name) return Step.Ignore;
        if (a.Db.LabelByName(key) == null) a.Db.InsertLabel(name, f.GetLong("createdAt") ?? now());
        return Step.Done;
    }

    private Step ApplySongLabel(LibrarySyncAccess a, string key, JsonObject f)
    {
        var parts = RecordKeys.Split(key);
        if (parts.Length != 2) return Step.Ignore;
        if (a.Db.LabelByName(parts[0]) is not { } label) return Step.Wait;
        if (a.Db.SongByVideoId(parts[1]) is not { } song) return Step.Wait;
        a.Db.AddSongLabel(song.Id, label.Id, f.GetLong("addedAt") ?? now());
        return Step.Done;
    }

    private Step ApplyChatSession(LibrarySyncAccess a, string key, JsonObject f)
    {
        if (f.GetString("title") is not { } title) return Step.Ignore;
        if (a.Db.ChatSessionBySyncId(key) is { } existing)
        {
            a.Db.UpdateChatSessionTitle(existing.Id, title, f.GetLong("updatedAt") ?? existing.UpdatedAt);
        }
        else
        {
            var created = f.GetLong("createdAt") ?? now();
            a.Db.InsertChatSession(title, created, f.GetLong("updatedAt") ?? created, key);
        }
        return Step.Done;
    }

    private Step ApplyChatMessage(LibrarySyncAccess a, string key, JsonObject f)
    {
        if (f.GetString("sessionKey") is not { } sessionKey || f.GetString("role") is not { } role || f.GetString("content") is not { } content) return Step.Ignore;
        if (a.Db.ChatSessionBySyncId(sessionKey) is not { } session) return Step.Wait;
        // Messages never change once written, so an existing one needs no update.
        if (a.Db.ChatMessageBySyncId(key) == null)
            a.Db.InsertChatMessage(session.Id, role, content, f.GetString("toolCallsJson"), f.GetString("toolCallId"), f.GetString("toolName"), f.GetLong("createdAt") ?? now(), key);
        return Step.Done;
    }

    private Step ApplyPref(string key, JsonObject f)
    {
        if (!SyncedPreferenceKeys.All.Contains(key)) return Step.Ignore;
        if (f.GetString("value") is not { } value) return Step.Ignore;
        preferences.Apply(key, value);
        return Step.Done;
    }
}
