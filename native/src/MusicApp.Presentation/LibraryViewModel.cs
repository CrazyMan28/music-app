using CommunityToolkit.Mvvm.ComponentModel;
using MusicApp.Core;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;

namespace MusicApp.Presentation;

/// <summary>
/// The Library screen: every downloaded song, a filter box, and the row actions (play, queue, like,
/// add to playlist, show in folder, delete). Loads off the UI thread and reloads when the library changes.
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly ILibraryStore _library;
    private readonly IPlaybackController _player;
    private readonly IUiDispatcher _ui;
    private readonly IPlatformShell _shell;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private List<SongItem> _all = [];

    public LibraryViewModel(ILibraryStore library, IPlaybackController player, IUiDispatcher ui, IPlatformShell shell, LibraryStartupReport? startupReport)
    {
        _library = library;
        _player = player;
        _ui = ui;
        _shell = shell;
        Notice = NoticeFor(startupReport);
        IsNoticeOpen = Notice is not null;
        _library.Changed += (_, _) => PendingReload = LoadAsync();
    }

    /// <summary>The songs that match <see cref="FilterText"/>, in library order.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SongItem> Songs { get; private set; } = [];

    /// <summary>User playlists for "Add to playlist" (Liked Songs has its own heart).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Playlist> Playlists { get; private set; } = [];

    [ObservableProperty]
    public partial string FilterText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    /// <summary>True once loaded with no songs at all (not just none matching the filter).</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial string SongCountText { get; private set; } = "";

    [ObservableProperty]
    public partial Notice? Notice { get; private set; }

    [ObservableProperty]
    public partial bool IsNoticeOpen { get; private set; }

    /// <summary>The reload started by the last library change (for tests and for awaiting in the view).</summary>
    public Task PendingReload { get; private set; } = Task.CompletedTask;

    public async Task LoadAsync()
    {
        await _loadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var (songs, playlists, liked) = await Task.Run(async () =>
            {
                var songs = await _library.GetSongsAsync().ConfigureAwait(false);
                var playlists = await _library.GetPlaylistsAsync().ConfigureAwait(false);
                var likedPlaylist = playlists.FirstOrDefault(p => p.IsLiked);
                var liked = likedPlaylist is null
                    ? new HashSet<long>()
                    : (await _library.GetPlaylistSongsAsync(likedPlaylist.Id).ConfigureAwait(false)).Select(s => s.Id).ToHashSet();
                return (songs, playlists, liked);
            }).ConfigureAwait(false);

            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _ui.Post(() =>
            {
                try { Apply(songs, playlists, liked); }
                finally { done.SetResult(); }
            });
            await done.Task.ConfigureAwait(false);
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private void Apply(IReadOnlyList<Song> songs, IReadOnlyList<Playlist> playlists, HashSet<long> liked)
    {
        // Reuse rows whose song did not change, so a like or a delete doesn't rebuild (and scroll) the list.
        var existing = _all.ToDictionary(s => s.Id);
        var rows = new List<SongItem>(songs.Count);
        foreach (var song in songs)
        {
            var isLiked = liked.Contains(song.Id);
            if (existing.TryGetValue(song.Id, out var row) && row.Song == song)
            {
                row.IsLiked = isLiked;
                rows.Add(row);
            }
            else
            {
                rows.Add(new SongItem(song, isLiked));
            }
        }

        _all = rows;
        Playlists = playlists.Where(p => !p.IsLiked).ToList();
        IsEmpty = rows.Count == 0;
        SongCountText = Format.SongCount(rows.Count);
        IsLoading = false;
        ApplyFilter();
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var filter = FilterText.Trim();
        var visible = filter.Length == 0
            ? _all
            : _all.Where(s => s.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                              || s.Artist.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (!visible.SequenceEqual(Songs)) Songs = visible;
    }

    /// <summary>Plays <paramref name="item"/>, with the rest of the visible list queued after it.</summary>
    public void Play(SongItem item)
    {
        var visible = Songs;
        var index = IndexOf(visible, item);
        if (index < 0) return;
        _player.PlayQueue(visible.Select(s => s.Song).ToList(), index);
    }

    public void PlayNext(SongItem item) => _player.PlayNext(item.Song);

    public void AddToQueue(SongItem item) => _player.AddToQueue(item.Song);

    public async Task ToggleLikeAsync(SongItem item)
    {
        var liked = await Task.Run(() => _library.ToggleLikeAsync(item.Id)).ConfigureAwait(false);
        _ui.Post(() => item.IsLiked = liked);
    }

    public Task AddToPlaylistAsync(SongItem item, long playlistId) =>
        Task.Run(() => _library.AddToPlaylistAsync(playlistId, item.Id));

    /// <summary>Removes the song from the library and every playlist, and deletes its file.</summary>
    public Task DeleteAsync(SongItem item) =>
        Task.Run(() => _library.DeleteSongAsync(item.Id, deleteFile: true));

    public void ShowInFolder(SongItem item) => _shell.ShowInFolder(item.Song.LocalPath);

    public void DismissNotice() => IsNoticeOpen = false;

    private static int IndexOf(IReadOnlyList<SongItem> list, SongItem item)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item) || list[i].Id == item.Id) return i;
        }
        return -1;
    }

    private static Notice? NoticeFor(LibraryStartupReport? report)
    {
        if (report is null) return null;
        if (report.Problem is { } problem)
        {
            var backup = report.BackupFile is null ? "" : $" A copy of your library was saved to {report.BackupFile}.";
            return new Notice("There was a problem opening your library", problem + backup, NoticeSeverity.Warning);
        }
        if (report.RecoveredSongs > 0)
        {
            var songs = report.RecoveredSongs == 1 ? "1 song" : $"{report.RecoveredSongs:N0} songs";
            return new Notice("Your songs are back",
                $"MusicApp found {songs} in your music folder and added them back to your library.",
                NoticeSeverity.Success);
        }
        return null;
    }
}
