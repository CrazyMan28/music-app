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
        .cover-art { border-radius: 6px; background-color: alpha(currentColor, 0.08); }
        .mini-player .cover-art { border-radius: 8px; }
        .mini-player .now-title { font-weight: 700; }
        popover.sleep-menu button { font-weight: normal; }
        list.chat-messages { background: transparent; }
        label.chat-user { background: alpha(@accent_bg_color, 0.15); border-radius: 12px; padding: 8px 12px; }
        label.chat-assistant { background: alpha(@view_fg_color, 0.06); border-radius: 12px; padding: 8px 12px; }
        label.keycap { min-width: 20px; padding: 2px 6px; border-radius: 6px; font-size: smaller;
                       background-color: alpha(currentColor, 0.08); box-shadow: inset 0 -1px alpha(currentColor, 0.2); }
        """;

    public static void Load()
    {
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
    }
}
