using System.Text.Json.Nodes;
using MusicApp.Core.Library;

namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// One local row as a sync record. <see cref="Fields"/> is what goes on the wire (a song's <c>audio</c>
/// lacks only its hash); <see cref="NaturalTs"/> is the row's own creation time, the stamp of a row
/// that was never synced.
/// </summary>
internal sealed class LocalRow(JsonObject fields, long naturalTs)
{
    public JsonObject Fields { get; } = fields;
    public long NaturalTs { get; } = naturalTs;
    public string Fingerprint { get; } = SyncJson.Fingerprint(fields);
}

/// <summary>The synced local state; <see cref="Skipped"/> exist but cannot be described now (a song without its file).</summary>
internal sealed record Snapshot(Dictionary<RecordId, LocalRow> Rows, HashSet<RecordId> Skipped);

/// <summary>
/// Translates between the library's tables and sync records (RecordMapper.kt). <see cref="Snapshot"/>
/// and <see cref="ReadOne"/> share the row builders, so a record just applied never looks like a local
/// edit. The field order is the Kotlin engine's, because the fingerprints stored in <c>sync_state</c>
/// hash the printed fields.
/// </summary>
internal sealed class RecordMapper(ISyncedPreferences preferences, Func<long> now)
{
    public Snapshot Snapshot(LibrarySyncAccess access)
    {
        var db = access.Db;
        var rows = new Dictionary<RecordId, LocalRow>();
        var skipped = new HashSet<RecordId>();

        var songKeyById = new Dictionary<long, string>();
        foreach (var song in db.AllSongs())
        {
            if (!IsSyncable(song)) continue;
            songKeyById[song.Id] = song.VideoId;
            var id = new RecordId(RecordTypes.Song, song.VideoId);
            if (SongFile(song) is { } file) rows[id] = SongRow(song, file);
            else skipped.Add(id);
        }

        var likedId = access.LikedPlaylistId();
        var playlistKeyById = new Dictionary<long, string>();
        foreach (var playlist in db.AllPlaylists())
        {
            var isLiked = playlist.Id == likedId;
            var key = isLiked ? RecordKeys.LikedPlaylist : playlist.SyncId;
            if (key == null) continue;
            playlistKeyById[playlist.Id] = key;
            rows[new RecordId(RecordTypes.Playlist, key)] = PlaylistRow(playlist, isLiked);
        }

        foreach (var item in db.AllPlaylistItems())
        {
            if (!playlistKeyById.TryGetValue(item.PlaylistId, out var playlistKey) || !songKeyById.TryGetValue(item.SongId, out var songKey)) continue;
            rows[new RecordId(RecordTypes.PlaylistItem, RecordKeys.Join(playlistKey, songKey))] = ItemRow(item);
        }

        var labelKeyById = new Dictionary<long, string>();
        foreach (var label in db.AllLabels())
        {
            var key = LabelKey(label.Name);
            var id = new RecordId(RecordTypes.Label, key);
            if (rows.ContainsKey(id)) continue; // "Gym" and "gym" are one label as far as sync is concerned
            labelKeyById[label.Id] = key;
            rows[id] = LabelRow(label);
        }
        foreach (var r in db.AllSongLabels())
        {
            if (!labelKeyById.TryGetValue(r.LabelId, out var labelKey) || !songKeyById.TryGetValue(r.SongId, out var songKey)) continue;
            rows[new RecordId(RecordTypes.SongLabel, RecordKeys.Join(labelKey, songKey))] = SongLabelRow(r);
        }

        var sessionKeyById = new Dictionary<long, string>();
        foreach (var session in db.AllChatSessions())
        {
            if (session.SyncId is not { } key) continue;
            sessionKeyById[session.Id] = key;
            rows[new RecordId(RecordTypes.ChatSession, key)] = SessionRow(session);
        }
        foreach (var message in db.AllChatMessages())
        {
            if (message.SyncId is not { } key || !sessionKeyById.TryGetValue(message.SessionId, out var sessionKey)) continue;
            rows[new RecordId(RecordTypes.ChatMessage, key)] = MessageRow(message, sessionKey);
        }

        foreach (var (key, value) in ReadPreferences()) rows[new RecordId(RecordTypes.Pref, key)] = PrefRow(key, value);
        return new Snapshot(rows, skipped);
    }

