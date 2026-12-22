using MusicApp.Core.Playback;

namespace MusicApp.Presentation.Shell;

/// <summary>One line of Settings → Keyboard shortcuts.</summary>
public sealed record ShortcutRow(ShortcutAction Action, string Label, string Keys);

/// <summary>The keyboard shortcuts as Settings lists them: one row per action, in a fixed order.</summary>
public static class ShortcutList
{
    public static IReadOnlyList<ShortcutRow> Rows(ShortcutMap map) =>
        Enum.GetValues<ShortcutAction>()
            .Select(action => (action, chords: map.ChordsFor(action)))
            .Where(x => x.chords.Count > 0)
            .Select(x => new ShortcutRow(x.action, Label(x.action), string.Join(" or ", x.chords.Select(c => c.ToString()))))
            .ToList();

    public static string Label(ShortcutAction action) => action switch
    {
        ShortcutAction.PlayPause => "Play or pause",
        ShortcutAction.Next => "Next song",
        ShortcutAction.Previous => "Previous song",
        ShortcutAction.SeekForward10 => "Forward 10 seconds",
        ShortcutAction.SeekBack10 => "Back 10 seconds",
        ShortcutAction.VolumeUp => "Volume up",
        ShortcutAction.VolumeDown => "Volume down",
        ShortcutAction.Mute => "Mute or unmute",
        ShortcutAction.ToggleShuffle => "Shuffle on or off",
        ShortcutAction.CycleRepeat => "Repeat: off, all, one song",
        ShortcutAction.LikeCurrent => "Like the song that's playing",
        ShortcutAction.Search => "Go to Search",
        ShortcutAction.ToggleMiniPlayer => "Mini player",
        ShortcutAction.Library => "Go to Library",
        ShortcutAction.Settings => "Open Settings",
        _ => action.ToString(),
    };
}
