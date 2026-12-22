using MusicApp.Core.Library;
using MusicApp.Core.Online;

namespace MusicApp.Linux.Ui;

/// <summary>
/// Songs the AI found, as a boxed list: each row plays the song (downloading it first when it isn't in the
/// library yet) or just downloads it, with progress. Rows without a match say so.
/// </summary>
public sealed class CandidateList
{
    private sealed class Row
    {
        public required SearchResult Result;
        public required Gtk.Stack State;
        public required Gtk.ProgressBar Progress;
        public bool PlayWhenDone;
    }

    private readonly UiContext _ui;
    private readonly Gtk.ListBox _list = Gtk.ListBox.New();
    private readonly Dictionary<string, Row> _rows = new();
    private HashSet<string> _inLibrary = new();

    public CandidateList(UiContext ui)
    {
        _ui = ui;
        _list.AddCssClass("boxed-list");
        _list.SetSelectionMode(Gtk.SelectionMode.None);
        _list.SetValign(Gtk.Align.Start);
        ui.Core.Downloads.ProgressChanged += (_, p) => UiThread.Post(() => ShowProgress(p));
        ui.Core.Library.Changed += (_, _) => UiThread.Post(() => _ui.Run(RefreshInLibraryAsync, "Could not read the library"));
    }

    public Gtk.Widget Widget => _list;

    public void Clear()
    {
        _list.RemoveAll();
        _rows.Clear();
    }

    /// <summary>Reads which videos are already songs, before rows are added.</summary>
    public async Task LoadLibraryAsync(CancellationToken ct = default)
    {
        var songs = await Task.Run(() => _ui.Core.Library.GetSongsAsync(ct), ct);
        _inLibrary = songs.Select(s => s.SourceVideoId).ToHashSet();
    }

    /// <summary>A found video, with an optional line under it (the AI's reason).</summary>
    public void Add(SearchResult result, string? note = null, string? title = null)
    {
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(title ?? result.DisplayTitle);
        var detail = result.Duration is { } d ? $"{result.Artist} · {Format.Duration(d)}" : result.Artist;
        row.SetSubtitle(note is null ? detail : $"{detail}\n{note}");
        row.SetTitleLines(1);
        row.SetSubtitleLines(note is null ? 1 : 3);

        var play = Button("media-playback-start-symbolic", "Play", $"Play {result.DisplayTitle}");
        play.OnClicked += (_, _) => Play(result);
        var download = Button("folder-download-symbolic", "Download", $"Download {result.DisplayTitle}");
        download.OnClicked += (_, _) => Download(result, playWhenDone: false);
        var notInLibrary = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        notInLibrary.Append(play);
        notInLibrary.Append(download);

        var playOwned = Button("media-playback-start-symbolic", "Play", $"Play {result.DisplayTitle}");
        playOwned.OnClicked += (_, _) => Play(result);
        var done = Gtk.Image.NewFromIconName("object-select-symbolic");
        done.SetTooltipText("In your library");
        done.AddCssClass("success");
        var inLibrary = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        inLibrary.Append(done);
        inLibrary.Append(playOwned);

        var progress = Gtk.ProgressBar.New();
        progress.SetValign(Gtk.Align.Center);
        progress.SetSizeRequest(100, -1);
        var cancel = Button("process-stop-symbolic", "Cancel download", $"Cancel downloading {result.DisplayTitle}");
        cancel.OnClicked += (_, _) => _ui.Core.Downloads.Cancel(result.VideoId);
        var downloading = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        downloading.Append(progress);
        downloading.Append(cancel);

        var retry = Button("view-refresh-symbolic", "Download failed. Try again", $"Try downloading {result.DisplayTitle} again");
        retry.OnClicked += (_, _) => Download(result, playWhenDone: false);

        var state = Gtk.Stack.New();
        state.AddNamed(notInLibrary, "download");
        state.AddNamed(downloading, "progress");
        state.AddNamed(inLibrary, "done");
        state.AddNamed(retry, "failed");
        row.AddSuffix(state);
        _list.Append(row);

        var entry = _rows[result.VideoId] = new Row { Result = result, State = state, Progress = progress };
        var active = _ui.Core.Downloads.Active.FirstOrDefault(p => p.VideoId == result.VideoId);
        if (active is not null) ShowProgress(active);
        else entry.State.SetVisibleChildName(_inLibrary.Contains(result.VideoId) ? "done" : "download");
    }

