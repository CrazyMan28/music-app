namespace MusicApp.Linux.Ui;

/// <summary>The few style tweaks on top of libadwaita's stylesheet.</summary>
public static class Styles
{
    private const string Css = """
        .song-row { padding: 6px 6px 6px 12px; }
        .song-row .title { font-weight: 600; }
        .song-row .duration { font-feature-settings: "tnum"; min-width: 44px; }
        button.liked { color: @accent_color; }
        .player-bar { padding: 6px 12px; }
        .player-bar .now-title { font-weight: 700; }
        .player-bar .time { font-feature-settings: "tnum"; min-width: 44px; }
        .player-bar .play-button { min-width: 42px; min-height: 42px; }
        """;

    public static void Load()
    {
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
    }
}
