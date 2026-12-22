using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>What a tray menu item does; <see cref="None"/> is a separator.</summary>
public enum TrayCommand { None, PlayPause, Next, Previous, MiniPlayer, Show, Quit }

public sealed record TrayMenuItem(int Id, string Label, bool Enabled, TrayCommand Command)
{
    public bool IsSeparator => Command == TrayCommand.None;
}

/// <summary>The tray icon's menu and tooltip for what is playing. Ids never change (0 is the menu itself).</summary>
public static class TrayMenu
{
    public static IReadOnlyList<TrayMenuItem> Items(NowPlaying? now)
    {
        var loaded = now is not null;
        return
        [
            new(1, now?.IsPlaying == true ? "Pause" : "Play", loaded, TrayCommand.PlayPause),
            new(2, "Next", loaded, TrayCommand.Next),
            new(3, "Previous", loaded, TrayCommand.Previous),
            new(4, "", true, TrayCommand.None),
            new(5, "Mini player", true, TrayCommand.MiniPlayer),
            new(6, "Show MusicApp", true, TrayCommand.Show),
            new(7, "", true, TrayCommand.None),
            new(8, "Quit", true, TrayCommand.Quit),
        ];
    }

    public static (string Title, string Description) ToolTip(NowPlaying? now) =>
        now is null ? ("MusicApp", "") : (now.Song.Title, now.Song.Artist);
}
