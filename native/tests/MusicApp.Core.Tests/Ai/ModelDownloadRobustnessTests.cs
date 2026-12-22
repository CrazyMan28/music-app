using MusicApp.Core.Ai;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// Review fixes 2, 3, 6, 11: stalled transfers, link name clashes, partial files from another link,
// GGUF check, long names, and use after dispose.
public sealed class ModelDownloadRobustnessTests : IAsyncDisposable
{
    private const string Base = "https://models.test";
    private readonly TempDirectory _dir = new();
    private readonly FakeHttpHandler _http = new();
    private readonly FakeSettingsStore _settings = new();
    private readonly byte[] _body = Enumerable.Range(0, 3 * 1024 * 1024).Select(i => (byte)(i * 7)).ToArray().Gguf();
    private readonly LocalModelStore _store;

    public ModelDownloadRobustnessTests()
    {
        _http.Files[$"{Base}/tiny.gguf"] = _body;
        _store = new LocalModelStore(ModelsDir, _settings, new ModelFileDownloader(new HttpClient(_http), TimeSpan.FromMilliseconds(100)),
            new LocalModelStoreOptions
            {
                Catalog = [new LocalModelSpec("tiny", "Model tiny", "t", _body.Length, 4, $"{Base}/tiny.gguf", "tiny.gguf", ChatFormat.ChatMl, "MIT", null)],
                FreeSpace = () => long.MaxValue,
            });
    }

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync();
        _dir.Dispose();
    }

    private string ModelsDir => Path.Combine(_dir.Path, "models");
    private string PathOf(string name) => Path.Combine(ModelsDir, name);

    [Fact]
    public async Task A_stalled_transfer_fails_after_the_stall_timeout_and_keeps_the_part()
    {
        _http.StallNextBodyAfter = 1024 * 1024;
        _store.Download(_store.Catalog[0]);
        var finished = _store.WhenIdleAsync();
        Assert.Same(finished, await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(10))));

        var failed = _store.Downloads["tiny"];
        Assert.Equal(ModelDownloadState.Failed, failed.State);
        Assert.Contains("interrupted", failed.Error, StringComparison.Ordinal);
        Assert.Equal(1024 * 1024, new FileInfo(PathOf("tiny.gguf.part")).Length);

        _store.Download(_store.Catalog[0]); // and the retry picks up where it stopped
        await _store.WhenIdleAsync();
        Assert.Equal(_body, File.ReadAllBytes(PathOf("tiny.gguf")));
        Assert.Equal("bytes=1048576-", _http.Requests[^1].Range!.ToString());
    }

    [Fact]
    public async Task A_stall_before_the_headers_arrive_also_fails()
    {
        _http.Gate = new TaskCompletionSource();
        var downloader = new ModelFileDownloader(new HttpClient(_http), TimeSpan.FromMilliseconds(100));
        var e = await Assert.ThrowsAnyAsync<IOException>(() => downloader.DownloadAsync($"{Base}/tiny.gguf", PathOf("x.gguf"), 0, null));
        Assert.Contains("interrupted", ModelFileDownloader.Describe(e), StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_whose_file_name_is_a_catalog_or_installed_model_is_refused()
    {
        Directory.CreateDirectory(ModelsDir);
        File.WriteAllBytes(PathOf("mine.gguf"), _body);
        _store.Refresh();

        Assert.Equal("tiny.gguf is the built-in Model tiny - download it from the list instead.", _store.DownloadFromUrl($"{Base}/x/tiny.gguf"));
        Assert.Equal("A model file named mine.gguf is already on this computer. Delete it first, or use a link to another file.",
            _store.DownloadFromUrl($"{Base}/x/mine.gguf"));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public void A_second_link_to_a_file_name_that_is_already_downloading_is_refused()
    {
        _http.Gate = new TaskCompletionSource();
        _http.Files[$"{Base}/a/custom.gguf"] = _body;
        Assert.Null(_store.DownloadFromUrl($"{Base}/a/custom.gguf"));
        Assert.Equal("custom.gguf is already downloading.", _store.DownloadFromUrl($"{Base}/b/custom.gguf"));
        _http.Gate.SetResult();
    }

    [Fact]
    public async Task A_partial_file_from_another_link_is_not_resumed()
    {
        var other = Enumerable.Range(0, 2 * 1024 * 1024).Select(i => (byte)(i * 13)).ToArray().Gguf();
        _http.Files[$"{Base}/a/custom.gguf"] = other;
        _http.Files[$"{Base}/b/custom.gguf"] = _body;
        _http.DropNextBodyAfter = 1024 * 1024;
        Assert.Null(_store.DownloadFromUrl($"{Base}/a/custom.gguf"));
        await _store.WhenIdleAsync();
        _store.DismissFailure("custom.gguf");
        Assert.True(File.Exists(PathOf("custom.gguf.part")));

        Assert.Null(_store.DownloadFromUrl($"{Base}/b/custom.gguf"));
        await _store.WhenIdleAsync();

        Assert.Equal(_body, File.ReadAllBytes(PathOf("custom.gguf")));
        Assert.Null(_http.Requests[^1].Range); // started over
        Assert.False(File.Exists(PathOf("custom.gguf.part.source")));
    }

    [Fact]
    public async Task A_part_whose_file_changed_on_the_server_is_downloaded_again()
    {
        var url = $"{Base}/tiny.gguf";
        _http.ETags[url] = "\"v1\"";
        var downloader = new ModelFileDownloader(new HttpClient(_http));
        _http.DropNextBodyAfter = 1024 * 1024;
        await Assert.ThrowsAnyAsync<IOException>(() => downloader.DownloadAsync(url, PathOf("tiny.gguf"), _body.Length, null));

        var changed = Enumerable.Range(0, _body.Length).Select(i => (byte)(i * 3)).ToArray().Gguf();
        _http.Files[url] = changed;
        _http.ETags[url] = "\"v2\"";
        await downloader.DownloadAsync(url, PathOf("tiny.gguf"), _body.Length, null);

        Assert.NotNull(_http.Requests[^1].Range); // it tried to resume, but If-Range made the server send the new file
        Assert.Equal(changed, File.ReadAllBytes(PathOf("tiny.gguf")));
    }

    [Fact]
    public async Task A_download_that_is_not_a_gguf_file_is_thrown_away()
    {
        _http.Files[$"{Base}/page.gguf"] = "<html>Sign in</html>"u8.ToArray();
        var downloader = new ModelFileDownloader(new HttpClient(_http));
        var e = await Assert.ThrowsAsync<ModelDownloadException>(() => downloader.DownloadAsync($"{Base}/page.gguf", PathOf("page.gguf"), 0, null));
        Assert.Equal("The downloaded file isn't a GGUF model (the link may lead to a web page). Check the link and try again.", e.Message);
        Assert.False(File.Exists(PathOf("page.gguf")));
        Assert.False(File.Exists(PathOf("page.gguf.part")));
    }

    [Fact]
    public void Long_file_names_keep_their_extension()
    {
        var name = ModelFiles.SanitizeFileName(new string('a', 300) + ".gguf");
        Assert.Equal(120, name.Length);
        Assert.EndsWith("a.gguf", name, StringComparison.Ordinal);
        Assert.Null(ModelFiles.FileProblem(name));
    }

    [Fact]
    public async Task Using_the_store_after_dispose_does_nothing_instead_of_throwing()
    {
        await _store.DisposeAsync();
        _store.Download(_store.Catalog[0]);
        Assert.Equal("The app is closing.", _store.DownloadFromUrl($"{Base}/x/other.gguf"));
        _store.Cancel("tiny");
        _store.DismissFailure("tiny");
        await _store.DisposeAsync();
        Assert.Empty(_http.Requests);
    }
}
