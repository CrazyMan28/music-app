using MusicApp.Core.Library;

namespace MusicApp.Linux.Ui;

/// <summary>
/// A long, fast list of songs (Gtk.ListView: only visible rows exist). Double-click or Enter plays from
/// that song; the ⋮ button or a right-click opens Play next, Add to queue, Add to playlist, Like,
/// Open folder and Delete (or Remove from playlist inside a playlist).
/// </summary>
public sealed class SongList
{
    private sealed class Row
    {
        public required Gtk.Box Root;
        public required Gtk.Label Title;
        public required Gtk.Label Artist;
        public required Gtk.Label Duration;
        public required Gtk.Button Like;
        public required Gtk.Button More;
        public required Gtk.PopoverMenu Menu;
        public SongObject? Item;
    }

    private readonly UiContext _ui;
    private readonly Func<long?> _playlistId;
    private readonly Gio.ListStore _store = Gio.ListStore.New(SongObject.GetGType());
    private readonly Gtk.ListView _list;
    private readonly Gtk.ScrolledWindow _scroll = Gtk.ScrolledWindow.New();
    private readonly Dictionary<IntPtr, Row> _rows = new();
    private readonly List<SongObject> _items = new();
    private IReadOnlyList<Playlist> _playlists = [];
    private Song? _target;

    /// <param name="playlistId">Null for the Library; the playlist shown, for a playlist's songs.</param>
    public SongList(UiContext ui, Func<long?> playlistId)
    {
        _ui = ui;
        _playlistId = playlistId;

        var factory = Gtk.SignalListItemFactory.New();
        factory.OnSetup += (_, args) => Setup((Gtk.ListItem)args.Object);
        factory.OnBind += (_, args) => Bind((Gtk.ListItem)args.Object);
        factory.OnUnbind += (_, args) => { if (_rows.TryGetValue(Key(args.Object), out var row)) row.Item = null; };
        factory.OnTeardown += (_, args) => _rows.Remove(Key(args.Object));

        var selection = Gtk.SingleSelection.New(_store);
        selection.SetAutoselect(false);
        selection.SetCanUnselect(true);
        _list = Gtk.ListView.New(selection, factory);
        _list.AddCssClass("navigation-sidebar");
        _list.OnActivate += (_, args) => PlayFrom((int)args.Position);
        _scroll.SetChild(_list);
        _scroll.SetVexpand(true);
        _scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroll.InsertActionGroup("song", CreateActions());
    }

    public Gtk.Widget Widget => _scroll;

    /// <summary>The songs shown, in order.</summary>
    public IReadOnlyList<Song> Songs => _items.Select(i => i.Song).ToList();

    public int Count => _items.Count;

    public void SetPlaylists(IReadOnlyList<Playlist> playlists) => _playlists = playlists;

    /// <summary>
    /// Shows <paramref name="songs"/>. When only details changed (a like, a rename), the rows are updated
    /// in place so the scroll position stays where it is.
    /// </summary>
    public void SetSongs(IReadOnlyList<Song> songs, IReadOnlySet<long> liked)
    {
        if (songs.Count == _items.Count && songs.Select(s => s.Id).SequenceEqual(_items.Select(i => i.Song.Id)))
        {
            for (var i = 0; i < songs.Count; i++)
            {
                var isLiked = liked.Contains(songs[i].Id);
                if (_items[i].Song == songs[i] && _items[i].Liked == isLiked) continue;
                _items[i] = SongObject.Create(songs[i], isLiked);
                _store.Splice((uint)i, 1, [_items[i]], 1);
            }
            return;
        }
        _items.Clear();
        _items.AddRange(songs.Select(s => SongObject.Create(s, liked.Contains(s.Id))));
        _store.Splice(0, _store.GetNItems(), _items.Cast<GObject.Object>().ToArray(), (uint)_items.Count);
    }

    private static IntPtr Key(GObject.Object listItem) => listItem.Handle.DangerousGetHandle();

