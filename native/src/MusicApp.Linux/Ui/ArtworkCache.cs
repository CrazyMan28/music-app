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

    /// <summary>What <see cref="Trim"/> keeps at startup by default: plenty for a large library's covers.</summary>
    public const long DefaultMaxBytes = 200L * 1024 * 1024;
    public const int DefaultMaxFiles = 4000;

    /// <summary>
    /// Keeps the cache within <paramref name="maxBytes"/> and <paramref name="maxFiles"/>, dropping the covers
    /// used least recently first (serving a cover marks it used), and leftovers of interrupted downloads.
    /// </summary>
    public static void Trim(string directory, long maxBytes, int maxFiles)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            var dir = new DirectoryInfo(directory);
            foreach (var part in dir.EnumerateFiles("*.part")) Delete(part);
            long total = 0;
            var kept = 0;
            foreach (var file in dir.EnumerateFiles("*.img").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                if (kept < maxFiles && total + file.Length <= maxBytes)
                {
                    kept++;
                    total += file.Length;
                }
                else Delete(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.AppLog.Warn("Could not trim the cover cache", e);
        }
    }

    private static void Delete(FileInfo file)
    {
        try
        {
            file.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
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
        if (Cached(url) is { } cached)
        {
            if (LocalFile(url) is null) Touch(cached);
            return Task.FromResult<string?>(cached);
        }
        if (LocalFile(url) is not null) return Task.FromResult<string?>(null);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return Task.FromResult<string?>(null);
        var lazy = _running.GetOrAdd(url, u => new Lazy<Task<string?>>(() => DownloadAsync(uri, FileFor(u), ct)));
        return Await(url, lazy);
    }

    /// <summary>Marks a cover as used, so <see cref="Trim"/> keeps it.</summary>
    private static void Touch(string file)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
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
            var bytes = await FetchAsync(uri, ct).ConfigureAwait(false);
            if (bytes is not null && IsWebP(bytes) && JpegFallback(uri.OriginalString) is { } jpeg)
                bytes = await FetchAsync(new Uri(jpeg), ct).ConfigureAwait(false) ?? bytes;
            if (bytes is null) return null;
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

    /// <summary>
    /// YouTube serves many thumbnails as WebP, which GTK reads only with an extra gdk-pixbuf loader (and some MPRIS
    /// hosts not at all); <c>hqdefault.jpg</c> is always a JPEG. Null for anything else or when already that file.
    /// </summary>
    public static string? JpegFallback(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Host.EndsWith("ytimg.com", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts[0] is not ("vi" or "vi_webp")) return null;
        var fallback = $"https://i.ytimg.com/vi/{parts[1]}/hqdefault.jpg";
        return fallback == url ? null : fallback;
    }

    private async Task<byte[]?> FetchAsync(Uri uri, CancellationToken ct)
    {
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes) return null;
        // Read at most one byte past the limit: a server that never stops sending is cut off.
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (buffer.Length <= MaxBytes)
        {
            var n = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, MaxBytes + 1 - buffer.Length)), ct).ConfigureAwait(false);
            if (n == 0) break;
            buffer.Write(chunk, 0, n);
        }
        if (buffer.Length == 0 || buffer.Length > MaxBytes) return null;
        var bytes = buffer.ToArray();
        return LooksLikeImage(bytes) ? bytes : null;
    }

    private static bool IsWebP(byte[] b) => b.Length > 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[8] == (byte)'W' && b[9] == (byte)'E';

    /// <summary>JPEG, PNG, WebP or GIF by their first bytes (a captive portal's HTML is not a cover).</summary>
    private static bool LooksLikeImage(byte[] b) =>
        (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        || (b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G')
        || IsWebP(b)
        || (b.Length > 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F');

    private static string? LocalFile(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : null;

    private string FileFor(string url)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32];
        return Path.Combine(directory, hash + ".img");
    }
}
