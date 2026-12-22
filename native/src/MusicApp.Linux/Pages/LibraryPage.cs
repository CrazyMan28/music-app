using MusicApp.Core.Library;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>Every downloaded song, with a filter. Double-click plays from there.</summary>
public sealed class LibraryPage
{
    private readonly UiContext _ui;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Adw.WindowTitle _title = Adw.WindowTitle.New("Library", "");
    private readonly Gtk.SearchEntry _filter = Gtk.SearchEntry.New();
    private readonly Gtk.Stack _content = Gtk.Stack.New();
    private readonly SongList _songs;
    private readonly Reloader _reloader;
    private LibraryData? _data;

    public LibraryPage(UiContext ui)
    {
        _ui = ui;
        _songs = new SongList(ui, () => null);

        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(_title);
        _view.AddTopBar(header);

        _filter.SetPlaceholderText("Filter by title or artist");
        _filter.SetHexpand(true);
        Accessibility.SetLabel(_filter, "Filter songs");
        _filter.OnSearchChanged += (_, _) => ApplyFilter();
        // Enter in the filter plays what it found, starting with the first match.
        _filter.OnActivate += (_, _) =>
        {
            ApplyFilter();
            if (_songs.Count > 0) _ui.Core.Player.PlayQueue(_songs.Songs, 0);
        };
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(560);
        clamp.SetChild(_filter);
        clamp.SetMarginStart(12);
        clamp.SetMarginEnd(12);
        clamp.SetMarginBottom(6);
        _view.AddTopBar(clamp);

        var empty = Adw.StatusPage.New();
        empty.SetIconName("folder-music-symbolic");
        empty.SetTitle("No songs yet");
        empty.SetDescription("Find a song in Search and download it. It shows up here.");
        var go = Gtk.Button.NewWithLabel("Go to Search");
        go.AddCssClass("pill");
        go.AddCssClass("suggested-action");
        go.SetHalign(Gtk.Align.Center);
        go.OnClicked += (_, _) => _ui.Navigate("search");
        empty.SetChild(go);

        var noMatch = Adw.StatusPage.New();
        noMatch.SetIconName("system-search-symbolic");
        noMatch.SetTitle("No matching songs");

        var loading = Gtk.Spinner.New();
        loading.SetSpinning(true);
        loading.SetHalign(Gtk.Align.Center);
        loading.SetValign(Gtk.Align.Center);
        loading.SetSizeRequest(32, 32);

        _content.AddNamed(loading, "loading");
        _content.AddNamed(_songs.Widget, "list");
        _content.AddNamed(empty, "empty");
        _content.AddNamed(noMatch, "nomatch");
        _view.SetContent(_content);

        _reloader = new Reloader(ReloadAsync);
        ui.Core.Library.Changed += (_, _) => UiThread.Post(_reloader.Request);
        _reloader.Request();
    }

    public Gtk.Widget Widget => _view;

    public void FocusFilter() => _filter.GrabFocus();

    private async Task ReloadAsync()
    {
        _data = await Task.Run(() => LibraryData.LoadAsync(_ui.Core.Library));
        _songs.SetPlaylists(_data.Playlists);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_data is null) return;
        var query = _filter.GetText();
        IReadOnlyList<Song> shown = string.IsNullOrWhiteSpace(query) ? _data.Songs : _data.Songs.Where(s => SongFilter.Matches(s, query)).ToList();
        _songs.SetSongs(shown, _data.Liked);
        _title.SetSubtitle(shown.Count == _data.Songs.Count
            ? Format.SongCount(_data.Songs.Count)
            : $"{shown.Count} of {Format.SongCount(_data.Songs.Count)}");
        _content.SetVisibleChildName(_data.Songs.Count == 0 ? "empty" : shown.Count == 0 ? "nomatch" : "list");
    }
}
