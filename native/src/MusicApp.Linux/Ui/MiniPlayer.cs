using MusicApp.Core.Playback;

namespace MusicApp.Linux.Ui;

/// <summary>
/// A small window with the song playing now: cover, title and artist, previous / play-pause / next, like,
/// a seek bar and a button back to the full app. Its size is remembered. "Keep on top" is offered on X11
/// only: on Wayland only the compositor may do that (GNOME: Super+Space → Always on Top).
/// </summary>
public sealed class MiniPlayer
{
    public const int DefaultWidth = 360, DefaultHeight = 120;

    private readonly UiContext _ui;
    private readonly IPlaybackController _player;
    private readonly WindowStateStore _sizes;
    private readonly Adw.Window _window;
    private readonly CoverArt _cover;
    private readonly Gtk.Label _title = Gtk.Label.New("Nothing playing");
    private readonly Gtk.Label _artist = Gtk.Label.New("");
    private readonly Gtk.Button _playPause = Gtk.Button.NewFromIconName("media-playback-start-symbolic");
    private readonly Gtk.Button _previous = Gtk.Button.NewFromIconName("media-skip-backward-symbolic");
    private readonly Gtk.Button _next = Gtk.Button.NewFromIconName("media-skip-forward-symbolic");
    private readonly Gtk.Scale _seek = Gtk.Scale.NewWithRange(Gtk.Orientation.Horizontal, 0, 1, 1);
    private readonly Gtk.ToggleButton _onTop = Gtk.ToggleButton.New();
    private readonly SeekScrubber _scrubber;
    private readonly LikeButton _like;
    private bool _ticking;

    public MiniPlayer(UiContext ui, ArtworkCache art, WindowStateStore sizes, Action showMain)
    {
        _ui = ui;
        _player = ui.Core.Player;
        _sizes = sizes;
        var player = _player;
        _scrubber = new SeekScrubber(p => player.Seek(p));
        _cover = new CoverArt(art, 88);
        _like = new LikeButton(ui);

        _window = Adw.Window.New();
        // One of the app's windows: the app's shortcuts (Ctrl+Q) work in it. Not transient for the main window,
        // which it stands in for: it is shown while that one is minimised or hidden in the tray.
        if (ui.Window.GetApplication() is { } app) _window.SetApplication(app);
        _window.SetTitle("MusicApp mini player");
        var (w, h) = sizes.Size("mini-player", DefaultWidth, DefaultHeight);
        _window.SetDefaultSize(w, h);
        _window.SetSizeRequest(300, 110);
        _window.SetHideOnClose(true);
        _window.AddCssClass("mini-player");
        _window.OnCloseRequest += (_, _) =>
        {
            SaveSize();
            return false;
        };

        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        _title.AddCssClass("now-title");
        _artist.AddCssClass("dim-label");
        _artist.AddCssClass("caption");
        foreach (var label in new[] { _title, _artist })
        {
            label.SetXalign(0);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            text.Append(label);
        }

        var open = Gtk.Button.NewFromIconName("view-fullscreen-symbolic");
        Flat(open, "Open MusicApp");
        open.OnClicked += (_, _) => showMain();
        _onTop.SetIconName("view-pin-symbolic");
        Flat(_onTop, "Keep on top");
        _onTop.OnToggled += (_, _) => KeepAbove.Set(_window, _onTop.GetActive());
        var close = Gtk.Button.NewFromIconName("window-close-symbolic");
        Flat(close, "Close");
        close.OnClicked += (_, _) => Hide();
        var top = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        top.Append(text);
        top.Append(_onTop);
        top.Append(open);
        top.Append(close);

        Flat(_previous, "Previous");
        _previous.OnClicked += (_, _) => _player.Previous();
        _playPause.AddCssClass("circular");
        _playPause.SetValign(Gtk.Align.Center);
        _playPause.OnClicked += (_, _) => _player.TogglePlayPause();
        Flat(_next, "Next");
        _next.OnClicked += (_, _) => _player.Next();
        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
        buttons.Append(_previous);
        buttons.Append(_playPause);
        buttons.Append(_next);
        buttons.Append(_like.Widget);
        _seek.SetHexpand(true);
        _seek.SetDrawValue(false);
        Accessibility.SetLabel(_seek, "Position");
        _seek.OnChangeValue += (_, args) =>
        {
            _scrubber.Moved(args.Value);
            return false;
        };
        _seek.SetMarginStart(-6);

        var right = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        right.SetHexpand(true);
        right.SetValign(Gtk.Align.Center);
        right.Append(top);
        right.Append(buttons);
        right.Append(_seek);

        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        content.SetMarginTop(10);
        content.SetMarginBottom(10);
        content.SetMarginStart(10);
        content.SetMarginEnd(6);
        content.Append(_cover.Widget);
        content.Append(right);

        // No title bar: the whole window drags (and double-click maximizes, which a mini player doesn't need).
        var handle = Gtk.WindowHandle.New();
        handle.SetChild(content);
        _window.SetContent(handle);
        _window.OnRealize += (_, _) => _onTop.SetVisible(KeepAbove.Supported(_window));
        KeyboardShortcuts.Attach(_window, ui.Core.Shortcuts);

        _player.Changed += (_, _) => UiThread.Post(Refresh);
        Refresh();
    }

    public Adw.Window Window => _window;

    public bool Visible => _window.GetVisible();

    public void Toggle()
    {
        if (Visible) Hide();
        else Show();
    }

    public void Show()
    {
        _window.Present();
        if (_onTop.GetActive()) KeepAbove.Set(_window, true);
    }

    public void Hide()
    {
        SaveSize();
        _window.SetVisible(false);
    }

    private void SaveSize()
    {
        _window.GetDefaultSize(out var w, out var h);
        if (w > 0 && h > 0) _sizes.Save("mini-player", w, h);
    }

    private static void Flat(Gtk.Button button, string tooltip)
    {
        button.AddCssClass("flat");
        button.SetValign(Gtk.Align.Center);
        button.SetTooltipText(tooltip);
        Accessibility.SetLabel(button, tooltip);
    }

    private void Refresh()
    {
        var now = _player.Current;
        _title.SetText(now?.Song.Title ?? "Nothing playing");
        _artist.SetText(now?.Song.Artist ?? "");
        _cover.Show(now?.ArtworkUrl);
        var playing = now?.IsPlaying == true;
        _playPause.SetIconName(playing ? "media-playback-pause-symbolic" : "media-playback-start-symbolic");
        _playPause.SetTooltipText(playing ? "Pause" : "Play");
        Accessibility.SetLabel(_playPause, playing ? "Pause" : "Play");
        foreach (var widget in new Gtk.Widget[] { _playPause, _previous, _next, _seek }) widget.SetSensitive(now is not null);
        ShowPosition(now);
        if (playing && !_ticking)
        {
            _ticking = true;
            UiThread.Every(500, () =>
            {
                var current = _player.Current;
                if (Visible) ShowPosition(current);
                _ticking = current?.IsPlaying == true;
                return _ticking;
            });
        }
    }

    private void ShowPosition(NowPlaying? now)
    {
        if (_scrubber.IsScrubbing) return;
        var duration = now is null ? TimeSpan.Zero : now.Duration > TimeSpan.Zero ? now.Duration : TimeSpan.FromMilliseconds(now.Song.DurationMs);
        _seek.SetRange(0, Math.Max(1, duration.TotalSeconds));
        _seek.SetValue(now?.Position.TotalSeconds ?? 0);
    }
}
