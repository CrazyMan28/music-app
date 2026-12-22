using MusicApp.Core.Library;
using MusicApp.Core.Online;
using MusicApp.Core.Playback;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;

namespace MusicApp.Presentation.Tests.Fakes;

/// <summary>Runs posted work at once, on the calling thread.</summary>
internal sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

internal sealed class FakePlayer : IPlaybackController
{
    public event EventHandler? Changed;
    public event EventHandler<string>? Error;

    public List<string> Calls { get; } = [];
    public string? LastError { get; private set; }

    public void RaiseError(string message)
    {
        LastError = message;
        Error?.Invoke(this, message);
    }

    public void PlayAt(int queueIndex) => Calls.Add($"PlayAt({queueIndex})");
    public NowPlaying? Current { get; set; }
    public IReadOnlyList<Song> Queue { get; private set; } = [];
    public int QueueIndex { get; private set; } = -1;
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }
    public double Volume { get => _volume; set { _volume = value; _beforeMute = null; } }
    private double _volume = 0.8;
    private double? _beforeMute;

    /// <summary>Like PlaybackController: remembers the volume it muted from.</summary>
    public void ToggleMute()
    {
        Calls.Add("ToggleMute");
        if (_volume > 0) { _beforeMute = _volume; _volume = 0; }
        else { _volume = _beforeMute is > 0 ? _beforeMute.Value : 0.5; _beforeMute = null; }
    }
    public TimeSpan? LastSeek { get; private set; }

    public void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    public void PlayQueue(IReadOnlyList<Song> songs, int startIndex)
    {
        Queue = songs;
        QueueIndex = startIndex;
        Calls.Add($"PlayQueue({songs.Count},{startIndex})");
    }

    public void PlayNext(Song song) => Calls.Add($"PlayNext({song.Id})");
    public void AddToQueue(Song song) => Calls.Add($"AddToQueue({song.Id})");
    public void TogglePlayPause() => Calls.Add("TogglePlayPause");
    public void Play() => Calls.Add("Play");
    public void Pause() => Calls.Add("Pause");
    public void Previous() => Calls.Add("Previous");
    public void Next() => Calls.Add("Next");
    public void Seek(TimeSpan position) { LastSeek = position; Calls.Add($"Seek({position.TotalSeconds})"); }
    public void Stop() => Calls.Add("Stop");
    public void Dispose() { }
}

internal sealed class FakeSettings(AppSettings? initial = null) : ISettingsStore
{
    public event EventHandler<AppSettings>? Changed;
    public AppSettings Current { get; private set; } = initial ?? new AppSettings();
    public int Saves { get; private set; }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current);
        Saves++;
        Changed?.Invoke(this, Current);
    }
}

internal sealed class FakeDiscord : IDiscordPresence
{
    public event EventHandler<DiscordStatus>? StatusChanged;
    public DiscordStatus Status { get; private set; } = new(DiscordState.Off);
    public int Connects { get; private set; }
    public int Disconnects { get; private set; }

    public void SetStatus(DiscordStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    public Task ConnectAsync(CancellationToken ct = default) { Connects++; return Task.CompletedTask; }
    public Task SetActivityAsync(ListeningActivity activity, CancellationToken ct = default) => Task.CompletedTask;
    public Task ClearActivityAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task DisconnectAsync() { Disconnects++; return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeSearch : IMusicSearch
{
    public Func<string, CancellationToken, Task<IReadOnlyList<SearchResult>>> Handler { get; set; } =
        (_, _) => Task.FromResult<IReadOnlyList<SearchResult>>([]);
    public List<string> Queries { get; } = [];

    public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        Queries.Add(query);
        return Handler(query, ct);
    }
}

internal sealed class FakeDownloads : IDownloadService
{
    private readonly Dictionary<string, TaskCompletionSource<Song>> _pending = [];

    public event EventHandler<DownloadProgress>? ProgressChanged;
    public IReadOnlyList<DownloadProgress> Active { get; set; } = [];

    public Task<Song> DownloadAsync(SearchResult result, long? addToPlaylistId = null, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<Song>();
        _pending[result.VideoId] = tcs;
        return tcs.Task;
    }

    public List<string> Cancelled { get; } = [];

    public void Cancel(string videoId)
    {
        Cancelled.Add(videoId);
        if (_pending.TryGetValue(videoId, out var tcs)) tcs.TrySetCanceled();
    }

    public bool IsPending(string videoId) => _pending.ContainsKey(videoId);
    public void Report(DownloadProgress progress) => ProgressChanged?.Invoke(this, progress);
    public void Complete(string videoId, Song song) => _pending[videoId].SetResult(song);
    public void Fail(string videoId, Exception error) => _pending[videoId].SetException(error);
}

internal sealed class FakeShell : IPlatformShell
{
    public List<string> Calls { get; } = [];
    public void OpenFolder(string path) => Calls.Add($"OpenFolder({path})");
    public void ShowInFolder(string filePath) => Calls.Add($"ShowInFolder({filePath})");
    public void OpenUri(string uri) => Calls.Add($"OpenUri({uri})");
}
