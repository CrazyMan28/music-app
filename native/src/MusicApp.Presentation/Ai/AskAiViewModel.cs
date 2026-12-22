using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Core.Online;
using MusicApp.Core.Playback;

namespace MusicApp.Presentation.Ai;

/// <summary>
/// The Ask AI screen's "Name that song" and "Recommend" parts (AskViewModel.kt): describe a song or a mood, get
/// YouTube results to play or download. Playing a result that isn't in the library downloads it first (the app
/// plays local files only). All AI and network work runs off the UI thread; results come back through <see cref="IUiDispatcher"/>.
/// </summary>
public sealed partial class AskAiViewModel : ObservableObject
{
    private readonly IAiAssistant _ai;
    private readonly ILibraryStore _library;
    private readonly IDownloadService _downloads;
    private readonly IPlaybackController _player;
    private readonly IUiDispatcher _ui;
    private CancellationTokenSource? _identifyCts;
    private CancellationTokenSource? _recommendCts;

    public AskAiViewModel(IAiAssistant ai, ILibraryStore library, IDownloadService downloads, IPlaybackController player, IUiDispatcher ui)
    {
        _ai = ai;
        _library = library;
        _downloads = downloads;
        _player = player;
        _ui = ui;
        _ai.ReadinessChanged += (_, _) => _ui.Post(RefreshStatus);
        _downloads.ProgressChanged += (_, progress) => _ui.Post(() => OnProgress(progress));
        RefreshStatus();
    }

    /// <summary>"Open AI settings" on the setup notice.</summary>
    public event EventHandler? AiSettingsRequested;

