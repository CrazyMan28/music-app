using MusicApp.Core.Library;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Online;

/// <summary>
/// Downloads songs like the old PC app (shared/src/desktopMain/.../DesktopDownloadRepository.kt): the
/// best audio-only stream goes to <c>&lt;MusicDirectory&gt;/&lt;videoId&gt;.&lt;ext&gt;</c>, a video already in the
/// library is reused (and still added to the playlist), at most <see cref="DefaultMaxConcurrent"/> run at
/// once. The file is written as <c>.part</c> and renamed when complete, so a crash or cancel never leaves a
/// half song behind. Streams are requested the way YoutubeExplode's own downloader does (MediaStream): range=
/// query segments unless the URL says ratebypass=yes, its browser headers, retries for 5xx and broken connections.
/// </summary>
public sealed class DownloadService : IDownloadService, IAsyncDisposable
{
    /// <summary>Just under 10 MB, the chunk YouTube serves at full speed.</summary>
    public const long DefaultChunkSize = 9_898_989;
    public const int DefaultMaxConcurrent = 3;
    /// <summary>The browser YoutubeExplode presents itself as (YoutubeHttpHandler); the stream URLs were resolved with it.</summary>
    public const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/89.0.4389.114 Safari/537.36";
    /// <summary>Attempts after the first, for a 5xx answer or a broken connection (YoutubeExplode: 5).</summary>
    public const int MaxRetries = 5;
    /// <summary>A part file this old belongs to no running download: a crash left it.</summary>
    public static readonly TimeSpan StalePartAge = TimeSpan.FromDays(1);
    /// <summary>How long <see cref="DisposeAsync"/> waits for cancelled downloads to stop.</summary>
    public static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(3);

    private readonly AppPaths _paths;
    private readonly IAudioStreamResolver _resolver;
    private readonly ILibraryStore _library;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _slots;
    private readonly long _chunkSize;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Job> _jobs = [];
    private readonly HashSet<string> _liveParts = [];
    private bool _disposed;

    private sealed class Job(string videoId, CancellationTokenSource cts, DownloadProgress progress)
    {
        public string VideoId { get; } = videoId;
        public CancellationTokenSource Cts { get; } = cts;
        public DownloadProgress Progress { get; set; } = progress;
        public Task<Song> Task { get; set; } = null!;
        /// <summary>A newer download of the same video replaced this cancelled one: its late reports are dropped.</summary>
        public bool Superseded { get; set; }
    }

