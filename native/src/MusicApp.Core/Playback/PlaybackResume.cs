using MusicApp.Core.Library;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Playback;

/// <summary>The player's queue and place, as saved for "Resume where you left off".</summary>
/// <param name="QueueSongIds">Song ids in play order (shuffled order while shuffle is on).</param>
/// <param name="OriginalOrder">The unshuffled order, as positions in <paramref name="QueueSongIds"/>.</param>
/// <param name="Index">The current song's position in <paramref name="QueueSongIds"/>.</param>
public sealed record PlaybackSnapshot(IReadOnlyList<long> QueueSongIds, IReadOnlyList<int> OriginalOrder, bool Shuffle, int Index, long PositionMs);

public sealed class PlaybackSessionStore(string file)
{
    public string File { get; } = file;
    public PlaybackSnapshot? Load() => null;
    public void Save(PlaybackSnapshot snapshot) { }
    public void Clear() { }
}

public sealed class PlaybackResume(PlaybackController player, PlaybackSessionStore store, ISettingsStore settings, TimeProvider? time = null) : IDisposable
{
    private readonly object[] _unused = [player, store, settings, time ?? TimeProvider.System];
    public int Parts => _unused.Length;
    public Task<bool> RestoreAsync(ILibraryStore library, CancellationToken ct = default) => Task.FromResult(false);
    public void Start() { }
    public void Dispose() { }
}