    private void Setup(Gtk.ListItem item)
    {
        var root = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        root.AddCssClass("song-row");

        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        var title = Gtk.Label.New(null);
        title.AddCssClass("title");
        title.SetXalign(0);
        title.SetEllipsize(Pango.EllipsizeMode.End);
        var artist = Gtk.Label.New(null);
        artist.AddCssClass("dim-label");
        artist.AddCssClass("caption");
        artist.SetXalign(0);
        artist.SetEllipsize(Pango.EllipsizeMode.End);
        text.Append(title);
        text.Append(artist);

        var duration = Gtk.Label.New(null);
        duration.AddCssClass("dim-label");
        duration.AddCssClass("duration");
        duration.SetXalign(1);

        var like = Gtk.Button.NewFromIconName("non-starred-symbolic");
        like.AddCssClass("flat");
        like.SetValign(Gtk.Align.Center);
        like.SetTooltipText("Like");

        var more = Gtk.Button.NewFromIconName("view-more-symbolic");
        more.AddCssClass("flat");
        more.SetValign(Gtk.Align.Center);
        more.SetTooltipText("More");

        var menu = Gtk.PopoverMenu.NewFromModel(null);
        menu.SetParent(root);
        menu.SetHasArrow(true);

        root.Append(text);
        root.Append(duration);
        root.Append(like);
        root.Append(more);
        item.SetChild(root);

        var row = new Row { Root = root, Title = title, Artist = artist, Duration = duration, Like = like, More = more, Menu = menu };
        _rows[Key(item)] = row;

        like.OnClicked += (_, _) =>
        {
            if (row.Item?.Song is { } song) _ui.Run(() => _ui.Core.Library.ToggleLikeAsync(song.Id), "Could not change the like");
        };
        more.OnClicked += (_, _) => OpenMenu(row, null);
        var rightClick = Gtk.GestureClick.New();
        rightClick.SetButton(3);
        rightClick.OnPressed += (_, args) => OpenMenu(row, (args.X, args.Y));
        root.AddController(rightClick);
    }

    private void Bind(Gtk.ListItem item)
    {
        if (!_rows.TryGetValue(Key(item), out var row) || item.GetItem() is not SongObject obj) return;
        row.Item = obj;
        row.Title.SetText(obj.Song.Title);
        row.Artist.SetText(obj.Song.Artist);
        row.Duration.SetText(Format.Duration(obj.Song.DurationMs));
        row.Like.SetIconName(obj.Liked ? "starred-symbolic" : "non-starred-symbolic");
        if (obj.Liked) row.Like.AddCssClass("liked");
        else row.Like.RemoveCssClass("liked");
        row.Like.SetTooltipText(obj.Liked ? "Unlike" : "Like");
        Accessibility.SetLabel(row.Like, obj.Liked ? "Unlike" : "Like");
    }

    private void OpenMenu(Row row, (double X, double Y)? at)
    {
        if (row.Item is null) return;
        _target = row.Item.Song;
        row.Menu.SetMenuModel(BuildMenu(row.Item));
        Gdk.Rectangle rect;
        if (at is { } p)
        {
            rect = new Gdk.Rectangle { X = (int)p.X, Y = (int)p.Y, Width = 1, Height = 1 };
        }
        else
        {
            // Point at the ⋮ button (the popover belongs to the whole row, for right-clicks anywhere on it).
            row.More.TranslateCoordinates(row.Root, 0, 0, out var x, out var y);
            rect = new Gdk.Rectangle { X = (int)x, Y = (int)y, Width = row.More.GetWidth(), Height = row.More.GetHeight() };
        }
        row.Menu.SetPointingTo(rect);
        row.Menu.SetPosition(Gtk.PositionType.Bottom);
        row.Menu.Popup();
    }

