using MusicApp.Core.Library;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

public class PlaylistsViewModelTests
{
    private readonly FakeLibrary _library = new();
    private readonly FakePlayer _player = new();

    private PlaylistsViewModel Create() => new(_library, _player, new ImmediateDispatcher());

    [Fact]
    public async Task Lists_playlists_with_Liked_Songs_first()
    {
        var a = _library.Add("A", "x");
        _library.AddPlaylist("Road trip", a);
        _library.AddPlaylist(Playlist.LikedName, a);
        var vm = Create();

        await vm.LoadAsync();

        Assert.Equal([Playlist.LikedName, "Road trip"], vm.Playlists.Select(p => p.Name));
        Assert.Equal("1 song", vm.Playlists[1].SongCountText);
    }

    [Fact]
    public async Task Selecting_a_playlist_shows_its_songs()
    {
        var a = _library.Add("A", "x");
        var b = _library.Add("B", "y");
        _library.AddPlaylist("Mix", b, a);
        var vm = Create();
        await vm.LoadAsync();

        await vm.SelectAsync(vm.Playlists[0]);

        Assert.Equal(["B", "A"], vm.Songs.Select(s => s.Title));
        Assert.True(vm.CanEditSelected);
    }

    [Fact]
    public async Task Liked_Songs_cannot_be_renamed_or_deleted()
    {
        _library.AddPlaylist(Playlist.LikedName);
        var vm = Create();
        await vm.LoadAsync();
        await vm.SelectAsync(vm.Playlists[0]);
        Assert.False(vm.CanEditSelected);
    }

    [Fact]
    public async Task Create_rename_and_delete()
    {
        var vm = Create();
        await vm.LoadAsync();

        await vm.CreateAsync("  Chill  ");
        await vm.PendingReload;
        Assert.Equal(["Chill"], vm.Playlists.Select(p => p.Name));
        Assert.Equal("Chill", vm.Selected?.Name);

        await vm.RenameSelectedAsync("Chill out");
        await vm.PendingReload;
        Assert.Equal(["Chill out"], vm.Playlists.Select(p => p.Name));
        Assert.Equal("Chill out", vm.Selected?.Name);

        await vm.DeleteSelectedAsync();
        await vm.PendingReload;
        Assert.Empty(vm.Playlists);
        Assert.Null(vm.Selected);
        Assert.Empty(vm.Songs);
    }

    [Fact]
    public async Task Blank_names_are_ignored()
    {
        var vm = Create();
        await vm.LoadAsync();
        await vm.CreateAsync("   ");
        Assert.Empty(vm.Playlists);
    }

    [Fact]
    public async Task Remove_song_and_play()
    {
        var a = _library.Add("A", "x");
        var b = _library.Add("B", "y");
        _library.AddPlaylist("Mix", a, b);
        var vm = Create();
        await vm.LoadAsync();
        await vm.SelectAsync(vm.Playlists[0]);

        vm.PlayAll();
        Assert.Equal("PlayQueue(2,0)", _player.Calls[^1]);

        vm.Play(vm.Songs[1]);
        Assert.Equal("PlayQueue(2,1)", _player.Calls[^1]);

        await vm.RemoveSongAsync(vm.Songs[0]);
        await vm.PendingReload;
        Assert.Equal(["B"], vm.Songs.Select(s => s.Title));
    }
}
