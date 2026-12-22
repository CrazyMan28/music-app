using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MusicApp.Core.Library;
using MusicApp.Core.Online;

namespace MusicApp.Core.Ai;

/// <summary>
/// Runs the library chat's tools (LibraryChatToolExecutor.kt) and answers each with a compact JSON object the
/// model reads: <c>{"ok":true,...}</c> or <c>{"ok":false,"error":"..."}</c>. Deletes are never done here: they
/// come back as <c>needs_user_confirm</c> for the app to ask. <c>download_song</c> only trusts a video id that
/// an earlier <c>search_online</c> returned, so a hallucinated id never starts a download that cannot work.
/// </summary>
public sealed class LibraryChatToolExecutor(ILibraryStore library, ILabelStore labels, IMusicSearch search, IDownloadService downloads)
{
    private const int MaxRememberedCandidates = 50;

    private readonly Lock _searchGate = new();
    // video_id -> the real search_online result it came from, oldest first.
    private readonly Dictionary<string, SearchResult> _recentResults = new();
    private readonly LinkedList<string> _recentOrder = new();

    public async Task<string> ExecuteAsync(string name, string argumentsJson, CancellationToken ct = default)
    {
        if (LenientJson.ParseObject(argumentsJson) is not { } args) return Error("Invalid tool arguments JSON.");
        try
        {
            return name switch
            {
                "list_library" => await ListLibrary(Int(args, "limit") ?? 40, ct).ConfigureAwait(false),
                "search_library" => await SearchLibrary(args.String("query") ?? "", Int(args, "limit") ?? 30, ct).ConfigureAwait(false),
                "list_playlists" => await ListPlaylists(null, ct).ConfigureAwait(false),
                "search_playlists" => await SearchPlaylists(args.String("query") ?? "", ct).ConfigureAwait(false),
                "playlist_songs" => Long(args, "playlist_id") is { } p ? await PlaylistSongs(p, ct).ConfigureAwait(false) : Missing("playlist_id"),
                "create_playlist" => await CreatePlaylist(args.String("name") ?? "", ct).ConfigureAwait(false),
                "rename_playlist" => Long(args, "playlist_id") is { } rp ? await RenamePlaylist(rp, args.String("name") ?? "", ct).ConfigureAwait(false) : Missing("playlist_id"),
                "delete_playlist" => Long(args, "playlist_id") is { } dp ? await DeletePlaylist(dp, ct).ConfigureAwait(false) : Missing("playlist_id"),
                "add_to_playlist" => Long(args, "playlist_id") is not { } ap ? Missing("playlist_id")
                    : Long(args, "song_id") is not { } asg ? Missing("song_id")
                    : await AddToPlaylist(ap, asg, ct).ConfigureAwait(false),
                "remove_from_playlist" => Long(args, "playlist_id") is not { } mp ? Missing("playlist_id")
                    : Long(args, "song_id") is not { } ms ? Missing("song_id")
                    : await RemoveFromPlaylist(mp, ms, ct).ConfigureAwait(false),
                "delete_song" => Long(args, "song_id") is { } ds ? await DeleteSong(ds, ct).ConfigureAwait(false) : Missing("song_id"),
                "toggle_liked" => Long(args, "song_id") is { } ts ? await ToggleLiked(ts, ct).ConfigureAwait(false) : Missing("song_id"),
                "list_labels" => await ListLabels(ct).ConfigureAwait(false),
                "label_song" => Long(args, "song_id") is { } ls ? await LabelSong(ls, args.String("label") ?? "", ct).ConfigureAwait(false) : Missing("song_id"),
                "unlabel_song" => Long(args, "song_id") is { } us ? await UnlabelSong(us, args.String("label") ?? "", ct).ConfigureAwait(false) : Missing("song_id"),
                "songs_with_label" => await SongsWithLabel(args.String("label") ?? "", ct).ConfigureAwait(false),
                "organize_by_artist" => await OrganizeByArtist(args.String("artist_query"), Bool(args, "dry_run") == true, ct).ConfigureAwait(false),
                "search_online" => await SearchOnline(args.String("query") ?? "", Int(args, "max_results") ?? 5, ct).ConfigureAwait(false),
                "download_song" => DownloadSong(args),
                _ => Error($"Unknown tool: {name}"),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Error(string.IsNullOrEmpty(e.Message) ? "Tool failed." : e.Message);
        }
    }

    private async Task<string> ListLibrary(int limit, CancellationToken ct)
    {
        var songs = (await library.GetSongsAsync(ct).ConfigureAwait(false)).Take(Math.Clamp(limit, 1, 100));
        return Ok("songs", songs.Select(SongJson));
    }

    private async Task<string> SearchLibrary(string query, int limit, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return Error("query is required");
        var songs = (await library.GetSongsAsync(ct).ConfigureAwait(false))
            .Where(s => s.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || s.Artist.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Clamp(limit, 1, 100));
        return Ok("songs", songs.Select(SongJson));
    }

    private async Task<string> ListPlaylists(string? query, CancellationToken ct)
    {
        var playlists = (await library.GetPlaylistsAsync(ct).ConfigureAwait(false))
            .Where(p => query is null || p.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        return Ok("playlists", playlists.Select(p => new JsonObject
        {
            ["id"] = p.Id,
            ["name"] = p.Name,
            ["song_count"] = p.SongCount,
            ["is_liked"] = p.IsLiked,
        }));
    }

    private Task<string> SearchPlaylists(string query, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(query) ? Task.FromResult(Error("query is required")) : ListPlaylists(query, ct);

    private async Task<Playlist?> FindPlaylist(long id, CancellationToken ct) =>
        (await library.GetPlaylistsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == id);

    private async Task<Song?> FindSong(long id, CancellationToken ct) =>
        (await library.GetSongsAsync(ct).ConfigureAwait(false)).FirstOrDefault(s => s.Id == id);

    private async Task<string> PlaylistSongs(long playlistId, CancellationToken ct)
    {
        if (await FindPlaylist(playlistId, ct).ConfigureAwait(false) is not { } playlist) return Error($"Playlist {playlistId} not found.");
        var songs = await library.GetPlaylistSongsAsync(playlistId, ct).ConfigureAwait(false);
        return Json(new JsonObject
        {
            ["ok"] = true,
            ["playlist"] = new JsonObject { ["id"] = playlist.Id, ["name"] = playlist.Name },
            ["songs"] = new JsonArray(songs.Select(s => (JsonNode)SongJson(s)).ToArray()),
        });
    }

    private async Task<string> CreatePlaylist(string name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name)) return Error("name is required");
        var playlist = await library.CreatePlaylistAsync(name.Trim(), ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = true, ["playlist_id"] = playlist.Id, ["name"] = name.Trim() });
    }

