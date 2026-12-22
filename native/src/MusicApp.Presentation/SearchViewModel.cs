using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Library;
using MusicApp.Core.Online;
using MusicApp.Core.Playback;

namespace MusicApp.Presentation;

/// <summary>
/// The Search screen: YouTube results with a Download button each, songs already in the library marked,
/// and the download queue (<see cref="Downloads"/>) for the queue flyout.
/// </summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly IMusicSearch _search;
    private readonly IDownloadService _downloads;
    private readonly ILibraryStore _library;
    private readonly IPlaybackController _player;
    private readonly IUiDispatcher _ui;
    private CancellationTokenSource? _searchCts;

    public SearchViewModel(IMusicSearch search, IDownloadService downloads, ILibraryStore library, IPlaybackController player, IUiDispatcher ui)
    {
        _search = search;
        _downloads = downloads;
        _library = library;
        _player = player;
        _ui = ui;
        Downloads.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasDownloads));
        foreach (var progress in _downloads.Active) OnProgress(progress);
        _downloads.ProgressChanged += (_, progress) => _ui.Post(() => OnProgress(progress));
    }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoResults), nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    public partial bool HasResults { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    public partial bool HasSearched { get; private set; }

    /// <summary>A search finished without error and found nothing.</summary>
    public bool ShowNoResults => HasSearched && !IsSearching && !HasResults && ErrorMessage is null;

    public ObservableCollection<SearchResultItem> Results { get; } = [];

    /// <summary>Every download this session (newest last), for the download queue flyout.</summary>
    public ObservableCollection<DownloadItem> Downloads { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveDownloads))]
    public partial int ActiveDownloadCount { get; private set; }

    public bool HasActiveDownloads => ActiveDownloadCount > 0;

    public bool HasDownloads => Downloads.Count > 0;

    [RelayCommand]
    public async Task SearchAsync()
    {
        var query = Query.Trim();
        if (query.Length == 0) return;

        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        var ct = cts.Token;
        IsSearching = true;
        ErrorMessage = null;
        try
        {
            var found = await Task.Run(async () =>
            {
                var results = await _search.SearchAsync(query, ct).ConfigureAwait(false);
                var rows = new List<(SearchResult Result, Song? Song)>(results.Count);
                foreach (var result in results)
                {
                    rows.Add((result, await _library.FindByVideoIdAsync(result.VideoId, ct).ConfigureAwait(false)));
                }
                return rows;
            }, ct).ConfigureAwait(false);

            await _ui.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                Results.Clear();
                foreach (var (result, song) in found)
                {
                    var item = new SearchResultItem(result, song);
                    var active = Downloads.LastOrDefault(d => d.VideoId == result.VideoId);
                    if (song is null && active is not null) item.Apply(active.Progress);
                    Results.Add(item);
                }
                HasResults = Results.Count > 0;
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() =>
            {
                Results.Clear();
                HasResults = false;
                ErrorMessage = $"Search failed: {ex.Message}";
            });
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                if (ReferenceEquals(_searchCts, cts))
                {
                    IsSearching = false;
                    HasSearched = true;
                }
            });
        }
    }

    /// <summary>Downloads the result into the library. Failures show on the row, which can then be retried.</summary>
    public async Task DownloadAsync(SearchResultItem item)
    {
        if (!item.CanDownload) return;
        item.MarkQueued();
        try
        {
            var song = await _downloads.DownloadAsync(item.Result).ConfigureAwait(false);
            await _ui.InvokeAsync(() => item.MarkDownloaded(song)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _ui.InvokeAsync(item.MarkNotDownloaded).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => item.MarkFailed(ex.Message)).ConfigureAwait(false);
        }
    }

    /// <summary>Stops a queued or running download; the row can be downloaded again.</summary>
    public void Cancel(SearchResultItem item)
    {
        if (item.CanCancel) _downloads.Cancel(item.VideoId);
    }

    /// <summary>Plays a result that is already in the library.</summary>
    public void Play(SearchResultItem item)
    {
        if (item.LocalSong is { } song) _player.PlayQueue([song], 0);
    }

    [RelayCommand]
    private void ClearFinishedDownloads()
    {
        for (var i = Downloads.Count - 1; i >= 0; i--)
        {
            if (!Downloads[i].IsActive) Downloads.RemoveAt(i);
        }
    }

    private void OnProgress(DownloadProgress progress)
    {
        var row = Downloads.LastOrDefault(d => d.VideoId == progress.VideoId && d.IsActive)
                  ?? Downloads.LastOrDefault(d => d.VideoId == progress.VideoId);
        if (row is null || (!row.IsActive && IsActiveState(progress.State)))
        {
            row = new DownloadItem(progress);
            Downloads.Add(row);
        }
        else
        {
            row.Apply(progress);
        }

        foreach (var item in Results)
        {
            if (item.VideoId == progress.VideoId) item.Apply(progress);
        }
        ActiveDownloadCount = Downloads.Count(d => d.IsActive);
    }

    internal static bool IsActiveState(DownloadState state) => state is DownloadState.Queued or DownloadState.Downloading;
}

