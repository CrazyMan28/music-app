using MusicApp.Core.Playback;

namespace MusicApp.Presentation.Shell;

/// <summary>What kind of control has keyboard focus when a key is pressed; the app maps its own control types.</summary>
public enum FocusedControl
{
    /// <summary>Nothing focused, or the window itself.</summary>
    None,
    /// <summary>A text box, search box or number box: plain keys type text.</summary>
    TextInput,
    /// <summary>A button or hyperlink: Space and Enter press it.</summary>
    Button,
    /// <summary>A toggle switch, check box or toggle button: Space flips it.</summary>
    Toggle,
    /// <summary>A combo box: Space opens it, the arrows pick.</summary>
    Selector,
    /// <summary>A slider: the arrows move it.</summary>
    Slider,
    /// <summary>A row of a list or a navigation entry: Space plays or pauses, like in Spotify.</summary>
    ListItem,
    Other,
}

/// <summary>
/// Turns a window's key presses into <see cref="PlayerShortcuts"/> calls. Shortcuts with Ctrl or Alt work
/// wherever the focus is, except the chords a text box uses to edit (<see cref="KeyChord.WorksWhileTyping"/>);
/// plain keys (Space, M, Shift+arrows) are left to a focused control that uses them itself, so typing and
/// pressing a focused button with Space keep working.
/// </summary>
public static class KeyRouting
{
    /// <summary>The shortcut key of a Win32 / WinUI virtual-key code, or null for keys shortcuts don't use.</summary>
    public static ShortcutKey? ToShortcutKey(int virtualKey) => virtualKey switch
    {
        0x20 => ShortcutKey.Space,
        0x25 => ShortcutKey.Left,
        0x26 => ShortcutKey.Up,
        0x27 => ShortcutKey.Right,
        0x28 => ShortcutKey.Down,
        0xBC => ShortcutKey.Comma,
        >= 0x30 and <= 0x39 => ShortcutKey.D0 + (virtualKey - 0x30),
        >= 0x60 and <= 0x69 => ShortcutKey.D0 + (virtualKey - 0x60),
        >= 0x41 and <= 0x5A => ShortcutKey.A + (virtualKey - 0x41),
        _ => null,
    };

    public static KeyModifiers Modifiers(bool ctrl, bool shift, bool alt) =>
        (ctrl ? KeyModifiers.Ctrl : KeyModifiers.None) |
        (shift ? KeyModifiers.Shift : KeyModifiers.None) |
        (alt ? KeyModifiers.Alt : KeyModifiers.None);

    /// <summary>Runs the shortcut for <paramref name="chord"/> unless the focused control should have the key.</summary>
    /// <param name="isRepeat">The key is held down (auto-repeat): only seeking and volume repeat; the rest are swallowed.</param>
    /// <returns>True when the key was used: mark the key event handled.</returns>
    public static bool Handle(PlayerShortcuts shortcuts, KeyChord chord, FocusedControl focus, bool isRepeat = false)
    {
        // A text box keeps its editing chords too (Ctrl+arrows, Ctrl+C...); other controls only their plain keys.
        if (focus == FocusedControl.TextInput ? !chord.WorksWhileTyping : !chord.HasCommandModifier && UsesPlainKeys(focus)) return false;
        if (isRepeat)
        {
            if (shortcuts.Map.Find(chord) is not { } action) return false;
            if (!Repeats(action)) return true;
        }
        return shortcuts.Handle(chord, typing: focus == FocusedControl.TextInput);
    }

    private static bool Repeats(ShortcutAction action) =>
        action is ShortcutAction.SeekForward10 or ShortcutAction.SeekBack10 or ShortcutAction.VolumeUp or ShortcutAction.VolumeDown;

    private static bool UsesPlainKeys(FocusedControl focus) =>
        focus is FocusedControl.Button or FocusedControl.Toggle or FocusedControl.Selector or FocusedControl.Slider;
}
