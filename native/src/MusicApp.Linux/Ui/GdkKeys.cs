using MusicApp.Core.Playback;

namespace MusicApp.Linux.Ui;

/// <summary>Turns GDK key events into the engine's <see cref="KeyChord"/>s (keyvals from gdk/gdkkeysyms.h).</summary>
public static class GdkKeys
{
    private const uint Space = 0x20, KpSpace = 0xff80;
    private const uint Left = 0xff51, Up = 0xff52, Right = 0xff53, Down = 0xff54;
    private const uint KpLeft = 0xff96, KpUp = 0xff97, KpRight = 0xff98, KpDown = 0xff99;
    private const uint Kp0 = 0xffb0, Kp9 = 0xffb9;

    /// <param name="keyval">The event's keyval (with Shift applied, as GDK reports it).</param>
    /// <param name="state">The event's modifiers; only Ctrl, Shift and Alt count, and Super leaves the key to the desktop.</param>
    /// <param name="unshiftedKeyval">The same key without Shift (from the keymap), for layouts where Shift+0 types ')'.</param>
    /// <returns>Null for keys no shortcut can use.</returns>
    public static KeyChord? ToChord(uint keyval, Gdk.ModifierType state, uint? unshiftedKeyval = null)
    {
        if ((state & (Gdk.ModifierType.SuperMask | Gdk.ModifierType.HyperMask | Gdk.ModifierType.MetaMask)) != 0) return null;
        var mods = KeyModifiers.None;
        if (state.HasFlag(Gdk.ModifierType.ControlMask)) mods |= KeyModifiers.Ctrl;
        if (state.HasFlag(Gdk.ModifierType.ShiftMask)) mods |= KeyModifiers.Shift;
        if (state.HasFlag(Gdk.ModifierType.AltMask)) mods |= KeyModifiers.Alt;
        var key = Key(keyval) ?? (unshiftedKeyval is { } plain ? Key(plain) : null);
        return key is { } k ? new KeyChord(k, mods) : null;
    }

    private static ShortcutKey? Key(uint keyval) => keyval switch
    {
        Space or KpSpace => ShortcutKey.Space,
        Left or KpLeft => ShortcutKey.Left,
        Right or KpRight => ShortcutKey.Right,
        Up or KpUp => ShortcutKey.Up,
        Down or KpDown => ShortcutKey.Down,
        ',' => ShortcutKey.Comma,
        >= 'a' and <= 'z' => ShortcutKey.A + (int)(keyval - 'a'),
        >= 'A' and <= 'Z' => ShortcutKey.A + (int)(keyval - 'A'),
        >= '0' and <= '9' => ShortcutKey.D0 + (int)(keyval - '0'),
        >= Kp0 and <= Kp9 => ShortcutKey.D0 + (int)(keyval - Kp0),
        _ => null,
    };
}

/// <summary>A line of the Keyboard Shortcuts window: what it does and every key that does it.</summary>
public sealed record ShortcutHelpRow(ShortcutAction Action, string Title, IReadOnlyList<string> Keys);

public static class ShortcutHelp
{
    public static string Title(ShortcutAction action) => action switch
    {
        ShortcutAction.PlayPause => "Play or pause",
        ShortcutAction.Next => "Next song",
        ShortcutAction.Previous => "Previous song",
        ShortcutAction.SeekForward10 => "Forward 10 seconds",
        ShortcutAction.SeekBack10 => "Back 10 seconds",
        ShortcutAction.VolumeUp => "Volume up",
        ShortcutAction.VolumeDown => "Volume down",
        ShortcutAction.Mute => "Mute",
        ShortcutAction.ToggleShuffle => "Shuffle",
        ShortcutAction.CycleRepeat => "Repeat",
        ShortcutAction.LikeCurrent => "Like the song",
        ShortcutAction.Search => "Search",
        ShortcutAction.ToggleMiniPlayer => "Mini player",
        ShortcutAction.Library => "Library",
        ShortcutAction.Settings => "Settings",
        _ => action.ToString(),
    };

    /// <summary>Player actions are the ones <see cref="PlayerShortcuts"/> runs itself; the rest move around the app.</summary>
    public static bool IsPlayback(ShortcutAction action) => action < ShortcutAction.LikeCurrent;

    /// <summary>One row per action, in the enum's order, with its keys as menus write them.</summary>
    public static IReadOnlyList<ShortcutHelpRow> Rows(ShortcutMap map) =>
        Enum.GetValues<ShortcutAction>()
            .Select(a => new ShortcutHelpRow(a, Title(a), map.ChordsFor(a).Select(c => c.ToString()).ToList()))
            .ToList();
}
