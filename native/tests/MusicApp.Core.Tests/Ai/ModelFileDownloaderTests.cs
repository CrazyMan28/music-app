using System.Net;
using System.Security.Cryptography;
using MusicApp.Core.Ai;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// ModelFileDownloaderTest.kt, plus the checksum check the catalog now carries.
public sealed class ModelFileDownloaderTests : IDisposable
{
    private const string Url = "https://models.test/tiny.gguf";
    private readonly TempDirectory _dir = new();
    private readonly FakeHttpHandler _http = new();
    private readonly byte[] _body = Enumerable.Range(0, 5 * 1024 * 1024 + 17).Select(i => (byte)(i * 31)).ToArray().Gguf();
    private readonly ModelFileDownloader _downloader;
    private readonly string _target;

    public ModelFileDownloaderTests()
    {
        _http.Files[Url] = _body;
        _downloader = new ModelFileDownloader(new HttpClient(_http));
        _target = Path.Combine(_dir.Path, "models", "tiny.gguf");
    }

    public void Dispose() => _dir.Dispose();

    private string Part => _target + ".part";
    private string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    [Fact]
    public async Task Downloads_the_whole_file_reports_progress_and_renames_the_part_into_place()
    {
        var progress = new List<(long, long)>();
        await _downloader.DownloadAsync(Url, _target, _body.Length, Sha(_body), (b, t) => progress.Add((b, t)));

        Assert.Equal(_body, File.ReadAllBytes(_target));
        Assert.False(File.Exists(Part));
        Assert.Equal(((long)_body.Length, (long)_body.Length), progress[^1]);
        Assert.True(progress[0].Item1 > 0);
        Assert.True(progress.Count >= 3, "reported every couple of MB");
    }

    [Fact]
    public async Task Resumes_from_a_partial_file_with_a_range_request()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_target)!);
        File.WriteAllBytes(Part, _body[..1234]);

        await _downloader.DownloadAsync(Url, _target, _body.Length, Sha(_body));

        Assert.Equal("bytes=1234-", Assert.Single(_http.Requests).Range!.ToString());
        Assert.Equal(_body, File.ReadAllBytes(_target));
    }

    [Fact]
    public async Task Starts_over_when_the_server_ignores_the_range()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_target)!);
        File.WriteAllBytes(Part, new byte[500]);
        _http.IgnoreRange = true;

        await _downloader.DownloadAsync(Url, _target, _body.Length, null);

        Assert.Equal(_body, File.ReadAllBytes(_target));
    }

    [Fact]
    public async Task An_already_complete_partial_file_is_accepted()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_target)!);
        File.WriteAllBytes(Part, _body);
        _http.Errors[Url] = HttpStatusCode.RequestedRangeNotSatisfiable;

        await _downloader.DownloadAsync(Url, _target, _body.Length, Sha(_body));

        Assert.Equal(_body, File.ReadAllBytes(_target));
    }

    [Fact]
    public async Task A_missing_file_says_so()
    {
        var e = await Assert.ThrowsAsync<ModelDownloadException>(() => _downloader.DownloadAsync("https://models.test/none.gguf", _target, 0, null));
        Assert.Equal("Model file not found (HTTP 404).", e.Message);
        Assert.False(e.Retryable);
    }

    [Fact]
    public async Task A_gated_model_asks_for_a_browser_download_and_server_errors_are_retryable()
    {
        _http.Errors[Url] = HttpStatusCode.Unauthorized;
        var gated = await Assert.ThrowsAsync<ModelDownloadException>(() => _downloader.DownloadAsync(Url, _target, 0, null));
        Assert.Equal("This model needs a sign-in to download (HTTP 401). Download it in a browser and use Import.", gated.Message);
        _http.Errors[Url] = HttpStatusCode.BadGateway;
        var server = await Assert.ThrowsAsync<ModelDownloadException>(() => _downloader.DownloadAsync(Url, _target, 0, null));
        Assert.Equal("Server error (HTTP 502).", server.Message);
        Assert.True(server.Retryable);
    }

    [Fact]
    public async Task A_file_of_the_wrong_size_is_thrown_away_instead_of_installed()
    {
        var e = await Assert.ThrowsAsync<ModelDownloadException>(() => _downloader.DownloadAsync(Url, _target, _body.Length + 10L, null));
        Assert.Contains("incomplete", e.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(_target));
        Assert.False(File.Exists(Part)); // a wrong file must not be resumed
    }

    [Fact]
    public async Task A_file_with_the_wrong_checksum_is_thrown_away_instead_of_installed()
    {
        var e = await Assert.ThrowsAsync<ModelDownloadException>(() => _downloader.DownloadAsync(Url, _target, _body.Length, new string('0', 64)));
        Assert.Equal("The tiny.gguf download is damaged (its checksum doesn't match). Try downloading it again.", e.Message);
        Assert.True(e.Retryable);
        Assert.False(File.Exists(_target));
        Assert.False(File.Exists(Part));
    }

    [Fact]
    public async Task A_dropped_connection_keeps_the_part_and_the_next_try_finishes_it()
    {
        _http.DropNextBodyAfter = 3 * 1024 * 1024;
        var e = await Assert.ThrowsAnyAsync<IOException>(() => _downloader.DownloadAsync(Url, _target, _body.Length, Sha(_body)));
        Assert.Contains("interrupted", ModelFileDownloader.Describe(e), StringComparison.Ordinal);
        Assert.True(new FileInfo(Part).Length > 0);

        await _downloader.DownloadAsync(Url, _target, _body.Length, Sha(_body));
        Assert.Equal(_body, File.ReadAllBytes(_target));
        Assert.NotNull(_http.Requests[^1].Range);
    }

    [Fact]
    public async Task Cancelling_stops_the_transfer_and_keeps_the_part_for_later()
    {
        using var cts = new CancellationTokenSource();
        var task = _downloader.DownloadAsync(Url, _target, _body.Length, null, (b, _) => { if (b > 0) cts.Cancel(); }, cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(File.Exists(_target));
        Assert.True(new FileInfo(Part).Length > 0);
    }

    [Fact]
    public void Failures_are_described_in_plain_words()
    {
        Assert.Equal("Model file not found (HTTP 404).", ModelFileDownloader.Describe(new ModelDownloadException("Model file not found (HTTP 404).")));
        var offline = ModelFileDownloader.Describe(new HttpRequestException(HttpRequestError.NameResolutionError, "Name or service not known (huggingface.co:443)"));
        Assert.Equal("No internet connection (couldn't reach huggingface.co). Connect and try again.", offline);
        var dropped = ModelFileDownloader.Describe(new IOException("Connection closed early (5 of 9 bytes)"));
        Assert.Equal("The download was interrupted (Connection closed early (5 of 9 bytes)). Try again - it picks up where it stopped.", dropped);
    }
}
