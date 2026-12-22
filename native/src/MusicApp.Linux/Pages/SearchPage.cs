using MusicApp.Core.Online;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>Search YouTube and download songs into the library, with progress on each result.</summary>
public sealed class SearchPage
{
    private sealed class ResultRow
    {
        public required SearchResult Result;
        public required Adw.ActionRow Row;
        public required Gtk.Stack State;
        public required Gtk.ProgressBar Progress;
    }

    private readonly UiContext _ui;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Gtk.SearchEntry _entry = Gtk.SearchEntry.New();
    private readonly Gtk.Stack _content = Gtk.Stack.New();
    private readonly Gtk.ListBox _results = Gtk.ListBox.New();
    private readonly Adw.StatusPage _message = Adw.StatusPage.New();
    private readonly Dictionary<string, ResultRow> _rows = new();
    private HashSet<string> _inLibrary = new();
    private CancellationTokenSource? _search;

    public SearchPage(UiContext ui)
    {
        _ui = ui;
        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New("Search", "YouTube"));
        _view.AddTopBar(header);

        _entry.SetPlaceholderText("Song, artist or album");
        _entry.SetHexpand(true);
        Accessibility.SetLabel(_entry, "Search YouTube");
        _entry.OnActivate += (_, _) => StartSearch();
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(560);
        clamp.SetChild(_entry);
        clamp.SetMarginStart(12);
        clamp.SetMarginEnd(12);
        clamp.SetMarginBottom(6);
        _view.AddTopBar(clamp);

        _message.SetIconName("system-search-symbolic");
        _message.SetTitle("Find music");
        _message.SetDescription("Type a song or an artist and press Enter.");

        var spinner = Gtk.Spinner.New();
        spinner.SetSpinning(true);
        spinner.SetHalign(Gtk.Align.Center);
        spinner.SetValign(Gtk.Align.Center);
        spinner.SetSizeRequest(32, 32);

        _results.AddCssClass("boxed-list");
        _results.SetSelectionMode(Gtk.SelectionMode.None);
        _results.SetValign(Gtk.Align.Start);
        var resultsClamp = Adw.Clamp.New();
        resultsClamp.SetMaximumSize(860);
        resultsClamp.SetChild(_results);
        resultsClamp.SetMarginTop(12);
        resultsClamp.SetMarginBottom(24);
        resultsClamp.SetMarginStart(12);
        resultsClamp.SetMarginEnd(12);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetChild(resultsClamp);

        _content.AddNamed(_message, "message");
        _content.AddNamed(spinner, "loading");
        _content.AddNamed(scroll, "results");
        _view.SetContent(_content);

