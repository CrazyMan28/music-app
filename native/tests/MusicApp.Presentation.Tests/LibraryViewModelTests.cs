using MusicApp.Core;
using MusicApp.Core.Library;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

public class LibraryViewModelTests
{
    private readonly FakeLibrary _library = new();
    private readonly FakePlayer _player = new();
    private readonly FakeShell _shell = new();

    private LibraryViewModel Create(LibraryStartupReport? report = null) =>
        new(_library, _player, new ImmediateDispatcher(), _shell, report);

    [Fact]
    public async Task Load_lists_every_song_with_title_artist_and_duration()
    {
        _library.Add("Song A", "Artist A", 185_000);
        _library.Add("Song B", "Artist B", 61_000);
        var vm = Create();

        await vm.LoadAsync();

        Assert.Equal(["Song A", "Song B"], vm.Songs.Select(s => s.Title));
        Assert.Equal(["Artist A", "Artist B"], vm.Songs.Select(s => s.Artist));
        Assert.Equal(["3:05", "1:01"], vm.Songs.Select(s => s.DurationText));
        Assert.False(vm.IsLoading);
        Assert.False(vm.IsEmpty);
        Assert.Equal("2 songs", vm.SongCountText);
    }

    [Fact]
    public async Task An_empty_library_says_so()
    {
        var vm = Create();
        await vm.LoadAsync();
        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Songs);
    }

    [Fact]
    public async Task Liked_songs_show_a_filled_heart()
    {
        var a = _library.Add("A", "x");
        _library.Add("B", "y");
        _library.AddPlaylist(Playlist.LikedName, a);
        var vm = Create();

        await vm.LoadAsync();

        Assert.Equal([true, false], vm.Songs.Select(s => s.IsLiked));
    }

    [Theory]
    [InlineData("song a", new[] { "Song A" })]
    [InlineData("ARTIST", new[] { "Song A", "Song B" })]
    [InlineData("  b ", new[] { "Song B" })]
    [InlineData("", new[] { "Song A", "Song B" })]
    [InlineData("nothing", new string[0])]
    public async Task Filter_matches_title_or_artist_ignoring_case(string filter, string[] expected)
    {
        _library.Add("Song A", "Artist A");
        _library.Add("Song B", "Artist B");
        var vm = Create();
        await vm.LoadAsync();

        vm.FilterText = filter;

        Assert.Equal(expected, vm.Songs.Select(s => s.Title));
        Assert.False(vm.IsEmpty);
    }

    [Fact]
    public async Task Playing_a_song_queues_the_visible_list_from_that_song()
    {
        _library.Add("Song A", "Artist A");
        _library.Add("Other", "Someone");
        _library.Add("Song C", "Artist C");
        var vm = Create();
        await vm.LoadAsync();
        vm.FilterText = "song";

        vm.Play(vm.Songs[1]);

        Assert.Equal("PlayQueue(2,1)", _player.Calls.Single());
        Assert.Equal(["Song A", "Song C"], _player.Queue.Select(s => s.Title));
    }

    [Fact]
    public async Task Play_next_and_add_to_queue_go_to_the_player()
    {
        var a = _library.Add("A", "x");
        var vm = Create();
        await vm.LoadAsync();

        vm.PlayNext(vm.Songs[0]);
        vm.AddToQueue(vm.Songs[0]);

        Assert.Equal([$"PlayNext({a.Id})", $"AddToQueue({a.Id})"], _player.Calls);
    }

    [Fact]
    public async Task Like_toggles_the_heart()
    {
        _library.Add("A", "x");
        var vm = Create();
        await vm.LoadAsync();

        await vm.ToggleLikeAsync(vm.Songs[0]);
        Assert.True(vm.Songs[0].IsLiked);

        await vm.ToggleLikeAsync(vm.Songs[0]);
        Assert.False(vm.Songs[0].IsLiked);
    }

    [Fact]
    public async Task Delete_removes_the_song_and_its_file()
    {
        var a = _library.Add("A", "x");
        _library.Add("B", "y");
        var vm = Create();
        await vm.LoadAsync();

        await vm.DeleteAsync(vm.Songs[0]);
        await vm.PendingReload;

        Assert.Equal((a.Id, true), _library.Deleted.Single());
        Assert.Equal(["B"], vm.Songs.Select(s => s.Title));
    }

    [Fact]
    public async Task Show_in_folder_selects_the_file_in_Explorer()
    {
        var a = _library.Add("A", "x");
        var vm = Create();
        await vm.LoadAsync();

        vm.ShowInFolder(vm.Songs[0]);

        Assert.Equal($"ShowInFolder({a.LocalPath})", _shell.Calls.Single());
    }

    [Fact]
    public async Task Add_to_playlist_lists_user_playlists_but_not_Liked_Songs()
    {
        var a = _library.Add("A", "x");
        var mix = _library.AddPlaylist("Road trip");
        _library.AddPlaylist(Playlist.LikedName);
        var vm = Create();
        await vm.LoadAsync();

        Assert.Equal(["Road trip"], vm.Playlists.Select(p => p.Name));

        await vm.AddToPlaylistAsync(vm.Songs[0], mix.Id);
        Assert.Equal([a.Id], (await _library.GetPlaylistSongsAsync(mix.Id)).Select(s => s.Id));
    }

    [Fact]
    public async Task A_library_change_reloads_and_keeps_the_filter()
    {
        _library.Add("Song A", "x");
        var vm = Create();
        await vm.LoadAsync();
        vm.FilterText = "song";

        _library.Add("Song B", "y");
        _library.Add("Other", "z");
        _library.RaiseChanged();
        await vm.PendingReload;

        Assert.Equal(["Song A", "Song B"], vm.Songs.Select(s => s.Title));
    }

    [Fact]
    public void Recovered_songs_show_a_one_time_success_notice()
    {
        var vm = Create(new LibraryStartupReport("backup.db", 12, 12, null));

        Assert.True(vm.IsNoticeOpen);
        Assert.Equal(NoticeSeverity.Success, vm.Notice!.Severity);
        Assert.Contains("12", vm.Notice.Message);

        vm.DismissNotice();
        Assert.False(vm.IsNoticeOpen);
    }

    [Fact]
    public void A_startup_problem_shows_a_warning_with_the_problem()
    {
        var vm = Create(new LibraryStartupReport(null, 0, 0, "The database could not be opened."));

        Assert.True(vm.IsNoticeOpen);
        Assert.Equal(NoticeSeverity.Warning, vm.Notice!.Severity);
        Assert.Contains("The database could not be opened.", vm.Notice.Message);
    }

    [Fact]
    public void A_normal_start_shows_no_notice()
    {
        var vm = Create(new LibraryStartupReport("backup.db", 40, 0, null));
        Assert.False(vm.IsNoticeOpen);
        Assert.Null(vm.Notice);
    }
}
