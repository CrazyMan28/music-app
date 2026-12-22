using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Library;

/// <summary>
/// Puts back songs whose audio file is in the music folder but which the database no longer has.
/// Files are named <c>&lt;videoId&gt;.&lt;ext&gt;</c> (DesktopDownloadRepository; LocalLibraryImporter uses
/// <c>local-&lt;hash&gt;.&lt;ext&gt;</c>), the rule BlobNames enforces. Details come from the newest backup or
/// <c>music-app.db.bak-v*</c> that knows the song, else the file's tags, else the id itself.
/// <para>
/// How much comes back depends on the library. When it is empty (first start after an upgrade that
/// lost it, a new or replaced database file) every playable file is restored, with whole playlists
/// from the backups: that is what recovery is for. When it has songs, it is in normal use, so a file
/// only comes back if a backup knows its id, and only into playlists that still exist (and Liked
/// Songs): a playlist missing now was deleted by the user after that backup.
/// </para>
/// </summary>
internal static partial class LibraryRecovery
{
    /// <summary>LocalAudioFiles.EXTENSIONS of the old app (which includes every format a download produces).</summary>
    private static readonly HashSet<string> AudioExtensions =
        ["mp3", "m4a", "aac", "flac", "ogg", "oga", "opus", "wav", "wma", "aiff", "aif", "alac", "ape", "mka", "webm"];

    [GeneratedRegex("^[A-Za-z0-9_-]{6,32}$")]
    private static partial Regex VideoId();

    [GeneratedRegex("^[a-z0-9]{2,5}$")]
    private static partial Regex Extension();

    private sealed record Membership(string Playlist, long PlaylistCreatedAt, long Position, long AddedAt);

    private sealed record Known(string Title, string Artist, long DurationMs, long AddedAt, string? ThumbnailUrl, List<Membership> Playlists);

