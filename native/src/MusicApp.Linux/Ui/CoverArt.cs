namespace MusicApp.Linux.Ui;

/// <summary>A song's cover at a fixed size: loaded from the <see cref="ArtworkCache"/> off the UI thread, a music note meanwhile.</summary>
public sealed class CoverArt
{
    private readonly ArtworkCache _cache;
    // The picture is an overlay child: overlays take the size of the main child and never ask for more,
    // so a 480×360 thumbnail can't make the player bar taller. The placeholder is the main child.
    private readonly Gtk.Overlay _stack = Gtk.Overlay.New();
    private readonly Gtk.Image _placeholder = Gtk.Image.NewFromIconName("folder-music-symbolic");
    private readonly Gtk.Picture _picture = Gtk.Picture.New();
    private string? _url;

    public CoverArt(ArtworkCache cache, int size)
    {
        _cache = cache;
        _stack.SetSizeRequest(size, size);
        _stack.SetValign(Gtk.Align.Center);
        _stack.SetHalign(Gtk.Align.Center);
        _stack.SetOverflow(Gtk.Overflow.Hidden);
        _stack.AddCssClass("cover-art");
        _placeholder.SetPixelSize(size / 2);
        _placeholder.AddCssClass("dim-label");
        _placeholder.SetSizeRequest(size, size);
        _stack.SetChild(_placeholder);
        _picture.SetContentFit(Gtk.ContentFit.Cover);
        _picture.SetCanShrink(true);
        _picture.SetVisible(false);
        _stack.AddOverlay(_picture);
        _stack.SetClipOverlay(_picture, true);
        Accessibility.SetLabel(_stack, "Cover");
    }

    public Gtk.Widget Widget => _stack;

    /// <summary>Shows the cover at <paramref name="url"/> (null: the placeholder).</summary>
    public void Show(string? url)
    {
        if (url == _url) return;
        _url = url;
        if (url is null)
        {
            ShowPlaceholder(true);
            return;
        }
        if (_cache.Cached(url) is { } file)
        {
            Set(file);
            return;
        }
        ShowPlaceholder(true);
        UiThread.Run(async () =>
        {
            var downloaded = await Task.Run(() => _cache.GetAsync(url));
            if (downloaded is not null) UiThread.Post(() => { if (_url == url) Set(downloaded); });
        });
    }

    private void Set(string file)
    {
        try
        {
            _picture.SetFilename(file);
            ShowPlaceholder(false);
        }
        catch (Exception e)
        {
            App.AppLog.Warn($"Could not show the cover {file}: {e.Message}");
            ShowPlaceholder(true);
        }
    }

    private void ShowPlaceholder(bool show)
    {
        _picture.SetVisible(!show);
        _placeholder.SetOpacity(show ? 1 : 0);
    }
}
