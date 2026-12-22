using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace MusicApp.Linux.Ui;

/// <summary>
/// Song covers (YouTube thumbnails), downloaded once into <c>~/.cache/musicapp/art</c> and kept as files: the
/// player bar, the mini player and MPRIS (as a file:// URL the desktop shows at once) use the same copy.
/// Thread-safe; requests for the same URL at the same time share one download.
/// </summary>
public sealed class ArtworkCache(string directory, HttpClient http)
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _running = new();

    /// <summary>~/.cache/musicapp/art (XDG_CACHE_HOME respected).</summary>
    public static string DefaultDirectory()
    {
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(cache) || !Path.IsPathRooted(cache))
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.Combine(cache, "musicapp", "art");
    }

    /// <summary>The file for <paramref name="url"/> if it is already here, else null. Never downloads.</summary>
    public string? Cached(string url)
    {
        if (LocalFile(url) is { } local) return File.Exists(local) ? local : null;
        var file = FileFor(url);
        return File.Exists(file) ? file : null;
    }

    /// <summary>The cover as a local file, downloading it the first time; null when it can't be had.</summary>
    public Task<string?> GetAsync(string url, CancellationToken ct = default)
    {
        if (Cached(url) is { } cached) return Task.FromResult<string?>(cached);
        if (LocalFile(url) is not null) return Task.FromResult<string?>(null);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return Task.FromResult<string?>(null);
        var lazy = _running.GetOrAdd(url, u => new Lazy<Task<string?>>(() => DownloadAsync(uri, FileFor(u), ct)));
        return Await(url, lazy);
    }

    private async Task<string?> Await(string url, Lazy<Task<string?>> lazy)
    {
        try
        {
            return await lazy.Value.ConfigureAwait(false);
        }
        finally
        {
            _running.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(url, lazy));
        }
    }

    private async Task<string?> DownloadAsync(Uri uri, string file, CancellationToken ct)
    {
        var temp = file + ".part";
        try
        {
            Directory.CreateDirectory(directory);
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > MaxBytes || !LooksLikeImage(bytes)) return null;
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            try { File.Delete(temp); } catch (IOException) { }
            return null;
        }
    }

    /// <summary>JPEG, PNG, WebP or GIF by their first bytes (a captive portal's HTML is not a cover).</summary>
    private static bool LooksLikeImage(byte[] b) =>
        (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        || (b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G')
        || (b.Length > 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[8] == (byte)'W' && b[9] == (byte)'E')
        || (b.Length > 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F');

    private static string? LocalFile(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : null;

    private string FileFor(string url)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32];
        return Path.Combine(directory, hash + ".img");
    }
}