    [ObservableProperty]
    public partial bool HasProblem { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    // Name that song

    [ObservableProperty]
    public partial string SongDescription { get; set; } = "";

    [ObservableProperty]
    public partial bool IsIdentifying { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGuess))]
    public partial string? GuessText { get; private set; }

    public bool HasGuess => GuessText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIdentifyError))]
    public partial string? IdentifyError { get; private set; }

    public bool HasIdentifyError => IdentifyError is not null;

    public ObservableCollection<SearchResultItem> Candidates { get; } = [];

    // Recommend

    [ObservableProperty]
    public partial string RecommendPrompt { get; set; } = "";

    [ObservableProperty]
    public partial bool IsRecommending { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecommendSummary))]
    public partial string? RecommendSummary { get; private set; }

    public bool HasRecommendSummary => !string.IsNullOrWhiteSpace(RecommendSummary);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecommendError))]
    public partial string? RecommendError { get; private set; }

    public bool HasRecommendError => RecommendError is not null;

    public ObservableCollection<RecommendationItem> Recommendations { get; } = [];

    [RelayCommand]
    private void OpenAiSettings() => AiSettingsRequested?.Invoke(this, EventArgs.Empty);

    private void RefreshStatus()
    {
        var status = AiStatus.Describe(_ai.Readiness());
        HasProblem = status.HasProblem;
        StatusText = status.Text;
    }

    [RelayCommand]
    public async Task IdentifyAsync()
    {
        var text = SongDescription.Trim();
        if (text.Length == 0) return;
        _identifyCts?.Cancel();
        var cts = _identifyCts = new CancellationTokenSource();
        var ct = cts.Token;
        IsIdentifying = true;
        IdentifyError = null;
        try
        {
            var outcome = await Task.Run(async () =>
            {
                var result = await _ai.NameThatSongAsync(text, ct).ConfigureAwait(false);
                if (!result.IsSuccess) return (result, Rows: (List<(SearchResult, Song?)>?)null);
                return (result, Rows: await WithLibrarySongs(result.Value!.Candidates, ct).ConfigureAwait(false));
            }, ct).ConfigureAwait(false);

            await _ui.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                Candidates.Clear();
                if (!outcome.result.IsSuccess)
                {
                    GuessText = null;
                    IdentifyError = outcome.result.Error;
                    return;
                }
                var query = outcome.result.Value!.Query;
                GuessText = string.IsNullOrWhiteSpace(query.Artist) ? $"Probably “{query.Title}”" : $"Probably “{query.Title}” by {query.Artist}";
                foreach (var (result, song) in outcome.Rows!) Candidates.Add(new SearchResultItem(result, song));
                if (Candidates.Count == 0) IdentifyError = "Nothing matching it on YouTube. Try describing it differently.";
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => IdentifyError = $"Something went wrong: {AiErrorText.For(ex)}").ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                if (ReferenceEquals(_identifyCts, cts)) IsIdentifying = false;
            }).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    public async Task RecommendAsync()
    {
        var text = RecommendPrompt.Trim();
        if (text.Length == 0) return;
        _recommendCts?.Cancel();
        var cts = _recommendCts = new CancellationTokenSource();
        var ct = cts.Token;
        IsRecommending = true;
        RecommendError = null;
        try
        {
            var result = await Task.Run(() => _ai.RecommendSongsAsync(text, ct), ct).ConfigureAwait(false);
            List<RecommendationItem> rows = [];
            await _ui.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                Recommendations.Clear();
                if (!result.IsSuccess)
                {
                    RecommendSummary = null;
                    RecommendError = result.Error;
                    return;
                }
                RecommendSummary = result.Value!.Summary;
                foreach (var song in result.Value.Songs)
                {
                    var row = new RecommendationItem(song);
                    rows.Add(row);
                    Recommendations.Add(row);
                }
                if (Recommendations.Count == 0) RecommendError = "No suggestions this time. Try saying it another way.";
            }).ConfigureAwait(false);
            if (rows.Count == 0 || ct.IsCancellationRequested) return;

            // The songs show at once; their YouTube matches fill in once found.
            var found = await Task.Run(async () =>
            {
                var matches = await _ai.FindMatchesAsync(result.Value!.Songs, ct).ConfigureAwait(false);
                var withSongs = new Dictionary<string, (SearchResult Result, Song? Song)>();
                foreach (var (key, match) in matches)
                {
                    if (match is not null) withSongs[key] = (match, await _library.FindByVideoIdAsync(match.VideoId, ct).ConfigureAwait(false));
                }
                return withSongs;
            }, ct).ConfigureAwait(false);

            await _ui.InvokeAsync(() =>
            {
                foreach (var row in rows)
                {
                    row.SetMatch(found.TryGetValue(row.Recommendation.Key, out var m) ? new SearchResultItem(m.Result, m.Song) : null);
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() =>
            {
                RecommendError = $"Something went wrong: {AiErrorText.For(ex)}";
                foreach (var row in Recommendations) if (row.IsFinding) row.SetMatch(null);
            }).ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                if (ReferenceEquals(_recommendCts, cts)) IsRecommending = false;
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Plays the result, downloading it into the library first when it isn't there yet.</summary>
    public async Task PlayAsync(SearchResultItem item)
    {
        if (item.LocalSong is { } song)
        {
            _player.PlayQueue([song], 0);
            return;
        }
        if (await DownloadAsync(item).ConfigureAwait(false) is { } downloaded)
        {
            await _ui.InvokeAsync(() => _player.PlayQueue([downloaded], 0)).ConfigureAwait(false);
        }
    }

    /// <summary>Downloads the result into the library; null when it failed or was cancelled (the row says so).</summary>
    public async Task<Song?> DownloadAsync(SearchResultItem item)
    {
        if (!item.CanDownload) return null;
        item.MarkQueued();
        try
        {
            var song = await Task.Run(() => _downloads.DownloadAsync(item.Result)).ConfigureAwait(false);
            await _ui.InvokeAsync(() => item.MarkDownloaded(song)).ConfigureAwait(false);
            return song;
        }
        catch (OperationCanceledException)
        {
            await _ui.InvokeAsync(item.MarkNotDownloaded).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => item.MarkFailed(ex.Message)).ConfigureAwait(false);
        }
        return null;
    }

    public void Cancel(SearchResultItem item)
    {
        if (item.CanCancel) _downloads.Cancel(item.VideoId);
    }

    private async Task<List<(SearchResult, Song?)>> WithLibrarySongs(IReadOnlyList<SearchResult> results, CancellationToken ct)
    {
        var rows = new List<(SearchResult, Song?)>(results.Count);
        foreach (var result in results) rows.Add((result, await _library.FindByVideoIdAsync(result.VideoId, ct).ConfigureAwait(false)));
        return rows;
    }

    private void OnProgress(DownloadProgress progress)
    {
        foreach (var item in Candidates) if (item.VideoId == progress.VideoId) item.Apply(progress);
        foreach (var row in Recommendations) if (row.Match?.VideoId == progress.VideoId) row.Match.Apply(progress);
    }
}

/// <summary>One suggested song: why it fits, and its YouTube result once found.</summary>
public sealed partial class RecommendationItem(SongRecommendation recommendation) : ObservableObject
{
    public SongRecommendation Recommendation { get; } = recommendation;
    public string Title => Recommendation.Title;
    public string Artist => Recommendation.Artist;
    public string Reason => Recommendation.Reason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatch), nameof(MatchText))]
    public partial SearchResultItem? Match { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchText))]
    public partial bool IsFinding { get; private set; } = true;

    public bool HasMatch => Match is not null;

    public string MatchText => IsFinding ? "Looking on YouTube…" : Match is null ? "Not found on YouTube" : "";

    internal void SetMatch(SearchResultItem? match)
    {
        Match = match;
        IsFinding = false;
    }
}
