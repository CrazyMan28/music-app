using MusicApp.Core.Library;
using MusicApp.Core.Online;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Records started downloads; each stays pending until the test completes or fails it.</summary>
public sealed class FakeDownloads : IDownloadService
{
    private readonly Lock _gate = new();
    public List<(SearchResult Result, long? PlaylistId)> Started { get; } = [];
    public Dictionary<string, TaskCompletionSource<Song>> Pending { get; } = new();

    public event EventHandler<DownloadProgress>? ProgressChanged { add { } remove { } }
    public IReadOnlyList<DownloadProgress> Active => [];

    public Task<Song> DownloadAsync(SearchResult result, long? addToPlaylistId = null, CancellationToken ct = default)
    {
        lock (_gate)
        {
            Started.Add((result, addToPlaylistId));
            var tcs = new TaskCompletionSource<Song>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[result.VideoId] = tcs;
            return tcs.Task;
        }
    }

    public void Cancel(string videoId) { }
}
