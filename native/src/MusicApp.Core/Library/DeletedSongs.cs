using System.Text.Json;

namespace MusicApp.Core.Library;

/// <summary>
/// The songs the user deleted, so recovery never brings them back from a file left in the music
/// folder (removed with "keep the file", or a file that could not be deleted because it was in use,
/// as on Windows while it plays). A file that could not be deleted is remembered too, and deleted at
/// the next start. Kept next to the database (<c>deleted-songs.json</c>), not in it: the old app's
/// schema stays untouched. An id is forgotten when the song is added again, or once no file of it is
/// left in the music folder. Thread-safe; file problems are never thrown (the list then lasts for
/// this session).
/// </summary>
internal sealed class DeletedSongs
{
    private sealed record Entry(string VideoId, string? PendingFile);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _file;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string?> _entries = new(StringComparer.Ordinal); // videoId -> file still to delete

    public DeletedSongs(string file)
    {
        _file = file;
        try
        {
            if (!File.Exists(file)) return;
            foreach (var e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(file), Json) ?? [])
            {
                if (!string.IsNullOrEmpty(e.VideoId)) _entries[e.VideoId] = string.IsNullOrEmpty(e.PendingFile) ? null : e.PendingFile;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // An unreadable list only means recovery is less careful this time.
        }
    }

    public bool Contains(string videoId)
    {
        lock (_lock) return _entries.ContainsKey(videoId);
    }

    /// <summary>Remembers that the user deleted <paramref name="videoId"/>; <paramref name="pendingFile"/> is a file still to delete.</summary>
    public void Add(string videoId, string? pendingFile)
    {
        lock (_lock)
        {
            _entries[videoId] = pendingFile;
            Save();
        }
    }

    /// <summary>The song is in the library again (downloaded again): neither hide it nor delete its file.</summary>
    public void Forget(string videoId)
    {
        lock (_lock)
        {
            if (_entries.Remove(videoId)) Save();
        }
    }

    /// <summary>Deletes the files that could not be deleted before; those still in use stay pending.</summary>
    public void RetryPendingFiles(Action<string> deleteFile)
    {
        lock (_lock)
        {
            var changed = false;
            foreach (var (id, file) in _entries.Where(e => e.Value != null).ToList())
            {
                try
                {
                    if (File.Exists(file)) deleteFile(file!);
                    _entries[id] = null;
                    changed = true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Still in use: next start.
                }
            }
            if (changed) Save();
        }
    }

    /// <summary>Forgets deleted ids that have no file left (<paramref name="hasFile"/> false) and no pending delete.</summary>
    public void ForgetWithoutFiles(Func<string, bool> hasFile)
    {
        lock (_lock)
        {
            var gone = _entries.Where(e => e.Value == null && !hasFile(e.Key)).Select(e => e.Key).ToList();
            foreach (var id in gone) _entries.Remove(id);
            if (gone.Count > 0) Save();
        }
    }

    private void Save()
    {
        var temp = _file + ".tmp";
        try
        {
            if (_entries.Count == 0)
            {
                File.Delete(_file);
                return;
            }
            var dir = Path.GetDirectoryName(Path.GetFullPath(_file));
            if (!string.IsNullOrEmpty(dir)) Platform.AppPaths.CreateOwnerOnlyDirectory(dir);
            var list = _entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => new Entry(e.Key, e.Value)).ToList();
            File.WriteAllText(temp, JsonSerializer.Serialize(list, Json));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
