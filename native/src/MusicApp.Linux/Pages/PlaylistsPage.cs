using MusicApp.Core.Library;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>Playlists (Liked Songs first) and, one level down, a playlist's songs.</summary>
public sealed class PlaylistsPage
{
    private readonly UiContext _ui;
    private readonly Adw.NavigationView _nav = Adw.NavigationView.New();
    private readonly Gtk.ListBox _list = Gtk.ListBox.New();
    private readonly Gtk.Stack _listContent = Gtk.Stack.New();
    private readonly Adw.NavigationPage _detail;
    private readonly Adw.WindowTitle _detailTitle = Adw.WindowTitle.New("", "");
    private readonly Gtk.MenuButton _detailMenu = Gtk.MenuButton.New();
    private readonly Gtk.Stack _detailContent = Gtk.Stack.New();
    private readonly SongList _songs;
    private readonly Reloader _reloader;
    private IReadOnlyList<Playlist> _playlists = [];
    private Playlist? _open;

    public PlaylistsPage(UiContext ui)
    {
        _ui = ui;
        _songs = new SongList(ui, () => _open?.Id);

        // The list of playlists.
        var listView = Adw.ToolbarView.New();
        var header = Adw.HeaderBar.New();
        var add = Gtk.Button.NewFromIconName("list-add-symbolic");
        add.SetTooltipText("New playlist");
        add.OnClicked += (_, _) => NewPlaylist();
        header.PackStart(add);
        listView.AddTopBar(header);

        _list.AddCssClass("boxed-list");
        _list.SetSelectionMode(Gtk.SelectionMode.None);
        _list.SetValign(Gtk.Align.Start);
        _list.OnRowActivated += (_, args) =>
        {
            var index = args.Row.GetIndex();
            if (index >= 0 && index < _playlists.Count) Open(_playlists[index]);
        };
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(860);
        clamp.SetChild(_list);
        clamp.SetMarginTop(12);
        clamp.SetMarginBottom(24);
        clamp.SetMarginStart(12);
        clamp.SetMarginEnd(12);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetChild(clamp);

        var empty = Adw.StatusPage.New();
        empty.SetIconName("view-list-symbolic");
        empty.SetTitle("No playlists yet");
        empty.SetDescription("Create one with +, or like a song to start Liked Songs.");
        _listContent.AddNamed(scroll, "list");
        _listContent.AddNamed(empty, "empty");
        listView.SetContent(_listContent);
        _nav.Add(Adw.NavigationPage.NewWithTag(listView, "Playlists", "list"));

        // One playlist; the same page is reused for every playlist.
        var detailView = Adw.ToolbarView.New();
        var detailHeader = Adw.HeaderBar.New();
        detailHeader.SetTitleWidget(_detailTitle);
        var play = Gtk.Button.NewFromIconName("media-playback-start-symbolic");
        play.SetTooltipText("Play");
        play.OnClicked += (_, _) => { if (_songs.Count > 0) _ui.Core.Player.PlayQueue(_songs.Songs, 0); };
        detailHeader.PackStart(play);
        _detailMenu.SetIconName("view-more-symbolic");
        _detailMenu.SetTooltipText("Playlist menu");
        var menu = Gio.Menu.New();
        menu.Append("Rename…", "playlist.rename");
        menu.Append("Delete…", "playlist.delete");
        _detailMenu.SetMenuModel(menu);
        detailHeader.PackEnd(_detailMenu);
        detailView.AddTopBar(detailHeader);

        var noSongs = Adw.StatusPage.New();
        noSongs.SetIconName("folder-music-symbolic");
        noSongs.SetTitle("This playlist is empty");
        noSongs.SetDescription("Add songs from the Library with ⋮ → Add to playlist.");
        _detailContent.AddNamed(_songs.Widget, "list");
        _detailContent.AddNamed(noSongs, "empty");
        detailView.SetContent(_detailContent);
        detailView.InsertActionGroup("playlist", CreateActions());
        _detail = Adw.NavigationPage.NewWithTag(detailView, "Playlist", "detail");

        _reloader = new Reloader(ReloadAsync);
        ui.Core.Library.Changed += (_, _) => UiThread.Post(_reloader.Request);
        _reloader.Request();
    }

