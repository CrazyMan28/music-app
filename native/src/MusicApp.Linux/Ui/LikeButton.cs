using MusicApp.Core.Playback;

namespace MusicApp.Linux.Ui;

/// <summary>The star that likes the song playing now (adds it to Liked Songs). Follows the player and the library.</summary>
public sealed class LikeButton
{
    private readonly UiContext _ui;
    private readonly Gtk.Button _button = Gtk.Button.NewFromIconName("non-starred-symbolic");
    private long? _songId;
    private bool _liked;

    public LikeButton(UiContext ui)
    {
        _ui = ui;
        _button.AddCssClass("flat");
        _button.SetValign(Gtk.Align.Center);
        _button.SetTooltipText("Like");
        Accessibility.SetLabel(_button, "Like");
        _button.OnClicked += (_, _) => Toggle();
        ui.Core.Player.Changed += (_, _) => UiThread.Post(() => { if (_ui.Core.Player.Current?.Song.Id != _songId) Refresh(); });
        ui.Core.Library.Changed += (_, _) => UiThread.Post(Refresh);
        Refresh();
    }

    public Gtk.Button Widget => _button;

    public void Refresh()
    {
        var song = _ui.Core.Player.Current?.Song;
        _songId = song?.Id;
        _button.SetSensitive(song is not null);
        if (song is null)
        {
            Show(false);
            return;
        }
        _ui.Run(async () =>
        {
            var liked = await Task.Run(() => _ui.Core.Library.IsLikedAsync(song.Id));
            UiThread.Post(() => { if (_songId == song.Id) Show(liked); });
        }, "Could not read the like");
    }

    private void Show(bool liked)
    {
        _liked = liked;
        _button.SetIconName(liked ? "starred-symbolic" : "non-starred-symbolic");
        if (liked) _button.AddCssClass("liked");
        else _button.RemoveCssClass("liked");
        _button.SetTooltipText(liked ? "Unlike" : "Like");
        Accessibility.SetLabel(_button, liked ? "Unlike" : "Like");
    }

    /// <summary>Likes or unlikes the song playing now (also Alt+Shift+B).</summary>
    public void Toggle()
    {
        if (_ui.Core.Player.Current?.Song is not { } song) return;
        Show(!_liked);
        _ui.Run(() => Task.Run(() => _ui.Core.Library.ToggleLikeAsync(song.Id)), "Could not change the like");
    }
}
