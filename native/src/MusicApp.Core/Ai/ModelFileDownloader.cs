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
/// The finished file is checked against the catalog size and SHA-256 before it is renamed into place; a wrong
/// file is deleted rather than resumed. Cancelling aborts the transfer and keeps the <c>.part</c>; callers that
/// mean "throw it away" delete it.
/// </summary>
public partial class ModelFileDownloader(HttpClient http, TimeSpan? stallTimeout = null)
{
    public const string PartSuffix = ".part";
    internal TimeSpan? StallTimeoutForTests => stallTimeout;
    private const long ReportEveryBytes = 2L * 1024 * 1024;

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
        var existing = File.Exists(part) ? new FileInfo(part).Length : 0L;

        await TransferAsync(url, part, existing, expectedBytes, onProgress, ct).ConfigureAwait(false);

        var written = new FileInfo(part).Length;
        var name = Path.GetFileName(target);
        if (ModelFiles.SizeProblem(name, written, expectedBytes) is { } sizeProblem)
        {
            File.Delete(part); // a wrong file must not be resumed
            throw new ModelDownloadException(sizeProblem, retryable: true);
        }
        if (sha256 is not null && !string.Equals(await HashAsync(part, ct).ConfigureAwait(false), sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new ModelDownloadException($"The {name} download is damaged (its checksum doesn't match). Try downloading it again.", retryable: true);
        }
        try
        {
            File.Move(part, target, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModelDownloadException("Couldn't save the model file.", e);
        }
        onProgress?.Invoke(written, written);
    }

    private async Task TransferAsync(string url, string part, long existing, long expectedBytes, Action<long, long>? onProgress, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0) request.Headers.Range = new RangeHeaderValue(existing, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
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
        var startAt = resumed ? existing : 0L;
        var total = response.Content.Headers.ContentLength is > 0 and var length ? length + startAt : Math.Max(expectedBytes, 0);
        var written = startAt;
        var lastReport = -ReportEveryBytes; // report the first bytes at once: the UI shows the download started

        var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true);
        await using (output.ConfigureAwait(false))
        {
            var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (input.ConfigureAwait(false))
            {
                var buffer = new byte[256 * 1024];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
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
