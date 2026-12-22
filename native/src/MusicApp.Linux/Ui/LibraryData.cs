using MusicApp.Core.Library;

namespace MusicApp.Linux.Ui;

/// <summary>One read of the library for a screen: songs, which are liked, and the playlists.</summary>
public sealed record LibraryData(IReadOnlyList<Song> Songs, IReadOnlySet<long> Liked, IReadOnlyList<Playlist> Playlists)
{
    public static async Task<LibraryData> LoadAsync(ILibraryStore library, CancellationToken ct = default)
    {
        var songs = await library.GetSongsAsync(ct).ConfigureAwait(false);
        var playlists = await library.GetPlaylistsAsync(ct).ConfigureAwait(false);
        var likedList = playlists.FirstOrDefault(p => p.IsLiked);
        var liked = likedList is null
            ? new HashSet<long>()
            : (await library.GetPlaylistSongsAsync(likedList.Id, ct).ConfigureAwait(false)).Select(s => s.Id).ToHashSet();
        return new(songs, liked, playlists);
    }
}

/// <summary>
/// Reloads a screen when the library changes, coalescing bursts (a download adds a song and a
/// playlist entry) into one reload, and never running two reloads at once.
/// </summary>
public sealed class Reloader
{
    private readonly Func<Task> _reload;
    private bool _running;
    private bool _again;

    public Reloader(Func<Task> reload) => _reload = reload;

    /// <summary>Call on the UI thread.</summary>
    public async void Request()
    {
        if (_running)
        {
            _again = true;
            return;
        }
        _running = true;
        try
        {
            do
            {
                _again = false;
                await Task.Delay(60);
                await _reload();
            }
            while (_again);
        }
        catch (Exception e)
        {
            App.AppLog.Error("Could not reload", e);
        }
        finally
        {
            _running = false;
        }
    }
}