    /// <summary>A suggestion with no video found for it.</summary>
    public void AddMissing(string title, string subtitle)
    {
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(title);
        row.SetSubtitle(subtitle);
        row.SetSubtitleLines(3);
        var none = Gtk.Label.New("Not found");
        none.AddCssClass("dim-label");
        row.AddSuffix(none);
        _list.Append(row);
    }

    private static Gtk.Button Button(string icon, string tooltip, string label)
    {
        var b = Gtk.Button.NewFromIconName(icon);
        b.AddCssClass("flat");
        b.SetValign(Gtk.Align.Center);
        b.SetTooltipText(tooltip);
        Accessibility.SetLabel(b, label);
        return b;
    }

    private void Play(SearchResult result)
    {
        if (!_inLibrary.Contains(result.VideoId))
        {
            Download(result, playWhenDone: true);
            return;
        }
        _ui.Run(async () =>
        {
            var song = await FindSongAsync(result.VideoId);
            if (song is null) Download(result, playWhenDone: true);
            else _ui.Core.Player.PlayQueue([song], 0);
        }, "Could not play the song");
    }

    private async Task<Song?> FindSongAsync(string videoId)
    {
        var songs = await Task.Run(() => _ui.Core.Library.GetSongsAsync());
        return songs.FirstOrDefault(s => s.SourceVideoId == videoId);
    }

    private void Download(SearchResult result, bool playWhenDone)
    {
        if (_rows.TryGetValue(result.VideoId, out var row))
        {
            row.PlayWhenDone |= playWhenDone;
            row.State.SetVisibleChildName("progress");
            row.Progress.SetFraction(0);
        }
        UiThread.Run(async () =>
        {
            try
            {
                var song = await Task.Run(() => _ui.Core.Downloads.DownloadAsync(result));
                _inLibrary.Add(result.VideoId);
                if (_rows.TryGetValue(result.VideoId, out var r) && r.PlayWhenDone)
                {
                    r.PlayWhenDone = false;
                    _ui.Core.Player.PlayQueue([song], 0);
                }
                else _ui.Toast($"“{result.DisplayTitle}” is in your library");
            }
            catch (OperationCanceledException)
            {
                if (_rows.TryGetValue(result.VideoId, out var r)) r.State.SetVisibleChildName("download");
            }
            catch (DownloadFailedException e)
            {
                App.AppLog.Warn($"Download of {result.VideoId} failed", e);
                if (_rows.TryGetValue(result.VideoId, out var r)) r.State.SetVisibleChildName("failed");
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
                row.State.SetVisibleChildName("progress");
                if (p.Fraction is { } f) row.Progress.SetFraction(f);
                else row.Progress.Pulse();
                break;
            case DownloadState.Done:
                _inLibrary.Add(p.VideoId);
                row.State.SetVisibleChildName("done");
                break;
            case DownloadState.Failed:
                row.State.SetVisibleChildName("failed");
                break;
            case DownloadState.Cancelled:
                row.State.SetVisibleChildName("download");
                break;
        }
    }

    private async Task RefreshInLibraryAsync()
    {
        if (_rows.Count == 0) return;
        await LoadLibraryAsync();
        foreach (var row in _rows.Values)
        {
            var name = row.State.GetVisibleChildName();
            if (name is "download" or "done") row.State.SetVisibleChildName(_inLibrary.Contains(row.Result.VideoId) ? "done" : "download");
        }
    }
}
