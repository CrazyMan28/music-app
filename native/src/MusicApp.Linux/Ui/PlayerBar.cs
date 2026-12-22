using MusicApp.Core.Playback;

namespace MusicApp.Linux.Ui;

/// <summary>
/// The player along the bottom of the window: song and artist, like, previous / play-pause / next,
/// a seek bar with times, shuffle, repeat and volume.
/// </summary>
public sealed class PlayerBar
{
    private readonly UiContext _ui;
    private readonly IPlaybackController _player;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 18);
    private readonly Gtk.Label _title = Gtk.Label.New("Nothing playing");
    private readonly Gtk.Label _artist = Gtk.Label.New("");
    private readonly Gtk.Button _like = Gtk.Button.NewFromIconName("non-starred-symbolic");
    private readonly Gtk.ToggleButton _shuffle = Gtk.ToggleButton.New();
    private readonly Gtk.Button _previous = Gtk.Button.NewFromIconName("media-skip-backward-symbolic");
    private readonly Gtk.Button _playPause = Gtk.Button.NewFromIconName("media-playback-start-symbolic");
    private readonly Gtk.Button _next = Gtk.Button.NewFromIconName("media-skip-forward-symbolic");
    private readonly Gtk.Button _repeat = Gtk.Button.NewFromIconName("media-playlist-repeat-symbolic");
    private readonly Gtk.Scale _seek = Gtk.Scale.NewWithRange(Gtk.Orientation.Horizontal, 0, 1, 1);
    private readonly Gtk.Label _position = Gtk.Label.New("0:00");
    private readonly Gtk.Label _duration = Gtk.Label.New("0:00");
    private readonly Gtk.Scale _volume = Gtk.Scale.NewWithRange(Gtk.Orientation.Horizontal, 0, 1, 0.05);
    private readonly Gtk.Image _volumeIcon = Gtk.Image.NewFromIconName("audio-volume-high-symbolic");
    private readonly Gtk.Box _nowPlaying = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Box _volumeBox = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
    private long? _likedSongId;
    private bool _liked;
    private bool _updating;
    private bool _ticking;
    private readonly SeekScrubber _scrubber;

    public PlayerBar(UiContext ui)
    {
        _ui = ui;
        _player = ui.Core.Player;
        var player = _player;
        _scrubber = new SeekScrubber(position => player.Seek(position));
        _root.AddCssClass("player-bar");

        // Now playing
        var nowPlaying = _nowPlaying;
        nowPlaying.SetSizeRequest(240, -1);
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetValign(Gtk.Align.Center);
        text.SetHexpand(true);
        _title.AddCssClass("now-title");
        _artist.AddCssClass("dim-label");
        _artist.AddCssClass("caption");
        foreach (var label in new[] { _title, _artist })
        {
            label.SetXalign(0);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            label.SetMaxWidthChars(28);
            text.Append(label);
        }
        Flat(_like, "Like");
        _like.OnClicked += (_, _) => ToggleLike();
        nowPlaying.Append(text);
        nowPlaying.Append(_like);

        // Transport and seek
        var center = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        center.SetHexpand(true);
        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        buttons.SetHalign(Gtk.Align.Center);
        _shuffle.SetIconName("media-playlist-shuffle-symbolic");
        Flat(_shuffle, "Shuffle");
        _shuffle.OnToggled += (_, _) => { if (!_updating) _player.Shuffle = _shuffle.GetActive(); };
        Flat(_previous, "Previous");
        _previous.OnClicked += (_, _) => _player.Previous();
        _playPause.AddCssClass("circular");
        _playPause.AddCssClass("suggested-action");
        _playPause.AddCssClass("play-button");
        _playPause.SetValign(Gtk.Align.Center);
        _playPause.SetTooltipText("Play");
        _playPause.OnClicked += (_, _) => _player.TogglePlayPause();
        Flat(_next, "Next");
        _next.OnClicked += (_, _) => _player.Next();
        Flat(_repeat, "Repeat: off");
        _repeat.OnClicked += (_, _) => _player.Repeat = _player.Repeat switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off,
        };
        foreach (var w in new Gtk.Widget[] { _shuffle, _previous, _playPause, _next, _repeat }) buttons.Append(w);

        var seekRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        _position.AddCssClass("time");
        _position.AddCssClass("dim-label");
        _position.AddCssClass("caption");
        _duration.AddCssClass("time");
        _duration.AddCssClass("dim-label");
        _duration.AddCssClass("caption");
        _seek.SetHexpand(true);
        _seek.SetDrawValue(false);
        Accessibility.SetLabel(_seek, "Position");
        _seek.OnChangeValue += (_, args) =>
        {
            // Seeks once the slider stops moving; meanwhile only the time label follows it.
            _scrubber.Moved(args.Value);
            _position.SetText(Format.Duration(TimeSpan.FromSeconds(Math.Max(0, args.Value))));
            return false;
        };
        seekRow.Append(_position);
        seekRow.Append(_seek);
        seekRow.Append(_duration);
        center.Append(buttons);
        center.Append(seekRow);

        // Volume
        var volume = _volumeBox;
        volume.SetValign(Gtk.Align.Center);
        _volume.SetSizeRequest(110, -1);
        _volume.SetDrawValue(false);
        Accessibility.SetLabel(_volume, "Volume");
        _volume.OnValueChanged += (_, _) =>
        {
            ShowVolumeIcon(_volume.GetValue());
            if (!_updating) _player.Volume = _volume.GetValue();
        };
        volume.Append(_volumeIcon);
        volume.Append(_volume);

        _root.Append(nowPlaying);
        _root.Append(center);
        _root.Append(volume);

        _player.Changed += (_, _) => UiThread.Post(Refresh);
        ui.Core.Library.Changed += (_, _) => UiThread.Post(RefreshLike);
        Refresh();
    }

    public Gtk.Widget Widget => _root;

    /// <summary>On a narrow window: no volume slider (the system's is still there), a narrower song title.</summary>
    public void AddNarrowSetters(Adw.Breakpoint narrow)
    {
        narrow.AddSetter(_volumeBox, "visible", new GObject.Value(false));
        narrow.AddSetter(_nowPlaying, "width-request", new GObject.Value(110));
        narrow.AddSetter(_like, "visible", new GObject.Value(false));
    }

    private static void Flat(Gtk.Button button, string tooltip)
    {
        button.AddCssClass("flat");
        button.SetValign(Gtk.Align.Center);
        button.SetTooltipText(tooltip);
    }

    private void Refresh()
    {
        var now = _player.Current;
        _updating = true;
        try
        {
            _title.SetText(now?.Song.Title ?? "Nothing playing");
            _artist.SetText(now?.Song.Artist ?? "");
            _playPause.SetIconName(now?.IsPlaying == true ? "media-playback-pause-symbolic" : "media-playback-start-symbolic");
            _playPause.SetTooltipText(now?.IsPlaying == true ? "Pause" : "Play");
            Accessibility.SetLabel(_playPause, now?.IsPlaying == true ? "Pause" : "Play");
            foreach (var w in new Gtk.Widget[] { _playPause, _previous, _next, _seek, _like }) w.SetSensitive(now is not null);
            _shuffle.SetActive(_player.Shuffle);
            var (icon, label) = _player.Repeat switch
            {
                RepeatMode.All => ("media-playlist-repeat-symbolic", "Repeat: all"),
                RepeatMode.One => ("media-playlist-repeat-song-symbolic", "Repeat: this song"),
                _ => ("media-playlist-repeat-symbolic", "Repeat: off"),
            };
            _repeat.SetIconName(icon);
            _repeat.SetTooltipText(label);
            if (_player.Repeat == RepeatMode.Off) _repeat.RemoveCssClass("accent");
            else _repeat.AddCssClass("accent");
            if (Math.Abs(_volume.GetValue() - _player.Volume) > 0.001) _volume.SetValue(_player.Volume);
            ShowVolumeIcon(_player.Volume);
        }
        finally
        {
            _updating = false;
        }
        ShowPosition(now);
        if (now?.Song.Id != _likedSongId) RefreshLike();
        if (now?.IsPlaying == true && !_ticking)
        {
            _ticking = true;
            UiThread.Every(250, () =>
            {
                var current = _player.Current;
                ShowPosition(current);
                _ticking = current?.IsPlaying == true;
                return _ticking;
            });
        }
    }

    private void ShowPosition(NowPlaying? now)
    {
        var duration = now is null ? TimeSpan.Zero : now.Duration > TimeSpan.Zero ? now.Duration : TimeSpan.FromMilliseconds(now.Song.DurationMs);
        var position = now?.Position ?? TimeSpan.Zero;
        _duration.SetText(Format.Duration(duration));
        if (_scrubber.IsScrubbing) return; // the user is dragging the slider: don't pull it back
        _seek.SetRange(0, Math.Max(1, duration.TotalSeconds));
        _seek.SetValue(position.TotalSeconds);
        _position.SetText(Format.Duration(position));
    }

    private void ShowVolumeIcon(double v) =>
        _volumeIcon.SetFromIconName(v <= 0 ? "audio-volume-muted-symbolic" : v < 0.34 ? "audio-volume-low-symbolic" : v < 0.67 ? "audio-volume-medium-symbolic" : "audio-volume-high-symbolic");

    private void RefreshLike()
    {
        var song = _player.Current?.Song;
        _likedSongId = song?.Id;
        if (song is null)
        {
            ShowLike(false);
            return;
        }
        _ui.Run(async () =>
        {
            var liked = await Task.Run(() => _ui.Core.Library.IsLikedAsync(song.Id));
            if (_likedSongId == song.Id) ShowLike(liked);
        }, "Could not read the like");
    }

    private void ShowLike(bool liked)
    {
        _liked = liked;
        _like.SetIconName(liked ? "starred-symbolic" : "non-starred-symbolic");
        if (liked) _like.AddCssClass("liked");
        else _like.RemoveCssClass("liked");
        _like.SetTooltipText(liked ? "Unlike" : "Like");
    }

    private void ToggleLike()
    {
        if (_player.Current?.Song is not { } song) return;
        ShowLike(!_liked);
        _ui.Run(() => _ui.Core.Library.ToggleLikeAsync(song.Id), "Could not change the like");
    }
}