    private async Task<string> RenamePlaylist(long id, string name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name)) return Error("name is required");
        if (await FindPlaylist(id, ct).ConfigureAwait(false) is not { } playlist) return Error($"Playlist {id} not found.");
        await library.RenamePlaylistAsync(id, name.Trim(), ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = true, ["playlist_id"] = id, ["old_name"] = playlist.Name, ["name"] = name.Trim() });
    }

    private async Task<string> DeletePlaylist(long id, CancellationToken ct)
    {
        if (await FindPlaylist(id, ct).ConfigureAwait(false) is not { } playlist) return Error($"Playlist {id} not found.");
        if (playlist.IsLiked) return Error("Cannot delete the Liked Songs playlist.");
        // Never delete from a tool call alone: the chat UI must collect an explicit tap.
        return Json(new JsonObject
        {
            ["ok"] = false,
            ["needs_user_confirm"] = true,
            ["action"] = "delete_playlist",
            ["target_id"] = id,
            ["label"] = playlist.Name,
            ["message"] = $"Waiting for you to tap Confirm in the app to delete playlist \"{playlist.Name}\".",
        });
    }

    private async Task<string> AddToPlaylist(long playlistId, long songId, CancellationToken ct)
    {
        if (await FindSong(songId, ct).ConfigureAwait(false) is not { } song) return Error($"Song {songId} not found.");
        if (await FindPlaylist(playlistId, ct).ConfigureAwait(false) is null) return Error($"Playlist {playlistId} not found.");
        await library.AddToPlaylistAsync(playlistId, songId, ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = true, ["song_id"] = songId, ["title"] = song.Title, ["playlist_id"] = playlistId });
    }

    private async Task<string> RemoveFromPlaylist(long playlistId, long songId, CancellationToken ct)
    {
        await library.RemoveFromPlaylistAsync(playlistId, songId, ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = true, ["removed_song_id"] = songId, ["playlist_id"] = playlistId });
    }

    private async Task<string> DeleteSong(long songId, CancellationToken ct)
    {
        if (await FindSong(songId, ct).ConfigureAwait(false) is not { } song) return Error($"Song {songId} not found.");
        return Json(new JsonObject
        {
            ["ok"] = false,
            ["needs_user_confirm"] = true,
            ["action"] = "delete_song",
            ["target_id"] = songId,
            ["label"] = $"{song.Title} · {song.Artist}",
            ["message"] = $"Waiting for you to tap Confirm in the app to delete \"{song.Title}\" by {song.Artist}.",
        });
    }

    private async Task<string> ToggleLiked(long songId, CancellationToken ct)
    {
        if (await FindSong(songId, ct).ConfigureAwait(false) is null) return Error($"Song {songId} not found.");
        var liked = await library.ToggleLikeAsync(songId, ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = true, ["song_id"] = songId, ["liked"] = liked });
    }

    private async Task<string> ListLabels(CancellationToken ct)
    {
        var all = await labels.GetLabelsAsync(ct).ConfigureAwait(false);
        return Ok("labels", all.Select(l => new JsonObject { ["id"] = l.Id, ["name"] = l.Name }));
    }

    private async Task<string> LabelSong(long songId, string label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(label)) return Error("label is required");
        var created = await labels.AddLabelToSongAsync(songId, label, ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = true, ["song_id"] = songId, ["label"] = created.Name, ["label_id"] = created.Id });
    }

    private async Task<string> UnlabelSong(long songId, string label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(label)) return Error("label is required");
        var removed = await labels.RemoveLabelFromSongAsync(songId, label, ct).ConfigureAwait(false);
        return Json(new JsonObject { ["ok"] = removed, ["song_id"] = songId, ["label"] = label.Trim() });
    }

    private async Task<string> SongsWithLabel(string label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(label)) return Error("label is required");
        var ids = await labels.SongIdsWithLabelAsync(label, ct).ConfigureAwait(false);
        var songs = (await library.GetSongsAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.Id);
        return Ok("songs", ids.Where(songs.ContainsKey).Select(id => SongJson(songs[id])));
    }

    private async Task<string> OrganizeByArtist(string? artistQuery, bool dryRun, CancellationToken ct)
    {
        var all = await library.GetSongsAsync(ct).ConfigureAwait(false);
        var byArtist = all
            .Where(s => string.IsNullOrEmpty(artistQuery) || s.Artist.Contains(artistQuery, StringComparison.OrdinalIgnoreCase))
            .GroupBy(s => string.IsNullOrWhiteSpace(s.Artist) ? "Unknown Artist" : s.Artist)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (dryRun)
        {
            return Json(new JsonObject
            {
                ["ok"] = true,
                ["dry_run"] = true,
                ["plan"] = new JsonArray(byArtist.Select(g => (JsonNode)new JsonObject { ["artist"] = g.Key, ["song_count"] = g.Count() }).ToArray()),
            });
        }
        var created = new List<JsonObject>();
        foreach (var group in byArtist)
        {
            // findOrCreatePlaylist: the oldest playlist with exactly this name, else a new one.
            var existing = (await library.GetPlaylistsAsync(ct).ConfigureAwait(false))
                .Where(p => p.Name == group.Key).OrderBy(p => p.CreatedAt).FirstOrDefault();
            var playlistId = existing?.Id ?? (await library.CreatePlaylistAsync(group.Key, ct).ConfigureAwait(false)).Id;
            foreach (var song in group) await library.AddToPlaylistAsync(playlistId, song.Id, ct).ConfigureAwait(false);
            created.Add(new JsonObject { ["artist"] = group.Key, ["playlist_id"] = playlistId, ["song_count"] = group.Count() });
        }
        return Ok("organized", created);
    }

    private async Task<string> SearchOnline(string query, int maxResults, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return Error("query is required");
        IReadOnlyList<SearchResult> results;
        try
        {
            results = await search.SearchAsync(query, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Error($"Search failed: {e.Message}");
        }
        var top = results.Take(Math.Clamp(maxResults, 1, 10)).ToList();
        Remember(top);
        return Ok("candidates", top.Select(c =>
        {
            var obj = new JsonObject { ["video_id"] = c.VideoId, ["title"] = c.Title, ["channel"] = c.Artist };
            if (c.Duration is { } d) obj["duration_sec"] = (long)d.TotalSeconds;
            if (c.ThumbnailUrl is { } t) obj["thumbnail_url"] = t;
            return obj;
        }));
    }

    private void Remember(IEnumerable<SearchResult> candidates)
    {
        lock (_searchGate)
        {
            foreach (var c in candidates)
            {
                if (_recentResults.Remove(c.VideoId)) _recentOrder.Remove(c.VideoId);
                _recentResults[c.VideoId] = c;
                _recentOrder.AddLast(c.VideoId);
            }
            while (_recentOrder.Count > MaxRememberedCandidates)
            {
                _recentResults.Remove(_recentOrder.First!.Value);
                _recentOrder.RemoveFirst();
            }
        }
    }

    private string DownloadSong(JsonObject args)
    {
        if (args.String("video_id") is not { } videoId) return Missing("video_id");
        SearchResult? candidate;
        lock (_searchGate) candidate = _recentResults.GetValueOrDefault(videoId);
        if (candidate is null)
        {
            return Error($"video_id \"{videoId}\" wasn't returned by search_online in this conversation. " +
                "Call search_online first and pass one of its exact video_id values.");
        }
        var artist = args.String("artist") is { Length: > 0 } a && !string.IsNullOrWhiteSpace(a) ? a : candidate.Artist;
        var playlistId = Long(args, "playlist_id");
        // Queued, not awaited: the download outlives this chat turn; its progress shows on the Downloads list.
        Observe(downloads.DownloadAsync(candidate with { Artist = artist }, playlistId, CancellationToken.None));
        var obj = new JsonObject
        {
            ["ok"] = true,
            ["queued"] = true,
            ["video_id"] = candidate.VideoId,
            ["title"] = candidate.Title,
            ["artist"] = artist,
        };
        if (playlistId is { } p) obj["playlist_id"] = p;
        return Json(obj);
    }

    /// <summary>A failed queued download is reported by the download service; never let it go unobserved.</summary>
    private static async void Observe(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Shown in the download list by IDownloadService; nothing to add here.
        }
    }

    // ---- JSON helpers ------------------------------------------------------------------------

    private static JsonObject SongJson(Song s) => new()
    {
        ["id"] = s.Id,
        ["title"] = s.Title,
        ["artist"] = s.Artist,
        ["duration_ms"] = s.DurationMs,
    };

    private static string Ok(string key, IEnumerable<JsonObject> values)
    {
        var array = new JsonArray(values.Select(v => (JsonNode)v).ToArray());
        return Json(new JsonObject { ["ok"] = true, [key] = array, ["count"] = array.Count });
    }

    internal static string Error(string message) => Json(new JsonObject { ["ok"] = false, ["error"] = message });

    private static string Missing(string field) => Error($"{field} is required");

    private static string Json(JsonObject obj) => obj.ToJsonString(OpenAiCompatibleProvider.Json);

    private static long? Long(JsonObject args, string key) =>
        args.String(key) is { } s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static int? Int(JsonObject args, string key) =>
        args.String(key) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static bool? Bool(JsonObject args, string key) => args.String(key) switch
    {
        "true" => true,
        "false" => false,
        _ => null,
    };
}