    public Gtk.Widget Widget => _nav;

    private async Task ReloadAsync()
    {
        var data = await Task.Run(() => LibraryData.LoadAsync(_ui.Core.Library));
        _playlists = data.Playlists.OrderByDescending(p => p.IsLiked).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _songs.SetPlaylists(_playlists);

        _list.RemoveAll();
        foreach (var p in _playlists)
        {
            var row = Adw.ActionRow.New();
            row.SetUseMarkup(false);
            row.SetTitle(p.Name);
            row.SetSubtitle(Format.SongCount(p.SongCount));
            row.SetActivatable(true);
            row.AddPrefix(Gtk.Image.NewFromIconName(p.IsLiked ? "starred-symbolic" : "view-list-symbolic"));
            row.AddSuffix(Gtk.Image.NewFromIconName("go-next-symbolic"));
            _list.Append(row);
        }
        _listContent.SetVisibleChildName(_playlists.Count == 0 ? "empty" : "list");

        if (_open is not null)
        {
            var current = _playlists.FirstOrDefault(p => p.Id == _open.Id);
            if (current is null)
            {
                _open = null;
                _nav.PopToTag("list");
            }
            else
            {
                await ShowPlaylistAsync(current, data.Liked);
            }
        }
    }

    private void Open(Playlist playlist)
    {
        _open = playlist;
        _songs.SetSongs([], new HashSet<long>());
        _ui.Run(async () =>
        {
            var data = await Task.Run(() => LibraryData.LoadAsync(_ui.Core.Library));
            await ShowPlaylistAsync(playlist, data.Liked);
        }, "Could not open the playlist");
        if (_nav.GetVisiblePage() != _detail) _nav.Push(_detail);
    }

    private async Task ShowPlaylistAsync(Playlist playlist, IReadOnlySet<long> liked)
    {
        var songs = await Task.Run(() => _ui.Core.Library.GetPlaylistSongsAsync(playlist.Id));
        if (_open?.Id != playlist.Id) return;
        _open = playlist;
        _detail.SetTitle(playlist.Name);
        _detailTitle.SetTitle(playlist.Name);
        _detailTitle.SetSubtitle(Format.SongCount(songs.Count));
        _detailMenu.SetVisible(!playlist.IsLiked);
        _songs.SetSongs(songs, liked);
        _detailContent.SetVisibleChildName(songs.Count == 0 ? "empty" : "list");
    }

    private void NewPlaylist() => _ui.Run(async () =>
    {
        if (await Dialogs.AskTextAsync(_ui.Window, "New playlist", "", "Create") is not { } name) return;
        var playlist = await _ui.Core.Library.CreatePlaylistAsync(name);
        _ui.Toast($"Created “{playlist.Name}”");
    }, "Could not create the playlist");

    private Gio.SimpleActionGroup CreateActions()
    {
        var group = Gio.SimpleActionGroup.New();
        var rename = Gio.SimpleAction.New("rename", null);
        rename.OnActivate += (_, _) =>
        {
            if (_open is not { } p) return;
            _ui.Run(async () =>
            {
                if (await Dialogs.AskTextAsync(_ui.Window, "Rename playlist", p.Name, "Rename") is not { } name) return;
                await _ui.Core.Library.RenamePlaylistAsync(p.Id, name);
            }, "Could not rename the playlist");
        };
        group.AddAction(rename);

        var delete = Gio.SimpleAction.New("delete", null);
        delete.OnActivate += (_, _) =>
        {
            if (_open is not { } p) return;
            _ui.Run(async () =>
            {
                if (!await Dialogs.ConfirmAsync(_ui.Window, $"Delete “{p.Name}”?", "The songs stay in your library.", "Delete")) return;
                await _ui.Core.Library.DeletePlaylistAsync(p.Id);
                _ui.Toast($"Deleted “{p.Name}”");
            }, "Could not delete the playlist");
        };
        group.AddAction(delete);
        return group;
    }
}