    private Gio.Menu BuildMenu(SongObject item)
    {
        var menu = Gio.Menu.New();
        var queue = Gio.Menu.New();
        queue.Append("Play next", "song.play-next");
        queue.Append("Add to queue", "song.add-to-queue");
        menu.AppendSection(null, queue);

        var organise = Gio.Menu.New();
        var playlists = Gio.Menu.New();
        playlists.Append("New playlist…", "song.new-playlist");
        var existing = Gio.Menu.New();
        foreach (var p in _playlists.Where(p => !p.IsLiked && p.Id != _playlistId()))
        {
            var entry = Gio.MenuItem.New(p.Name, null);
            entry.SetActionAndTargetValue("song.add-to-playlist", GLib.Variant.NewInt64(p.Id));
            existing.AppendItem(entry);
        }
        playlists.AppendSection(null, existing);
        organise.AppendSubmenu("Add to playlist", playlists);
        organise.Append(item.Liked ? "Unlike" : "Like", "song.like");
        menu.AppendSection(null, organise);

        var file = Gio.Menu.New();
        file.Append("Open folder", "song.open-folder");
        if (_playlistId() is null) file.Append("Delete…", "song.delete");
        else file.Append("Remove from playlist", "song.remove-from-playlist");
        menu.AppendSection(null, file);
        return menu;
    }

    private Gio.SimpleActionGroup CreateActions()
    {
        var group = Gio.SimpleActionGroup.New();
        void Add(string name, Action<Song> run)
        {
            var action = Gio.SimpleAction.New(name, null);
            action.OnActivate += (_, _) => { if (_target is { } song) run(song); };
            group.AddAction(action);
        }

        Add("play-next", song =>
        {
            _ui.Core.Player.PlayNext(song);
            _ui.Toast($"“{song.Title}” plays next");
        });
        Add("add-to-queue", song =>
        {
            _ui.Core.Player.AddToQueue(song);
            _ui.Toast($"Added “{song.Title}” to the queue");
        });
        Add("like", song => _ui.Run(() => _ui.Core.Library.ToggleLikeAsync(song.Id), "Could not change the like"));
        Add("open-folder", song => _ui.Run(() => Dialogs.OpenFolderAsync(_ui.Window, song.LocalPath), "Could not open the folder"));
        Add("delete", song => _ui.Run(async () =>
        {
            if (!await Dialogs.ConfirmAsync(_ui.Window, $"Delete “{song.Title}”?",
                    "It is removed from your library and every playlist, and its file is deleted from this computer.", "Delete"))
                return;
            await _ui.Core.Library.DeleteSongAsync(song.Id, deleteFile: true);
            _ui.Toast($"Deleted “{song.Title}”");
        }, "Could not delete the song"));
        Add("remove-from-playlist", song =>
        {
            if (_playlistId() is { } id) _ui.Run(() => _ui.Core.Library.RemoveFromPlaylistAsync(id, song.Id), "Could not remove the song");
        });
        Add("new-playlist", song => _ui.Run(async () =>
        {
            if (await Dialogs.AskTextAsync(_ui.Window, "New playlist", "", "Create") is not { } name) return;
            var playlist = await _ui.Core.Library.CreatePlaylistAsync(name);
            await _ui.Core.Library.AddToPlaylistAsync(playlist.Id, song.Id);
            _ui.Toast($"Added to “{playlist.Name}”");
        }, "Could not create the playlist"));

        var addTo = Gio.SimpleAction.New("add-to-playlist", GLib.VariantType.New("x"));
        addTo.OnActivate += (_, args) =>
        {
            if (_target is not { } song || args.Parameter is null) return;
            var id = args.Parameter.GetInt64();
            var name = _playlists.FirstOrDefault(p => p.Id == id)?.Name ?? "the playlist";
            _ui.Run(async () =>
            {
                await _ui.Core.Library.AddToPlaylistAsync(id, song.Id);
                _ui.Toast($"Added to “{name}”");
            }, "Could not add to the playlist");
        };
        group.AddAction(addTo);
        return group;
    }

    private void PlayFrom(int index)
    {
        var songs = Songs;
        if (index >= 0 && index < songs.Count) _ui.Core.Player.PlayQueue(songs, index);
    }
}
