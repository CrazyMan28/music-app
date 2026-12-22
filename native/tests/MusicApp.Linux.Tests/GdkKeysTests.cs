using MusicApp.Core.Playback;
using MusicApp.Linux.Ui;
using M = Gdk.ModifierType;

namespace MusicApp.Linux.Tests;

public sealed class GdkKeysTests
{
    [Theory]
    [InlineData(0x20u, M.NoModifierMask, ShortcutKey.Space, KeyModifiers.None)]
    [InlineData(0xff53u, M.ControlMask, ShortcutKey.Right, KeyModifiers.Ctrl)]
    [InlineData(0xff51u, M.ShiftMask, ShortcutKey.Left, KeyModifiers.Shift)]
    [InlineData(0xff52u, M.ControlMask, ShortcutKey.Up, KeyModifiers.Ctrl)]
    [InlineData(0xff54u, M.ControlMask | M.ShiftMask, ShortcutKey.Down, KeyModifiers.Ctrl | KeyModifiers.Shift)]
    [InlineData((uint)'m', M.NoModifierMask, ShortcutKey.M, KeyModifiers.None)]
    [InlineData((uint)'s', M.ControlMask, ShortcutKey.S, KeyModifiers.Ctrl)]
    [InlineData((uint)'B', M.AltMask | M.ShiftMask, ShortcutKey.B, KeyModifiers.Alt | KeyModifiers.Shift)]
    [InlineData((uint)',', M.ControlMask, ShortcutKey.Comma, KeyModifiers.Ctrl)]
    [InlineData((uint)'0', M.AltMask, ShortcutKey.D0, KeyModifiers.Alt)]
    [InlineData(0xff98u, M.ControlMask, ShortcutKey.Right, KeyModifiers.Ctrl)] // keypad Right
    [InlineData(0xffb7u, M.NoModifierMask, ShortcutKey.D7, KeyModifiers.None)] // keypad 7
    public void Maps_gdk_keys_to_chords(uint keyval, M state, ShortcutKey key, KeyModifiers mods) =>
        Assert.Equal(new KeyChord(key, mods), GdkKeys.ToChord(keyval, state));

    [Fact]
    public void Caps_lock_and_other_modifiers_are_ignored() =>
        Assert.Equal(new KeyChord(ShortcutKey.S, KeyModifiers.Ctrl), GdkKeys.ToChord('S', M.ControlMask | M.LockMask | M.Button1Mask));

    [Fact]
    public void A_shifted_symbol_uses_the_key_without_shift()
    {
        // Alt+Shift+0 on a US layout arrives as ')' with Shift; the keyboard's own key is '0'.
        Assert.Equal(new KeyChord(ShortcutKey.D0, KeyModifiers.Alt | KeyModifiers.Shift), GdkKeys.ToChord(')', M.AltMask | M.ShiftMask, unshiftedKeyval: '0'));
    }

    [Theory]
    [InlineData(0xffc2u)] // F5
    [InlineData(0xffe3u)] // Control_L on its own
    [InlineData(0xff0du)] // Return
    public void Other_keys_are_not_shortcuts(uint keyval) => Assert.Null(GdkKeys.ToChord(keyval, M.NoModifierMask));

    [Fact]
    public void Super_is_left_to_the_desktop() => Assert.Null(GdkKeys.ToChord('m', M.SuperMask));

    [Fact]
    public void Shortcut_help_lists_every_binding_once_per_action()
    {
        var rows = ShortcutHelp.Rows(ShortcutMap.Default);
        Assert.Contains(rows, r => r.Title == "Play or pause" && r.Keys.SequenceEqual(["Space"]));
        Assert.Contains(rows, r => r.Title == "Mute" && r.Keys.SequenceEqual(["M", "Ctrl+Shift+Down"]));
        Assert.Equal(rows.Count, rows.Select(r => r.Title).Distinct().Count());
        Assert.All(Enum.GetValues<ShortcutAction>(), a => Assert.Contains(rows, r => r.Action == a));
    }
}
