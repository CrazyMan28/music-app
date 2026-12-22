using System.Collections.Concurrent;
using System.Net;
using MusicApp.Core.Online;
using MusicApp.Core.Platform;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Online;

/// <summary>
/// Rules from shared/src/desktopMain/.../data/repository/DesktopDownloadRepository.kt: file
/// &lt;music&gt;/&lt;videoId&gt;.&lt;ext&gt;, a song already in the library is reused (and still added to the
/// playlist), at most 3 downloads at a time, failures reported with a message. Plus the native rules:
/// .part then rename, joining a running download, cancel cleans up.
/// </summary>
public sealed class DownloadServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly FakeAudioStreamResolver _resolver = new();
    private readonly FakeLibraryStore _library = new();
    private readonly FakeHttpHandler _http = new();
    private readonly ConcurrentQueue<DownloadProgress> _events = new();

    public DownloadServiceTests() => _paths = new AppPaths(_temp.Path);

    public void Dispose() => _temp.Dispose();

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private DownloadService Service(long chunkSize = DownloadService.DefaultChunkSize, int maxConcurrent = 3)
    {
        var s = new DownloadService(_paths, _resolver, _library, _http, maxConcurrent, chunkSize);
        s.ProgressChanged += (_, p) => _events.Enqueue(p);
        return s;
    }

    private static SearchResult Result(string id, string title = "The Weeknd - Blinding Lights (Official Audio)") =>
        new(id, title, "The Weeknd", TimeSpan.FromSeconds(200), "https://i.ytimg.com/vi/" + id + "/hq.jpg");

    private byte[] Serve(string id, int size = 1000, string ext = "m4a", bool sizeKnown = true)
    {
        var data = Enumerable.Range(0, size).Select(i => (byte)(i % 251)).ToArray();
        var url = $"https://media.test/{id}";
        _http.Files[url] = data;
        _resolver.Streams[id] = new ResolvedAudioStream(url, ext, 128_000, sizeKnown ? size : null);
        return data;
    }

    private string[] FilesInMusicFolder() =>
        Directory.Exists(_paths.MusicDirectory) ? Directory.GetFiles(_paths.MusicDirectory).Select(f => Path.GetFileName(f)).ToArray() : [];

    [Fact]
    public async Task DownloadsTheStreamAsVideoIdDotExtensionAndAddsTheSong()
    {
        var data = Serve("abc123", ext: "webm");
        var song = await Service().DownloadAsync(Result("abc123")).WaitAsync(Timeout);

        var file = Path.Combine(_paths.MusicDirectory, "abc123.webm");
        Assert.Equal(data, await File.ReadAllBytesAsync(file));
        Assert.Equal(["abc123.webm"], FilesInMusicFolder()); // no .part left
        Assert.Equal("abc123", song.SourceVideoId);
        Assert.Equal("The Weeknd - Blinding Lights (Official Audio)", song.Title);
        Assert.Equal("The Weeknd", song.Artist);
        Assert.Equal(file, song.LocalPath);
        Assert.Equal(200_000, song.DurationMs);
        Assert.Equal("https://i.ytimg.com/vi/abc123/hq.jpg", song.ThumbnailUrl);
        Assert.Equal(song, await _library.FindByVideoIdAsync("abc123"));
        Assert.Equal(("abc123", "The Weeknd - Blinding Lights (Official Audio)", "The Weeknd"), Assert.Single(_resolver.Calls));
    }

    [Fact]
    public async Task ReportsQueuedDownloadingFractionsAndDone()
    {
        Serve("v", size: 1000);
        await Service(chunkSize: 400).DownloadAsync(Result("v")).WaitAsync(Timeout);

        var states = _events.Select(e => e.State).Distinct().ToList();
        Assert.Equal([DownloadState.Queued, DownloadState.Downloading, DownloadState.Done], states);
        var fractions = _events.Where(e => e.State == DownloadState.Downloading).Select(e => e.Fraction).ToList();
        Assert.Equal(0.0, fractions[0]);
        Assert.Contains(0.4, fractions);
        Assert.Contains(0.8, fractions);
        Assert.True(fractions.SequenceEqual(fractions.Order()));
        var done = _events.Last();
        Assert.Equal(1.0, done.Fraction);
        Assert.Equal("v", done.VideoId);
        Assert.Equal("The Weeknd - Blinding Lights (Official Audio)", done.Title);
        Assert.Null(done.Error);
    }

    [Fact]
    public async Task AKnownSizeIsFetchedInRangeChunksLikeYoutubeExplode()
    {
        var data = Serve("v", size: 1000);
        await Service(chunkSize: 400).DownloadAsync(Result("v")).WaitAsync(Timeout);
        // YoutubeExplode's MediaStream asks for each segment with a range= query parameter, not a Range header.
        Assert.Equal([(0L, 399L), (400L, 799L), (800L, 999L)], _http.Requests.Select(r => r.QueryRange!.Value));
        Assert.All(_http.Requests, r => Assert.Null(r.Range));
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
    }

    [Fact]
    public async Task RequestsLookLikeYoutubeExplodesOwn()
    {
        Serve("v");
        await Service().DownloadAsync(Result("v")).WaitAsync(Timeout);
        var request = Assert.Single(_http.Requests);
        Assert.Equal(DownloadService.BrowserUserAgent, request.UserAgent);
        Assert.Contains("Chrome/", request.UserAgent);
        Assert.Equal("https://media.test", request.Origin);
        Assert.Equal("en", request.Hl);
    }

    [Fact]
    public async Task AStreamThatIsNotThrottledIsFetchedInOneRequest()
    {
        var data = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        _http.Files["https://media.test/v?ratebypass=yes"] = data;
        _resolver.Streams["v"] = new ResolvedAudioStream("https://media.test/v?ratebypass=yes", "m4a", 128_000, 1000);
        await Service(chunkSize: 400).DownloadAsync(Result("v")).WaitAsync(Timeout);
        Assert.Equal((0L, 999L), Assert.Single(_http.Requests).QueryRange);
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
    }

    [Fact]
    public async Task AServerErrorIsRetried()
    {
        var data = Serve("v");
        _http.ServerErrorsFirst = 2;
        await Service().DownloadAsync(Result("v")).WaitAsync(Timeout);
        Assert.Equal(3, _http.RequestCount);
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
    }

    [Fact]
    public async Task AConnectionThatDropsMidSegmentResumesWhereItStopped()
    {
        var data = Serve("v", size: 1000);
        _http.DropNextBodyAfter = 300;
        await Service(chunkSize: 600).DownloadAsync(Result("v")).WaitAsync(Timeout);
        Assert.Equal([(0L, 599L), (300L, 599L), (600L, 999L)], _http.Requests.Select(r => r.QueryRange!.Value));
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
    }

    [Fact]
    public async Task AServerThatIgnoresRangeStillGivesTheWholeFile()
    {
        var data = Serve("v", size: 1000);
        _http.IgnoreRange = true;
        await Service(chunkSize: 400).DownloadAsync(Result("v")).WaitAsync(Timeout);
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
        Assert.Equal(1, _http.RequestCount);
    }

    [Fact]
    public async Task AnUnknownSizeIsOneRequestWithUnknownProgress()
    {
        var data = Serve("v", size: 700, sizeKnown: false);
        _http.HideLength = true;
        await Service(chunkSize: 400).DownloadAsync(Result("v")).WaitAsync(Timeout);
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
        var only = Assert.Single(_http.Requests);
        Assert.Null(only.Range);
        Assert.Null(only.QueryRange);
        Assert.Contains(_events, e => e.State == DownloadState.Downloading && e.Fraction is null);
    }

    [Fact]
    public async Task ASongAlreadyInTheLibraryIsReturnedWithoutDownloading()
    {
        var existing = _library.Seed("v");
        var song = await Service().DownloadAsync(Result("v"), addToPlaylistId: 42).WaitAsync(Timeout);
        Assert.Equal(existing, song);
        Assert.Empty(_resolver.Calls);
        Assert.Equal(0, _http.RequestCount);
        Assert.Equal((42L, existing.Id), Assert.Single(_library.PlaylistAdds));
        Assert.Equal(DownloadState.Done, _events.Last().State);
    }

    [Fact]
    public async Task TheSongIsAddedToTheRequestedPlaylist()
    {
        Serve("v");
        var song = await Service().DownloadAsync(Result("v"), addToPlaylistId: 7).WaitAsync(Timeout);
        Assert.Equal((7L, song.Id), Assert.Single(_library.PlaylistAdds));
    }

    [Fact]
    public async Task ASecondCallerForTheSameVideoJoinsTheRunningDownload()
    {
        Serve("v");
        _http.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service();
        var first = service.DownloadAsync(Result("v"), addToPlaylistId: 1);
        var second = service.DownloadAsync(Result("v"), addToPlaylistId: 2);
        _http.Gate.SetResult();

        var a = await first.WaitAsync(Timeout);
        var b = await second.WaitAsync(Timeout);
        Assert.Equal(a, b);
        Assert.Equal(1, _http.RequestCount);
        Assert.Single(_resolver.Calls);
        Assert.Equal(1, _library.AddSongCalls);
        Assert.Equal([(1L, a.Id), (2L, a.Id)], _library.PlaylistAdds.Order());
    }

    [Fact]
    public async Task AnHttpErrorFailsDeletesThePartFileAndAllowsARetry()
    {
        Serve("v");
        _http.Errors["https://media.test/v"] = HttpStatusCode.Forbidden;
        var service = Service();

        var e = await Assert.ThrowsAsync<DownloadFailedException>(() => service.DownloadAsync(Result("v")).WaitAsync(Timeout));
        Assert.Contains("403", e.Message);
        Assert.Empty(FilesInMusicFolder());
        var failed = _events.Last();
        Assert.Equal(DownloadState.Failed, failed.State);
        Assert.Contains("403", failed.Error);
        Assert.Empty(service.Active);
        Assert.Null(await _library.FindByVideoIdAsync("v"));

        _http.Errors.Clear();
        Assert.Equal("v", (await service.DownloadAsync(Result("v")).WaitAsync(Timeout)).SourceVideoId);
    }

    [Fact]
    public async Task NoStreamFailsWithTheResolversMessage()
    {
        var e = await Assert.ThrowsAsync<DownloadFailedException>(() => Service().DownloadAsync(Result("nope")).WaitAsync(Timeout));
        Assert.Contains("No audio stream", e.Message);
        Assert.Equal(DownloadState.Failed, _events.Last().State);
        Assert.Contains("No audio stream", _events.Last().Error);
    }

    [Fact]
    public async Task AStreamThatEndsEarlyFails()
    {
        Serve("v", size: 1000);
        _resolver.Streams["v"] = _resolver.Streams["v"] with { Size = 5000 }; // claims more than it has
        await Assert.ThrowsAsync<DownloadFailedException>(() => Service(chunkSize: 400).DownloadAsync(Result("v")).WaitAsync(Timeout));
        Assert.Empty(FilesInMusicFolder());
    }

    [Fact]
    public async Task ALibraryFailureIsReportedAsFailed()
    {
        Serve("v");
        _library.FailAdd = new InvalidOperationException("disk full");
        var e = await Assert.ThrowsAsync<DownloadFailedException>(() => Service().DownloadAsync(Result("v")).WaitAsync(Timeout));
        Assert.Contains("disk full", e.Message);
        Assert.Equal(DownloadState.Failed, _events.Last().State);
    }

    [Fact]
    public async Task CancellingTheStartersTokenCancelsDeletesThePartFileAndReportsCancelled()
    {
        Serve("v");
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.RequestArrived += _ => arrived.TrySetResult();
        _http.Gate = new TaskCompletionSource();
        using var cts = new CancellationTokenSource();
        var service = Service();
        var download = service.DownloadAsync(Result("v"), ct: cts.Token);
        await arrived.Task.WaitAsync(Timeout);
        Assert.Single(service.Active);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.WaitAsync(Timeout));
        Assert.Equal(DownloadState.Cancelled, _events.Last().State);
        Assert.Empty(FilesInMusicFolder());
        Assert.Empty(service.Active);
    }

    [Fact]
    public async Task TheCancelButtonCancelsByVideoId()
    {
        Serve("v");
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.RequestArrived += _ => arrived.TrySetResult();
        _http.Gate = new TaskCompletionSource();
        var service = Service();
        var download = service.DownloadAsync(Result("v"));
        await arrived.Task.WaitAsync(Timeout);
        service.Cancel("v");
        service.Cancel("unknown"); // nothing to cancel: no-op

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.WaitAsync(Timeout));
        Assert.Equal(DownloadState.Cancelled, _events.Last().State);
        Assert.Empty(FilesInMusicFolder());
    }

    [Fact]
    public async Task DownloadingAgainRightAfterCancelStartsAFreshDownload()
    {
        var data = Serve("v");
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.RequestArrived += _ => arrived.TrySetResult();
        _http.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.CancelWhileHeld = false; // the cancelled download is still cleaning up when the next one starts
        var service = Service();
        var first = service.DownloadAsync(Result("v"));
        await arrived.Task.WaitAsync(Timeout);

        service.Cancel("v");
        var second = service.DownloadAsync(Result("v")); // the user clicks Download again at once
        _http.Gate.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Timeout));

        var song = await second.WaitAsync(Timeout);
        Assert.Equal(data, await File.ReadAllBytesAsync(song.LocalPath));
        Assert.Equal(["v.m4a"], FilesInMusicFolder());
        Assert.Equal(DownloadState.Done, _events.Last().State);
    }

    [Fact]
    public async Task DisposingWaitsForRunningDownloadsToCleanUp()
    {
        Serve("v");
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.RequestArrived += _ => arrived.TrySetResult();
        _http.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.CancelWhileHeld = false; // the socket takes a moment to notice
        var service = Service();
        var download = service.DownloadAsync(Result("v"));
        await arrived.Task.WaitAsync(Timeout);
        _ = Task.Delay(200).ContinueWith(_ => _http.Gate.SetResult(), TaskScheduler.Default);

        await service.DisposeAsync().AsTask().WaitAsync(Timeout);

        Assert.True(download.IsCompleted, "Dispose returned while the download was still running");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        Assert.Empty(FilesInMusicFolder()); // no .part left behind
        Assert.Empty(await _library.GetSongsAsync()); // nothing added after the app let go of the library
    }

    [Fact]
    public async Task AJoinerThatGivesUpOnlyStopsWaiting()
    {
        Serve("v");
        _http.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service();
        var first = service.DownloadAsync(Result("v"));
        using var cts = new CancellationTokenSource();
        var joiner = service.DownloadAsync(Result("v"), ct: cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => joiner.WaitAsync(Timeout));
        _http.Gate.SetResult();
        Assert.Equal("v", (await first.WaitAsync(Timeout)).SourceVideoId);
    }

    [Fact]
    public async Task AtMostThreeRunAtOnceAndTheRestWaitQueued()
    {
        foreach (var id in new[] { "a", "b", "c", "d" }) Serve(id);
        _http.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var three = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.RequestArrived += _ => { if (_http.RequestCount == 3) three.TrySetResult(); };
        var service = Service();
        var downloads = new[] { "a", "b", "c", "d" }.Select(id => service.DownloadAsync(Result(id))).ToList();
        await three.Task.WaitAsync(Timeout);
        await Task.Delay(100);

        Assert.Equal(3, _http.RequestCount);
        Assert.Equal(4, service.Active.Count);
        Assert.Single(service.Active, p => p.State == DownloadState.Queued);

        _http.Gate.SetResult();
        await Task.WhenAll(downloads).WaitAsync(Timeout);
        Assert.Equal(4, _http.RequestCount);
        Assert.Empty(service.Active);
    }

    [Fact]
    public void PartFilesLeftByACrashAreDeletedAtStartOnceADayOld()
    {
        Directory.CreateDirectory(_paths.MusicDirectory);
        string File_(string name, TimeSpan age)
        {
            var path = Path.Combine(_paths.MusicDirectory, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
            return path;
        }
        File_("old1.0123456789abcdef.part", TimeSpan.FromDays(2));
        File_("old2.m4a.part", TimeSpan.FromDays(3));
        File_("fresh.0123456789abcdef.part", TimeSpan.FromHours(1)); // maybe another instance's download
        File_("song.m4a", TimeSpan.FromDays(30));
        File_("notes.txt", TimeSpan.FromDays(30));

        _ = Service();

        Assert.Equal(["fresh.0123456789abcdef.part", "notes.txt", "song.m4a"], FilesInMusicFolder().Order());
    }

    [Fact]
    public async Task AnOldFileWithTheSameNameIsReplaced()
    {
        var data = Serve("v");
        Directory.CreateDirectory(_paths.MusicDirectory);
        await File.WriteAllTextAsync(Path.Combine(_paths.MusicDirectory, "v.m4a"), "stale");
        await File.WriteAllTextAsync(Path.Combine(_paths.MusicDirectory, "v.m4a.part"), "left over from a crash");
        await Service().DownloadAsync(Result("v")).WaitAsync(Timeout);
        Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(_paths.MusicDirectory, "v.m4a")));
        Assert.Equal(["v.m4a"], FilesInMusicFolder());
    }
}
