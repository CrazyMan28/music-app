using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace MusicApp.Core.Ai;

/// <summary>A download that can't succeed as asked. <see cref="Retryable"/> is false when trying again won't help.</summary>
public sealed class ModelDownloadException : Exception
{
    public ModelDownloadException() { }
    public ModelDownloadException(string message) : base(message) { }
    public ModelDownloadException(string message, Exception inner) : base(message, inner) { }
    public ModelDownloadException(string message, bool retryable) : base(message) => Retryable = retryable;
    public bool Retryable { get; }
}

/// <summary>
/// Downloads a model file (hundreds of MB to a few GB; ModelFileDownloader.kt). Bytes go to <c>&lt;target&gt;.part</c>
/// and resume with an HTTP Range request, so a dropped connection, an app restart or a retry doesn't start over.
/// <c>&lt;target&gt;.part.source</c> remembers which link (and ETag) the partial bytes came from: a part from another
/// link is started over, and a resume asks with If-Range so a file that changed on the server comes whole. A
/// connection that sends nothing for the stall timeout (default two minutes, like the old app's read timeout) fails
/// as an interrupted download with the part kept. The finished file must be the catalog size, start with the GGUF
/// magic and match the catalog SHA-256 before it is renamed into place; a wrong file is deleted rather than resumed.
/// Cancelling aborts the transfer and keeps the <c>.part</c>; callers that mean "throw it away" delete it.
/// </summary>
public partial class ModelFileDownloader(HttpClient http, TimeSpan? stallTimeout = null)
{
    public const string PartSuffix = ".part";
    public const string SourceSuffix = ".part.source";
    public static readonly TimeSpan DefaultStallTimeout = TimeSpan.FromMinutes(2);
    private const long ReportEveryBytes = 2L * 1024 * 1024;

    private readonly TimeSpan _stall = stallTimeout ?? DefaultStallTimeout;

    /// <summary>
    /// Downloads <paramref name="url"/> to <paramref name="target"/>. <paramref name="expectedBytes"/> &lt;= 0 means the
    /// size is unknown and not checked; a null <paramref name="sha256"/> skips the checksum. <paramref name="onProgress"/>
    /// gets (bytes so far, total or 0 if unknown) at the first bytes, every couple of MB and at the end.
    /// </summary>
    public virtual async Task DownloadAsync(string url, string target, long expectedBytes, string? sha256,
        Action<long, long>? onProgress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        var part = target + PartSuffix;
        var source = target + SourceSuffix;
        var saved = PartSource.Read(source);
        var existing = File.Exists(part) ? new FileInfo(part).Length : 0L;
        // Resume only bytes from this same link. A part with no record (the old app's) is kept only when the
        // checksum will catch a wrong file anyway.
        if (existing > 0 && !(saved?.Url == url || (saved is null && sha256 is not null)))
        {
            File.Delete(part);
            existing = 0;
        }

        await TransferAsync(url, part, source, existing, saved?.Url == url ? saved.ETag : null, expectedBytes, onProgress, ct).ConfigureAwait(false);

        var written = new FileInfo(part).Length;
        var name = Path.GetFileName(target);
        if (ModelFiles.SizeProblem(name, written, expectedBytes) is { } sizeProblem) Discard(part, source, sizeProblem, retryable: true);
        if (!await StartsWithGgufMagicAsync(part, ct).ConfigureAwait(false))
        {
            Discard(part, source, "The downloaded file isn't a GGUF model (the link may lead to a web page). Check the link and try again.", retryable: false);
        }
        if (sha256 is not null && !string.Equals(await HashAsync(part, ct).ConfigureAwait(false), sha256, StringComparison.OrdinalIgnoreCase))
        {
            Discard(part, source, $"The {name} download is damaged (its checksum doesn't match). Try downloading it again.", retryable: true);
        }
        try
        {
            File.Move(part, target, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModelDownloadException("Couldn't save the model file.", e);
        }
        File.Delete(source);
        onProgress?.Invoke(written, written);
    }

    /// <summary>A wrong file must not be resumed: delete it and its record, then fail.</summary>
    private static void Discard(string part, string source, string message, bool retryable)
    {
        File.Delete(part);
        File.Delete(source);
        throw new ModelDownloadException(message, retryable);
    }

    private async Task TransferAsync(string url, string part, string source, long existing, string? etag, long expectedBytes,
        Action<long, long>? onProgress, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existing, null);
            if (etag is not null && EntityTagHeaderValue.TryParse(etag, out var tag) && !tag.IsWeak)
                request.Headers.IfRange = new RangeConditionHeaderValue(tag);
        }
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(_stall);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0) return; // already complete
            if (!response.IsSuccessStatusCode)
            {
                throw new ModelDownloadException(code switch
                {
                    401 or 403 => $"This model needs a sign-in to download (HTTP {code}). Download it in a browser and use Import.",
                    404 => "Model file not found (HTTP 404).",
                    _ => $"Server error (HTTP {code}).",
                }, retryable: code >= 500);
            }
            var resumed = response.StatusCode == HttpStatusCode.PartialContent;
            if (!resumed) PartSource.Write(source, new PartSource(url, response.Headers.ETag?.ToString()));
            var startAt = resumed ? existing : 0L;
            var total = response.Content.Headers.ContentLength is > 0 and var length ? length + startAt : Math.Max(expectedBytes, 0);
            var written = startAt;
            var lastReport = -ReportEveryBytes; // report the first bytes at once: the UI shows the download started

            var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true);
            await using (output.ConfigureAwait(false))
            {
                var input = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                await using (input.ConfigureAwait(false))
                {
                    var buffer = new byte[256 * 1024];
                    while (true)
                    {
                        stall.CancelAfter(_stall); // the timer restarts with every read
                        var read = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                        if (read == 0) break;
                        await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        written += read;
                        if (written - lastReport >= ReportEveryBytes)
                        {
                            lastReport = written;
                            onProgress?.Invoke(written, total);
                        }
                    }
                }
            }
            if (total > 0 && written < total) throw new IOException($"Connection closed early ({written} of {total} bytes)");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"no data for {_stall.TotalSeconds:0.#} seconds");
        }
    }

    private static async Task<bool> StartsWithGgufMagicAsync(string path, CancellationToken ct)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            var magic = new byte[4];
            return await stream.ReadAtLeastAsync(magic, 4, throwOnEndOfStream: false, ct).ConfigureAwait(false) == 4 && magic.AsSpan().SequenceEqual("GGUF"u8);
        }
    }

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        }
    }

    /// <summary>What to show for a failed download: our own messages as they are, network errors in plain words.</summary>
    public static string Describe(Exception e) => e switch
    {
        ModelDownloadException => e.Message,
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } =>
            $"No internet connection (couldn't reach {HostIn(e.Message) ?? "the server"}). Connect and try again.",
        IOException or HttpRequestException =>
            $"The download was interrupted ({(string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message)}). Try again - it picks up where it stopped.",
        _ => string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message,
    };

    /// <summary>.NET names the host at the end of a DNS failure: "Name or service not known (huggingface.co:443)".</summary>
    private static string? HostIn(string message) => HostSuffix().Match(message) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"\(([^():\s]+)(?::\d+)?\)\s*$")]
    private static partial Regex HostSuffix();
}

/// <summary>Where a <c>.part</c> file's bytes came from.</summary>
internal sealed record PartSource(string Url, string? ETag)
{
    public static PartSource? Read(string path)
    {
        try
        {
            return File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<PartSource>(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public static void Write(string path, PartSource source) => File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(source));
}
