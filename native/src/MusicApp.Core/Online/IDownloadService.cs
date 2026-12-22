namespace MusicApp.Core.Online;

/// <summary>
/// Downloads the best audio-only stream of a video into <see cref="Platform.AppPaths.MusicDirectory"/>
/// as <c>&lt;videoId&gt;.&lt;ext&gt;</c> (the old app's naming), then adds it to the library.
/// Several downloads may run at once; each video id is downloaded at most once at a time.
/// </summary>
public interface IDownloadService
{
    event EventHandler<DownloadProgress>? ProgressChanged;
    IReadOnlyList<DownloadProgress> Active { get; }

    /// <summary>Starts (or joins) the download; completes when the song is in the library.</summary>
    /// <remarks>
    /// Cancelling <paramref name="ct"/> of the caller that started the download cancels it; a caller that
    /// joined only stops waiting. Throws <see cref="DownloadFailedException"/> when it fails and
    /// <see cref="OperationCanceledException"/> when it was cancelled.
    /// </remarks>
    Task<Library.Song> DownloadAsync(SearchResult result, long? addToPlaylistId = null, CancellationToken ct = default);

    /// <summary>Cancels the running download of <paramref name="videoId"/>, if any (the Cancel button).</summary>
    void Cancel(string videoId);
}

public sealed class DownloadFailedException(string message, Exception? inner = null) : Exception(message, inner);

public enum DownloadState { Queued, Downloading, Done, Failed, Cancelled }

/// <summary>Fraction is 0..1, or null while the size is unknown.</summary>
public sealed record DownloadProgress(string VideoId, string Title, DownloadState State, double? Fraction, string? Error);