public enum ResultState { NotDownloaded, Queued, Downloading, Downloaded, Failed }

/// <summary>One search result row.</summary>
public sealed partial class SearchResultItem : ObservableObject
{
    public SearchResultItem(SearchResult result, Song? localSong)
    {
        Result = result;
        LocalSong = localSong;
        State = localSong is null ? ResultState.NotDownloaded : ResultState.Downloaded;
    }

    public SearchResult Result { get; }
    public string VideoId => Result.VideoId;
    /// <summary>The cleaned title ("Song", not "Artist - Song (Official Video)").</summary>
    public string Title => Result.DisplayTitle;
    public string Artist => Result.Artist;
    public string? ThumbnailUrl => Result.ThumbnailUrl;
    public string DurationText => Result.Duration is { } d ? Format.Duration(d) : "";

    /// <summary>The library song, once downloaded.</summary>
    public Song? LocalSong { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload), nameof(IsDownloaded), nameof(IsBusy), nameof(CanCancel), nameof(StatusText))]
    public partial ResultState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial double ProgressPercent { get; private set; }

    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Error { get; private set; }

    public bool CanDownload => State is ResultState.NotDownloaded or ResultState.Failed;
    public bool IsDownloaded => State == ResultState.Downloaded;
    public bool IsBusy => State is ResultState.Queued or ResultState.Downloading;
    public bool CanCancel => IsBusy;

    public string StatusText => State switch
    {
        ResultState.Queued => "Waiting…",
        ResultState.Downloading => IsProgressIndeterminate ? "Downloading…" : $"Downloading {ProgressPercent:0}%",
        ResultState.Downloaded => "In your library",
        ResultState.Failed => $"Download failed: {Error}",
        _ => "",
    };

    internal void MarkQueued()
    {
        Error = null;
        IsProgressIndeterminate = true;
        ProgressPercent = 0;
        State = ResultState.Queued;
    }

    internal void MarkDownloaded(Song song)
    {
        LocalSong = song;
        State = ResultState.Downloaded;
    }

    internal void MarkNotDownloaded() => State = ResultState.NotDownloaded;

    internal void MarkFailed(string error)
    {
        Error = error;
        State = ResultState.Failed;
    }

    internal void Apply(DownloadProgress progress)
    {
        if (State == ResultState.Downloaded) return;
        IsProgressIndeterminate = progress.Fraction is null;
        ProgressPercent = Math.Clamp(progress.Fraction ?? 0, 0, 1) * 100;
        switch (progress.State)
        {
            case DownloadState.Queued: State = ResultState.Queued; break;
            case DownloadState.Downloading: State = ResultState.Downloading; break;
            case DownloadState.Done: State = ResultState.Downloaded; break;
            case DownloadState.Failed: MarkFailed(progress.Error ?? "unknown error"); break;
            case DownloadState.Cancelled: State = ResultState.NotDownloaded; break;
        }
    }
}

/// <summary>One row of the download queue flyout.</summary>
public sealed partial class DownloadItem : ObservableObject
{
    public DownloadItem(DownloadProgress progress)
    {
        VideoId = progress.VideoId;
        Apply(progress);
    }

    public string VideoId { get; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(StatusText))]
    public partial DownloadState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial double ProgressPercent { get; private set; }

    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; private set; }

    public DownloadProgress Progress { get; private set; } = null!;

    public bool IsActive => SearchViewModel.IsActiveState(State);

    public string StatusText => State switch
    {
        DownloadState.Queued => "Waiting…",
        DownloadState.Downloading => IsProgressIndeterminate ? "Downloading…" : $"{ProgressPercent:0}%",
        DownloadState.Done => "Done",
        DownloadState.Failed => $"Failed: {Progress.Error}",
        DownloadState.Cancelled => "Cancelled",
        _ => "",
    };

    internal void Apply(DownloadProgress progress)
    {
        Progress = progress;
        Title = progress.Title;
        IsProgressIndeterminate = progress.Fraction is null;
        ProgressPercent = Math.Clamp(progress.Fraction ?? 0, 0, 1) * 100;
        State = progress.State;
        OnPropertyChanged(nameof(StatusText));
    }
}
