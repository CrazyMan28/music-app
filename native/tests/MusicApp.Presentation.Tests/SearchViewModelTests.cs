using MusicApp.Core.Online;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

public class SearchViewModelTests
{
    private readonly FakeLibrary _library = new();
    private readonly FakePlayer _player = new();
    private readonly FakeSearch _search = new();
    private readonly FakeDownloads _downloads = new();

    private SearchViewModel Create() => new(_search, _downloads, _library, _player, new ImmediateDispatcher());

    private static SearchResult Result(string id, string title = "T", string artist = "A") =>
        new(id, title, artist, TimeSpan.FromSeconds(200), $"https://i.ytimg.com/vi/{id}/hq.jpg");

    private void Returns(params SearchResult[] results) =>
        _search.Handler = (_, _) => Task.FromResult<IReadOnlyList<SearchResult>>(results);

    [Fact]
    public async Task Search_shows_results_and_marks_ones_already_downloaded()
    {
        _library.Add("Have it", "A", videoId: "abc");
        Returns(Result("abc", "Have it"), Result("new1", "New one"));
        var vm = Create();
        vm.Query = "  some song ";

        await vm.SearchAsync();

        Assert.Equal(["some song"], _search.Queries);
        Assert.Equal(["Have it", "New one"], vm.Results.Select(r => r.Title));
        Assert.Equal([ResultState.Downloaded, ResultState.NotDownloaded], vm.Results.Select(r => r.State));
        Assert.Equal("3:20", vm.Results[0].DurationText);
        Assert.False(vm.IsSearching);
        Assert.True(vm.HasResults);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Results_show_the_cleaned_title()
    {
        Returns(new SearchResult("v1", "Artist - Song (Official Video)", "Artist", null, null));
        var vm = Create();
        vm.Query = "song";
        await vm.SearchAsync();
        Assert.Equal(vm.Results[0].Result.DisplayTitle, vm.Results[0].Title);
        Assert.NotEqual("Artist - Song (Official Video)", vm.Results[0].Title);
    }

    [Fact]
    public async Task A_running_download_can_be_cancelled()
    {
        Returns(Result("v1"));
        var vm = Create();
        vm.Query = "x";
        await vm.SearchAsync();
        var item = vm.Results[0];

        var download = vm.DownloadAsync(item);
        Assert.True(item.CanCancel);
        vm.Cancel(item);
        await download;

        Assert.Equal(["v1"], _downloads.Cancelled);
        Assert.Equal(ResultState.NotDownloaded, item.State);
        Assert.False(item.CanCancel);
    }

    [Fact]
    public async Task A_blank_query_does_not_search()
    {
        var vm = Create();
        vm.Query = "   ";
        await vm.SearchAsync();
        Assert.Empty(_search.Queries);
    }

    [Fact]
    public async Task A_failed_search_shows_the_error()
    {
        _search.Handler = (_, _) => throw new HttpRequestException("No internet");
        var vm = Create();
        vm.Query = "x";

        await vm.SearchAsync();

        Assert.Contains("No internet", vm.ErrorMessage);
        Assert.False(vm.IsSearching);
        Assert.Empty(vm.Results);
    }

    [Fact]
    public async Task No_results_says_so()
    {
        Returns();
        var vm = Create();
        vm.Query = "zzzz";
        await vm.SearchAsync();
        Assert.True(vm.ShowNoResults);
    }

    [Fact]
    public async Task Download_shows_progress_then_marks_downloaded()
    {
        Returns(Result("v1", "One"));
        var vm = Create();
        vm.Query = "one";
        await vm.SearchAsync();
        var item = vm.Results[0];

        var download = vm.DownloadAsync(item);
        Assert.Equal(ResultState.Queued, item.State);
        Assert.False(item.CanDownload);

        _downloads.Report(new DownloadProgress("v1", "One", DownloadState.Downloading, 0.42, null));
        Assert.Equal(ResultState.Downloading, item.State);
        Assert.Equal(42, item.ProgressPercent, 3);
        Assert.False(item.IsProgressIndeterminate);
        Assert.Single(vm.Downloads);
        Assert.Equal(1, vm.ActiveDownloadCount);

        var song = _library.Add("One", "A", videoId: "v1");
        _downloads.Report(new DownloadProgress("v1", "One", DownloadState.Done, 1, null));
        _downloads.Complete("v1", song);
        await download;

        Assert.Equal(ResultState.Downloaded, item.State);
        Assert.Equal(0, vm.ActiveDownloadCount);
    }

    [Fact]
    public async Task A_failed_download_can_be_retried()
    {
        Returns(Result("v1"));
        var vm = Create();
        vm.Query = "x";
        await vm.SearchAsync();
        var item = vm.Results[0];

        var download = vm.DownloadAsync(item);
        _downloads.Fail("v1", new IOException("Disk full"));
        await download;

        Assert.Equal(ResultState.Failed, item.State);
        Assert.Contains("Disk full", item.StatusText);
        Assert.True(item.CanDownload);
    }

    [Fact]
    public async Task Playing_a_downloaded_result_plays_the_library_song()
    {
        var song = _library.Add("Have it", "A", videoId: "abc");
        Returns(Result("abc"));
        var vm = Create();
        vm.Query = "x";
        await vm.SearchAsync();

        vm.Play(vm.Results[0]);

        Assert.Equal("PlayQueue(1,0)", _player.Calls.Single());
        Assert.Equal(song.Id, _player.Queue[0].Id);
    }

    [Fact]
    public void Clear_finished_keeps_running_downloads()
    {
        _downloads.Active =
        [
            new DownloadProgress("a", "Done one", DownloadState.Done, 1, null),
            new DownloadProgress("b", "Running", DownloadState.Downloading, 0.5, null),
        ];
        var vm = Create();
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        vm.ClearFinishedDownloadsCommand.Execute(null);

        Assert.Equal(["Running"], vm.Downloads.Select(d => d.Title));
        Assert.Contains(nameof(SearchViewModel.HasDownloads), changes);
    }

    [Fact]
    public void Downloads_already_running_appear_in_the_queue()
    {
        _downloads.Active = [new DownloadProgress("v9", "Nine", DownloadState.Downloading, null, null)];
        var vm = Create();
        Assert.Equal(["Nine"], vm.Downloads.Select(d => d.Title));
        Assert.True(vm.HasDownloads);
        Assert.True(vm.Downloads[0].IsProgressIndeterminate);
    }
}