        ui.Core.Downloads.ProgressChanged += (_, p) => UiThread.Post(() => ShowProgress(p));
        ui.Core.Library.Changed += (_, _) => UiThread.Post(() => _ui.Run(RefreshInLibraryAsync, "Could not read the library"));
    }

    public Gtk.Widget Widget => _view;

    public void FocusEntry() => _entry.GrabFocus();

    private void StartSearch()
    {
        var query = _entry.GetText().Trim();
        if (query.Length == 0) return;
        _search?.Cancel();
        var cts = _search = new CancellationTokenSource();
        _content.SetVisibleChildName("loading");
        UiThread.Run(async () =>
        {
            try
            {
                var results = await Task.Run(() => _ui.Core.Search.SearchAsync(query, cts.Token), cts.Token);
                var songs = await Task.Run(() => _ui.Core.Library.GetSongsAsync(cts.Token), cts.Token);
                if (cts.IsCancellationRequested) return;
                _inLibrary = songs.Select(s => s.SourceVideoId).ToHashSet();
                ShowResults(results);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                App.AppLog.Warn($"Search for '{query}' failed", e);
                ShowMessage("network-error-symbolic", "Search didn't work", $"{e.Message}\nCheck your internet connection and try again.");
            }
        });
    }

    private void ShowMessage(string icon, string title, string description)
    {
        _message.SetIconName(icon);
        _message.SetTitle(title);
        _message.SetDescription(description);
        _content.SetVisibleChildName("message");
    }

    private void ShowResults(IReadOnlyList<SearchResult> results)
    {
        _results.RemoveAll();
        _rows.Clear();
        if (results.Count == 0)
        {
            ShowMessage("system-search-symbolic", "No results", "Try other words.");
            return;
        }
        foreach (var result in results)
        {
            var row = CreateRow(result);
            _rows[result.VideoId] = row;
            _results.Append(row.Row);
            var active = _ui.Core.Downloads.Active.FirstOrDefault(p => p.VideoId == result.VideoId);
            if (active is not null) ShowProgress(active);
            else SetState(row, _inLibrary.Contains(result.VideoId) ? "done" : "download");
        }
        _content.SetVisibleChildName("results");
    }

    private ResultRow CreateRow(SearchResult result)
    {
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(result.DisplayTitle);
        row.SetSubtitle(result.Duration is { } d ? $"{result.Artist} · {Format.Duration(d)}" : result.Artist);
        row.SetTitleLines(1);
        row.SetSubtitleLines(1);

        var download = Gtk.Button.NewFromIconName("folder-download-symbolic");
        download.AddCssClass("flat");
        download.SetValign(Gtk.Align.Center);
        download.SetTooltipText("Download");
        Accessibility.SetLabel(download, $"Download {result.DisplayTitle}");
        download.OnClicked += (_, _) => Download(result);

        var progress = Gtk.ProgressBar.New();
        progress.SetValign(Gtk.Align.Center);
        progress.SetSizeRequest(120, -1);
        var cancel = Gtk.Button.NewFromIconName("process-stop-symbolic");
        cancel.AddCssClass("flat");
        cancel.SetValign(Gtk.Align.Center);
        cancel.SetTooltipText("Cancel download");
        cancel.OnClicked += (_, _) => _ui.Core.Downloads.Cancel(result.VideoId);
        var downloading = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        downloading.Append(progress);
        downloading.Append(cancel);

        var done = Gtk.Image.NewFromIconName("object-select-symbolic");
        done.SetTooltipText("In your library");
        done.AddCssClass("success");

        var retry = Gtk.Button.NewFromIconName("view-refresh-symbolic");
        retry.AddCssClass("flat");
        retry.SetValign(Gtk.Align.Center);
        retry.SetTooltipText("Download failed. Try again");
        retry.OnClicked += (_, _) => Download(result);

        var state = Gtk.Stack.New();
        state.AddNamed(download, "download");
        state.AddNamed(downloading, "progress");
        state.AddNamed(done, "done");
        state.AddNamed(retry, "failed");
        row.AddSuffix(state);
        return new ResultRow { Result = result, Row = row, State = state, Progress = progress };
    }

    private static void SetState(ResultRow row, string state) => row.State.SetVisibleChildName(state);

    private void Download(SearchResult result)
    {
        if (_rows.TryGetValue(result.VideoId, out var row))
        {
            SetState(row, "progress");
            row.Progress.SetFraction(0);
        }
        UiThread.Run(async () =>
        {
            try
            {
                var song = await Task.Run(() => _ui.Core.Downloads.DownloadAsync(result));
                _ui.Toast($"“{result.DisplayTitle}” is in your library");
            }
            catch (OperationCanceledException)
            {
                if (_rows.TryGetValue(result.VideoId, out var r)) SetState(r, "download");
            }
            catch (DownloadFailedException e)
            {
                App.AppLog.Warn($"Download of {result.VideoId} failed", e);
                if (_rows.TryGetValue(result.VideoId, out var r)) SetState(r, "failed");
                _ui.Toast($"Could not download “{result.DisplayTitle}”: {e.Message}");
            }
        }, e => _ui.Toast($"Could not download “{result.DisplayTitle}”: {e.Message}"));
    }

    private void ShowProgress(DownloadProgress p)
    {
        if (!_rows.TryGetValue(p.VideoId, out var row)) return;
        switch (p.State)
        {
            case DownloadState.Queued:
            case DownloadState.Downloading:
                SetState(row, "progress");
                if (p.Fraction is { } f) row.Progress.SetFraction(f);
                else row.Progress.Pulse();
                break;
            case DownloadState.Done:
                _inLibrary.Add(p.VideoId);
                SetState(row, "done");
                break;
            case DownloadState.Failed:
                SetState(row, "failed");
                break;
            case DownloadState.Cancelled:
                SetState(row, "download");
                break;
        }
    }

    private async Task RefreshInLibraryAsync()
    {
        if (_rows.Count == 0) return;
        var songs = await Task.Run(() => _ui.Core.Library.GetSongsAsync());
        _inLibrary = songs.Select(s => s.SourceVideoId).ToHashSet();
        foreach (var row in _rows.Values)
        {
            var name = row.State.GetVisibleChildName();
            if (name is "download" or "done") SetState(row, _inLibrary.Contains(row.Result.VideoId) ? "done" : "download");
        }
    }
}