    /// <summary>The current local form of one record, or null when there is no such row (or no audio file for a song).</summary>
    public LocalRow? ReadOne(LibrarySyncAccess access, RecordId id)
    {
        var db = access.Db;
        switch (id.Type)
        {
            case RecordTypes.Song:
                return db.SongByVideoId(id.Key) is { } songRow && SongFile(songRow) is { } file ? SongRow(songRow, file) : null;
            case RecordTypes.Playlist:
                return PlaylistByKey(access, id.Key) is { } p ? PlaylistRow(p, id.Key == RecordKeys.LikedPlaylist) : null;
            case RecordTypes.PlaylistItem:
            {
                var parts = RecordKeys.Split(id.Key);
                var playlist = parts.Length > 0 ? PlaylistByKey(access, parts[0]) : null;
                var song = parts.Length > 1 ? db.SongByVideoId(parts[1]) : null;
                return playlist != null && song != null && db.PlaylistItem(playlist.Id, song.Id) is { } item ? ItemRow(item) : null;
            }
            case RecordTypes.Label:
                return db.LabelByName(id.Key) is { } labelRow ? LabelRow(labelRow) : null;
            case RecordTypes.SongLabel:
            {
                var parts = RecordKeys.Split(id.Key);
                var label = parts.Length > 0 ? db.LabelByName(parts[0]) : null;
                var song = parts.Length > 1 ? db.SongByVideoId(parts[1]) : null;
                return label != null && song != null && db.SongLabel(song.Id, label.Id) is { } r ? SongLabelRow(r) : null;
            }
            case RecordTypes.ChatSession:
                return db.ChatSessionBySyncId(id.Key) is { } s ? SessionRow(s) : null;
            case RecordTypes.ChatMessage:
                return db.ChatMessageBySyncId(id.Key) is { } m && db.ChatSessionById(m.SessionId)?.SyncId is { } sessionKey ? MessageRow(m, sessionKey) : null;
            case RecordTypes.Pref:
                return ReadPreferences().TryGetValue(id.Key, out var value) ? PrefRow(id.Key, value) : null;
            default:
                return null;
        }
    }

    /// <summary>The local playlist for a record key: "Liked Songs" for the fixed key, otherwise by sync id.</summary>
    public static PlaylistRow? PlaylistByKey(LibrarySyncAccess access, string key) =>
        key == RecordKeys.LikedPlaylist
            ? access.LikedPlaylistId() is { } id ? access.Db.PlaylistById(id) : null
            : access.Db.PlaylistBySyncId(key);

    /// <summary>The song's audio file when it exists.</summary>
    public static FileInfo? SongFile(SongRow song)
    {
        try
        {
            var info = new FileInfo(LegacyFileUri.ToPath(song.LocalUri));
            return info.Exists ? info : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>Only songs whose id and format make a valid file name can sync; anything else stays local.</summary>
    public static bool IsSyncable(SongRow song) => BlobNames.Parse($"{song.VideoId}.{song.SourceFormat}") != null;

    public static string LabelKey(string name) => name.Trim().ToLowerInvariant();

    /// <summary>Records that depend on others are applied after what they depend on.</summary>
    public static int DependencyRank(string type) => type switch
    {
        RecordTypes.Song or RecordTypes.Pref => 0,
        RecordTypes.Playlist or RecordTypes.Label or RecordTypes.ChatSession => 1,
        _ => 2,
    };

    private IReadOnlyDictionary<string, string> ReadPreferences() =>
        preferences.Read().Where(p => SyncedPreferenceKeys.All.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);

    // ---- row builders: the single definition of what is synced for each kind of record --------------

    private static LocalRow SongRow(SongRow song, FileInfo file)
    {
        var fields = new JsonObject { ["title"] = song.Title, ["artist"] = song.Artist };
        if (song.ThumbnailUrl != null) fields["thumbnailUrl"] = song.ThumbnailUrl;
        fields["durationMs"] = song.DurationMs;
        fields["addedAt"] = song.AddedAt;
        fields["audio"] = new JsonObject { ["ext"] = song.SourceFormat, ["bytes"] = file.Length };
        return new LocalRow(fields, song.AddedAt);
    }

    private static LocalRow PlaylistRow(PlaylistRow playlist, bool isLiked) =>
        // The liked playlist keeps one name everywhere, whatever it is called locally.
        new(new JsonObject { ["name"] = isLiked ? Playlist.LikedName : playlist.Name, ["createdAt"] = playlist.CreatedAt }, playlist.CreatedAt);

    /// <summary>A default stamps as 0 and loses to any real choice; a choice stamps as "now" the first time it is seen.</summary>
    private LocalRow PrefRow(string key, string value) =>
        new(new JsonObject { ["value"] = value }, SyncedPreferenceKeys.IsDefault(key, value) ? 0L : now());

    private static LocalRow ItemRow(PlaylistItemRow item) => new(new JsonObject { ["position"] = item.Position, ["addedAt"] = item.AddedAt }, item.AddedAt);

    private static LocalRow LabelRow(LabelRow label) => new(new JsonObject { ["name"] = label.Name, ["createdAt"] = label.CreatedAt }, label.CreatedAt);

    private static LocalRow SongLabelRow(SongLabelRow r) => new(new JsonObject { ["addedAt"] = r.AddedAt }, r.AddedAt);

    private static LocalRow SessionRow(ChatSessionRow s) =>
        new(new JsonObject { ["title"] = s.Title, ["createdAt"] = s.CreatedAt, ["updatedAt"] = s.UpdatedAt }, s.CreatedAt);

    private static LocalRow MessageRow(ChatMessageRow m, string sessionKey)
    {
        var fields = new JsonObject { ["sessionKey"] = sessionKey, ["role"] = m.Role, ["content"] = m.Content };
        if (m.ToolCallsJson != null) fields["toolCallsJson"] = m.ToolCallsJson;
        if (m.ToolCallId != null) fields["toolCallId"] = m.ToolCallId;
        if (m.ToolName != null) fields["toolName"] = m.ToolName;
        fields["createdAt"] = m.CreatedAt;
        return new LocalRow(fields, m.CreatedAt);
    }
}