    /// <param name="handler">The HTTP handler to download with (tests pass a fake); null uses a normal one.</param>
    public DownloadService(AppPaths paths, IAudioStreamResolver resolver, ILibraryStore library, HttpMessageHandler? handler = null,
        int maxConcurrent = DefaultMaxConcurrent, long chunkSize = DefaultChunkSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrent, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 1);
        _paths = paths;
        _resolver = resolver;
        _library = library;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _slots = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        _chunkSize = chunkSize;
        DeleteStaleParts();
    }

    /// <summary>Removes part files a crash left in the music folder (a running download keeps its file fresh).</summary>
    private void DeleteStaleParts()
    {
        try
        {
            if (!Directory.Exists(_paths.MusicDirectory)) return;
            var cutoff = DateTime.UtcNow - StalePartAge;
            foreach (var part in Directory.EnumerateFiles(_paths.MusicDirectory, "*.part"))
            {
                if (File.GetLastWriteTimeUtc(part) < cutoff) DeleteQuietly(part);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Tidying up is best effort.
        }
    }

    public event EventHandler<DownloadProgress>? ProgressChanged;

    public IReadOnlyList<DownloadProgress> Active
    {
        get
        {
            lock (_gate) return _jobs.Values.Select(j => j.Progress).Where(p => p.State is DownloadState.Queued or DownloadState.Downloading).ToList();
        }
    }

    public async Task<Song> DownloadAsync(SearchResult result, long? addToPlaylistId = null, CancellationToken ct = default)
    {
        Job job;
        bool joined;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            // A cancelled job may still be winding down: start a new one instead of joining its cancellation.
            joined = _jobs.TryGetValue(result.VideoId, out job!) && !job.Cts.IsCancellationRequested;
            if (!joined)
            {
                if (job is not null) job.Superseded = true;
                job = new Job(result.VideoId, CancellationTokenSource.CreateLinkedTokenSource(ct),
                    new DownloadProgress(result.VideoId, result.Title, DownloadState.Queued, null, null));
                _jobs[result.VideoId] = job;
                var started = job;
                job.Task = Task.Run(() => RunAsync(started, result), CancellationToken.None);
            }
        }

        // The starter's token is linked into the job, so it waits for the clean-up; a joiner only stops waiting.
        var song = joined ? await job.Task.WaitAsync(ct).ConfigureAwait(false) : await job.Task.ConfigureAwait(false);
        if (addToPlaylistId is { } playlistId) await _library.AddToPlaylistAsync(playlistId, song.Id, ct).ConfigureAwait(false);
        return song;
    }

    public void Cancel(string videoId)
    {
        Job? job;
        lock (_gate) _jobs.TryGetValue(videoId, out job);
        try { job?.Cts.Cancel(); } catch (ObjectDisposedException) { /* finished meanwhile */ }
    }

    private async Task<Song> RunAsync(Job job, SearchResult result)
    {
        var token = job.Cts.Token;
        string? partFile = null;
        try
        {
            Report(job, DownloadState.Queued, null);
            var existing = await _library.FindByVideoIdAsync(result.VideoId, token).ConfigureAwait(false);
            if (existing is not null)
            {
                Report(job, DownloadState.Done, 1.0);
                return existing;
            }

            await _slots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ResolvedAudioStream stream;
                try
                {
                    stream = await _resolver.ResolveAsync(result.VideoId, result.Title, result.Artist, token).ConfigureAwait(false);
                }
                catch (AudioStreamUnavailableException e)
                {
                    throw new DownloadFailedException(e.Message, e);
                }

                Directory.CreateDirectory(_paths.MusicDirectory);
                var finalFile = Path.Combine(_paths.MusicDirectory, $"{result.VideoId}.{stream.FileExtension}");
                // Unique per job: a cancelled download of the same video may still be cleaning up its own.
                partFile = Path.Combine(_paths.MusicDirectory, $"{result.VideoId}.{Guid.NewGuid():N}.part");
                lock (_gate) _liveParts.Add(partFile);
                await DownloadToFileAsync(job, stream, partFile, token).ConfigureAwait(false);
                File.Move(partFile, finalFile, overwrite: true);
                lock (_gate) _liveParts.Remove(partFile);
                partFile = null;
                DeleteLeftoverParts(result.VideoId);

                var song = await _library.AddSongAsync(new NewSong(
                    result.Title, result.Artist, result.VideoId, finalFile,
                    (long)(result.Duration?.TotalMilliseconds ?? 0), result.ThumbnailUrl), CancellationToken.None).ConfigureAwait(false);
                Report(job, DownloadState.Done, 1.0);
                return song;
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            DeleteQuietly(partFile);
            Report(job, DownloadState.Cancelled, null);
            throw;
        }
        catch (DownloadFailedException e)
        {
            DeleteQuietly(partFile);
            Report(job, DownloadState.Failed, null, e.Message);
            throw;
        }
        catch (Exception e)
        {
            DeleteQuietly(partFile);
            var message = $"Download failed: {e.Message}";
            Report(job, DownloadState.Failed, null, message);
            throw new DownloadFailedException(message, e);
        }
        finally
        {
            lock (_gate)
            {
                if (_jobs.TryGetValue(job.VideoId, out var current) && current == job) _jobs.Remove(job.VideoId);
                if (partFile is not null) _liveParts.Remove(partFile);
            }
            job.Cts.Dispose();
        }
    }

    private async Task DownloadToFileAsync(Job job, ResolvedAudioStream stream, string partFile, CancellationToken ct)
    {
        var file = new FileStream(partFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await using var _ = file.ConfigureAwait(false);
        var total = stream.Size is > 0 ? stream.Size : null;
        long written = 0;
        double? lastFraction = total is null ? null : 0.0;
        Report(job, DownloadState.Downloading, lastFraction);

        void Progress()
        {
            if (total is null) return;
            var fraction = Math.Clamp((double)written / total.Value, 0, 1);
            if (fraction - lastFraction < 0.01 && fraction < 1) return;
            lastFraction = fraction;
            Report(job, DownloadState.Downloading, fraction);
        }

        if (total is null)
        {
            using var response = await SendAsync(stream.Url, ct).ConfigureAwait(false);
            total = response.Content.Headers.ContentLength is > 0 and var length ? length : null;
            await CopyAsync(response, file, n => { written += n; Progress(); }, ct).ConfigureAwait(false);
            return;
        }

        // Like YoutubeExplode's MediaStream: a stream YouTube doesn't throttle (ratebypass=yes) is one request,
        // any other is fetched in segments, each asked for with a range= query parameter.
        var segment = IsThrottled(stream.Url) ? _chunkSize : total.Value;
        while (written < total)
        {
            var before = written;
            var to = Math.Min(written + segment, total.Value) - 1;
            for (var retries = MaxRetries; ; retries--)
            {
                try
                {
                    using var response = await SendAsync(SegmentUrl(stream.Url, written, to), ct).ConfigureAwait(false);
                    await CopyAsync(response, file, n => { written += n; Progress(); }, ct).ConfigureAwait(false);
                    break;
                }
                catch (Exception e) when (e is HttpRequestException or BrokenStreamException && retries > 0 && !ct.IsCancellationRequested)
                {
                    // The connection broke: ask again for the rest of this segment.
                    if (written > to) break;
                }
                catch (BrokenStreamException e)
                {
                    throw new DownloadFailedException($"Download failed: {e.InnerException!.Message}", e.InnerException);
                }
            }
            // A server that ignores range= sends the whole file: fine as the first answer, not later.
            if (written > total) throw new DownloadFailedException("Download failed: the server restarted the audio stream.");
            if (written == before) throw new DownloadFailedException("Download failed: the audio stream ended early.");
        }
    }

    /// <summary>YoutubeExplode's StreamInfoExtensions.IsThrottled.</summary>
    private static bool IsThrottled(string url) =>
        !string.Equals(QueryValue(url, "ratebypass"), "yes", StringComparison.OrdinalIgnoreCase);

    /// <summary>YoutubeExplode's MediaStream.GetSegmentUrl: the stream URL with range=from-to.</summary>
    private static string SegmentUrl(string url, long from, long to) => WithQuery(url, "range", $"{from}-{to}");

    private static string? QueryValue(string url, string key)
    {
        var q = url.IndexOf('?');
        if (q < 0) return null;
        foreach (var pair in url[(q + 1)..].Split('&'))
        {
            var eq = pair.IndexOf('=');
            var name = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            if (string.Equals(name, key, StringComparison.Ordinal)) return eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }

    /// <summary>Sets <paramref name="key"/> to <paramref name="value"/> (YoutubeExplode's UrlEx.SetQueryParameter).</summary>
    private static string WithQuery(string url, string key, string value)
    {
        var q = url.IndexOf('?');
        var path = q < 0 ? url : url[..q];
        var kept = q < 0 ? [] : url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !string.Equals(Uri.UnescapeDataString(p.Split('=')[0]), key, StringComparison.Ordinal));
        return path + "?" + string.Join("&", kept.Append($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}"));
    }

    /// <summary>
    /// One GET with the headers YoutubeExplode's YoutubeHttpHandler adds (the stream URL was resolved by a
    /// client presenting itself so), retrying a 5xx answer up to <see cref="MaxRetries"/> times like it does.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct)
    {
        if (QueryValue(url, "hl") is null) url = WithQuery(url, "hl", "en");
        for (var retries = MaxRetries; ; retries--)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation("Origin", $"{request.RequestUri!.Scheme}://{request.RequestUri.Host}");
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;
            var code = (int)response.StatusCode;
            response.Dispose();
            if (code >= 500 && retries > 0) continue;
            throw new DownloadFailedException($"Download failed: HTTP {code} downloading audio stream");
        }
    }

    /// <summary>The response body broke off (a reset connection), as opposed to a problem writing the file.</summary>
    private sealed class BrokenStreamException(IOException inner) : Exception(inner.Message, inner);

    private static async Task<long> CopyAsync(HttpResponseMessage response, Stream file, Action<int> onWritten, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var _ = body.ConfigureAwait(false);
        var buffer = new byte[81920];
        long copied = 0;
        while (true)
        {
            int read;
            try
            {
                read = await body.ReadAsync(buffer, ct).ConfigureAwait(false);
            }
            catch (IOException e)
            {
                throw new BrokenStreamException(e);
            }
            if (read == 0) return copied;
            await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            copied += read;
            onWritten(read);
        }
    }

    private void Report(Job job, DownloadState state, double? fraction, string? error = null)
    {
        DownloadProgress progress;
        lock (_gate)
        {
            progress = job.Progress with { State = state, Fraction = fraction, Error = error };
            job.Progress = progress;
            if (job.Superseded) return;
        }
        ProgressChanged?.Invoke(this, progress);
    }

    /// <summary>Part files of this video left by a crash (no running download owns them).</summary>
    private void DeleteLeftoverParts(string videoId)
    {
        string[] parts;
        try
        {
            parts = Directory.GetFiles(_paths.MusicDirectory, $"{videoId}.*.part");
        }
        catch (IOException)
        {
            return;
        }
        foreach (var part in parts)
        {
            bool live;
            lock (_gate) live = _liveParts.Contains(part);
            if (!live) DeleteQuietly(part);
        }
    }

    private static void DeleteQuietly(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Cancels every running download and waits (at most <see cref="DisposeWait"/>) for each to delete its
    /// part file and stop, so nothing touches the library after the app closes it.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        List<Job> jobs;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            jobs = _jobs.Values.ToList();
        }
        foreach (var job in jobs)
        {
            try { job.Cts.Cancel(); } catch (ObjectDisposedException) { /* finished meanwhile */ }
        }
        try
        {
            await Task.WhenAll(jobs.Select(j => j.Task)).WaitAsync(DisposeWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A download stuck in the network: give up on it rather than hold up the exit.
        }
        catch (Exception)
        {
            // Cancelled or failed, as expected: each job has cleaned up.
        }
        _http.Dispose();
    }
}