    public static async Task<int> RecoverAsync(SqliteLibraryStore store, AppPaths paths, IAudioTagReader tags, CancellationToken ct)
    {
        if (!Directory.Exists(paths.MusicDirectory)) return 0;
        var songs = await store.GetSongsAsync(ct).ConfigureAwait(false);
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var knownIds = songs.Select(s => s.SourceVideoId).ToHashSet(StringComparer.Ordinal);
        var knownPaths = songs.Select(s => SafeFullPath(s.LocalPath)).ToHashSet(pathComparer);

        var orphans = new SortedDictionary<string, string>(StringComparer.Ordinal); // videoId -> file
        var stems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(paths.MusicDirectory))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith('.')) continue;
            var dot = name.LastIndexOf('.');
            if (dot <= 0) continue;
            var id = name[..dot];
            var ext = name[(dot + 1)..];
            stems.Add(id);
            // The user deleted it (its file was kept, or still in use): never bring it back.
            if (store.Deleted.Contains(id)) continue;
            if (!VideoId().IsMatch(id) || !Extension().IsMatch(ext) || !AudioExtensions.Contains(ext)) continue;
            if (knownIds.Contains(id) || knownPaths.Contains(Path.GetFullPath(file))) continue;
            orphans.TryAdd(id, Path.GetFullPath(file));
        }
        store.Deleted.ForgetWithoutFiles(stems.Contains);
        if (orphans.Count == 0) return 0;
        var wholeLibrary = songs.Count == 0;

        var known = FromDonors(paths, orphans.Keys.ToList());
        var entries = new List<(Membership M, long SongId, string VideoId)>();
        var recovered = 0;
        foreach (var (id, file) in orphans)
        {
            ct.ThrowIfCancellationRequested();
            // The old app left empty and half-written files behind from failed or cancelled downloads
            // (DesktopDownloadRepository never deleted them): only a file that plays comes back.
            if (Playable(file, tags) is not { } t) continue;
            Song song;
            if (known.TryGetValue(id, out var k))
            {
                song = await store.AddSongAtAsync(new NewSong(k.Title, k.Artist, id, file, k.DurationMs, k.ThumbnailUrl),
                    DateTimeOffset.FromUnixTimeMilliseconds(k.AddedAt), ct).ConfigureAwait(false);
                entries.AddRange(k.Playlists.Select(m => (m, song.Id, id)));
            }
            else if (wholeLibrary)
            {
                song = await store.AddSongAtAsync(new NewSong(t.Title ?? id, t.Artist ?? "", id, file, t.DurationMs, null),
                    new DateTimeOffset(File.GetLastWriteTimeUtc(file)), ct).ConfigureAwait(false);
            }
            else
            {
                continue; // a file the user's library never knew: not ours to add while it is in use
            }
            recovered++;
        }

        foreach (var group in entries.GroupBy(e => e.M.Playlist, StringComparer.Ordinal))
        {
            var createdAt = DateTimeOffset.FromUnixTimeMilliseconds(group.Min(e => e.M.PlaylistCreatedAt));
            var playlistId = wholeLibrary || group.Key == Playlist.LikedName
                ? await store.FindOrCreatePlaylistAsync(group.Key, createdAt, ct).ConfigureAwait(false)
                : await store.FindPlaylistAsync(group.Key, ct).ConfigureAwait(false);
            if (playlistId is not { } id) continue;
            foreach (var e in group.OrderBy(e => e.M.Position).ThenBy(e => e.M.AddedAt).ThenBy(e => e.VideoId, StringComparer.Ordinal))
                await store.AddToPlaylistAsync(id, e.SongId, ct).ConfigureAwait(false);
        }
        return recovered;
    }

    /// <summary>The file's tags when it is a non-empty audio file with a duration, else null.</summary>
    private static AudioTags? Playable(string file, IAudioTagReader tags)
    {
        try
        {
            if (new FileInfo(file).Length == 0) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return tags.Read(file) is { DurationMs: > 0 } t ? t : null;
    }

    /// <summary>What the newest donor database that has each id says about it.</summary>
    private static Dictionary<string, Known> FromDonors(AppPaths paths, List<string> ids)
    {
        var donors = LibraryBootstrap.Backups(paths.BackupsDirectory);
        if (Directory.Exists(paths.DataDirectory))
        {
            donors.AddRange(Directory.GetFiles(paths.DataDirectory, Path.GetFileName(paths.DatabaseFile) + ".bak-v*")
                .Where(f => !f.EndsWith("-wal", StringComparison.Ordinal) && !f.EndsWith("-shm", StringComparison.Ordinal))
                .OrderByDescending(f => f, StringComparer.Ordinal));
        }

        var found = new Dictionary<string, Known>(StringComparer.Ordinal);
        foreach (var donor in donors)
        {
            var missing = ids.Where(id => !found.ContainsKey(id)).ToList();
            if (missing.Count == 0) break;
            var fromDonor = DonorDatabase.Read(donor, c => ReadKnown(c, missing));
            if (fromDonor == null) continue;
            foreach (var (id, k) in fromDonor) found[id] = k;
        }
        return found;
    }

    private static Dictionary<string, Known> ReadKnown(SqliteConnection c, List<string> ids)
    {
        var result = new Dictionary<string, Known>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT id, title, artist, durationMs, addedAt, thumbnailUrl FROM songs WHERE sourceVideoId = $v LIMIT 1";
            cmd.Parameters.AddWithValue("$v", id);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) continue;
            var songId = r.GetInt64(0);
            var known = new Known(r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4), r.IsDBNull(5) ? null : r.GetString(5), []);
            r.Close();

            using var pc = c.CreateCommand();
            pc.CommandText = """
                SELECT p.name, p.createdAt, x.position, x.addedAt FROM playlist_song_cross_ref x
                INNER JOIN playlists p ON p.id = x.playlistId WHERE x.songId = $s
                """;
            pc.Parameters.AddWithValue("$s", songId);
            using var pr = pc.ExecuteReader();
            while (pr.Read()) known.Playlists.Add(new Membership(pr.GetString(0), pr.GetInt64(1), pr.GetInt64(2), pr.GetInt64(3)));
            result[id] = known;
        }
        return result;
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); } catch (ArgumentException) { return path; } catch (NotSupportedException) { return path; }
    }
}
