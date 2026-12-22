using MusicApp.Core.Library;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Online;

public sealed class DownloadService : IDownloadService, IDisposable
{
    public const long DefaultChunkSize = 9_898_989;
    public const int DefaultMaxConcurrent = 3;

    public DownloadService(AppPaths paths, IAudioStreamResolver resolver, ILibraryStore library, HttpMessageHandler? handler = null, int maxConcurrent = DefaultMaxConcurrent, long chunkSize = DefaultChunkSize)
    {
        _ = (paths, resolver, library, handler, maxConcurrent, chunkSize);
    }

    public event EventHandler<DownloadProgress>? ProgressChanged;
    public IReadOnlyList<DownloadProgress> Active => throw new NotImplementedException();
    public Task<Song> DownloadAsync(SearchResult result, long? addToPlaylistId = null, CancellationToken ct = default) => throw new NotImplementedException(ProgressChanged?.ToString());
    public void Cancel(string videoId) => throw new NotImplementedException();
    public void Dispose() { }
}
