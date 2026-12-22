using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;

namespace MusicApp.Presentation;

/// <summary>
/// The Playlists screen: the list on the left (Liked Songs first) and the selected playlist's songs.
/// Rows are updated in place on reload so the list keeps its selection and scroll position.
/// </summary>
public sealed partial class PlaylistsViewModel : ObservableObject
{
    private readonly ILibraryStore _library;
    private readonly IPlaybackController _player;
    private readonly IUiDispatcher _ui;
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    public PlaylistsViewModel(ILibraryStore library, IPlaybackController player, IUiDispatcher ui)
    {
        _library = library;
        _player = player;
        _ui = ui;
        _library.Changed += (_, _) => PendingReload = LoadAsync();
    }

    public ObservableCollection<PlaylistItem> Playlists { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanEditSelected))]
    public partial PlaylistItem? Selected { get; private set; }

    public bool HasSelection => Selected is not null;

    /// <summary>Liked Songs can't be renamed or deleted.</summary>
    public bool CanEditSelected => Selected is { IsLiked: false };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedIsEmpty))]
    public partial IReadOnlyList<SongItem> Songs { get; private set; } = [];

    public bool SelectedIsEmpty => Selected is not null && Songs.Count == 0;

    [ObservableProperty]
    public partial bool HasPlaylists { get; private set; }

    public Task PendingReload { get; private set; } = Task.CompletedTask;

    public async Task LoadAsync()
    {
        await _loadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var playlists = await Task.Run(() => _library.GetPlaylistsAsync()).ConfigureAwait(false);
            var ordered = playlists.Where(p => p.IsLiked).Concat(playlists.Where(p => !p.IsLiked)).ToList();
            await OnUiAsync(() => Sync(ordered)).ConfigureAwait(false);

            if (Selected is { } selected)
            {
                var songs = await LoadSongsAsync(selected.Id).ConfigureAwait(false);
                await OnUiAsync(() => { if (Selected?.Id == selected.Id) SetSongs(songs); }).ConfigureAwait(false);
            }
        }
        finally
        {
            _loadGate.Release();
        }
    }

    public async Task SelectAsync(PlaylistItem? item)
    {
        Selected = item;
        if (item is null)
        {
            SetSongs([]);
            return;
        }
        var songs = await LoadSongsAsync(item.Id).ConfigureAwait(false);
        await OnUiAsync(() => { if (Selected?.Id == item.Id) SetSongs(songs); }).ConfigureAwait(false);
    }

    public async Task CreateAsync(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var created = await Task.Run(() => _library.CreatePlaylistAsync(name)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
        var item = Playlists.FirstOrDefault(p => p.Id == created.Id);
        if (item is not null) await SelectAsync(item).ConfigureAwait(false);
    }

    public async Task RenameSelectedAsync(string name)
    {
        name = name.Trim();
        if (Selected is not { IsLiked: false } selected || name.Length == 0 || name == selected.Name) return;
        await Task.Run(() => _library.RenamePlaylistAsync(selected.Id, name)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    public async Task DeleteSelectedAsync()
    {
        if (Selected is not { IsLiked: false } selected) return;
        await OnUiAsync(() => { Selected = null; SetSongs([]); }).ConfigureAwait(false);
        await Task.Run(() => _library.DeletePlaylistAsync(selected.Id)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    public async Task RemoveSongAsync(SongItem song)
    {
        if (Selected is not { } selected) return;
        await Task.Run(() => _library.RemoveFromPlaylistAsync(selected.Id, song.Id)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    public void PlayAll()
    {
        if (Songs.Count > 0) _player.PlayQueue(Songs.Select(s => s.Song).ToList(), 0);
    }

    public void Play(SongItem song)
    {
        var songs = Songs;
        for (var i = 0; i < songs.Count; i++)
        {
            if (songs[i].Id == song.Id)
            {
                _player.PlayQueue(songs.Select(s => s.Song).ToList(), i);
                return;
            }
        }
    }

    private async Task<IReadOnlyList<SongItem>> LoadSongsAsync(long playlistId)
    {
        return await Task.Run(async () =>
        {
            var songs = await _library.GetPlaylistSongsAsync(playlistId).ConfigureAwait(false);
            var liked = new HashSet<long>();
            var likedPlaylist = (await _library.GetPlaylistsAsync().ConfigureAwait(false)).FirstOrDefault(p => p.IsLiked);
            if (likedPlaylist is not null)
            {
                liked = likedPlaylist.Id == playlistId
                    ? songs.Select(s => s.Id).ToHashSet()
                    : (await _library.GetPlaylistSongsAsync(likedPlaylist.Id).ConfigureAwait(false)).Select(s => s.Id).ToHashSet();
            }
            return (IReadOnlyList<SongItem>)songs.Select(s => new SongItem(s, liked.Contains(s.Id))).ToList();
        }).ConfigureAwait(false);
    }

    private void SetSongs(IReadOnlyList<SongItem> songs)
    {
        Songs = songs;
        OnPropertyChanged(nameof(SelectedIsEmpty));
    }

    private void Sync(IReadOnlyList<Playlist> playlists)
    {
        for (var i = Playlists.Count - 1; i >= 0; i--)
        {
            if (playlists.All(p => p.Id != Playlists[i].Id)) Playlists.RemoveAt(i);
        }
        for (var i = 0; i < playlists.Count; i++)
        {
            var playlist = playlists[i];
            var at = IndexOf(playlist.Id);
            if (at < 0)
            {
                Playlists.Insert(i, new PlaylistItem(playlist));
                continue;
            }
            if (at != i) Playlists.Move(at, i);
            Playlists[i].Update(playlist);
        }
        if (Selected is { } selected && IndexOf(selected.Id) < 0)
        {
            Selected = null;
            SetSongs([]);
        }
        HasPlaylists = Playlists.Count > 0;
        OnPropertyChanged(nameof(CanEditSelected));
    }

    private int IndexOf(long id)
    {
        for (var i = 0; i < Playlists.Count; i++)
        {
            if (Playlists[i].Id == id) return i;
        }
        return -1;
    }

    private Task OnUiAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            try { action(); done.SetResult(); }
            catch (Exception ex) { done.SetException(ex); }
        });
        return done.Task;
    }
}

/// <summary>One playlist in the list.</summary>
public sealed partial class PlaylistItem : ObservableObject
{
    public PlaylistItem(Playlist playlist)
    {
        Id = playlist.Id;
        IsLiked = playlist.IsLiked;
        Update(playlist);
    }

    public long Id { get; }
    public bool IsLiked { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string SongCountText { get; private set; } = "";

    internal void Update(Playlist playlist)
    {
        Name = playlist.Name;
        SongCountText = Format.SongCount(playlist.SongCount);
    }
}
