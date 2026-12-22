using MusicApp.Core.Playback;
using MusicApp.Presentation.Shell;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests.Shell;

public class KeyRoutingTests
{
    // Win32 virtual-key codes (WinUI's VirtualKey has the same values).
    [Theory]
    [InlineData(0x20, ShortcutKey.Space)]
    [InlineData(0x25, ShortcutKey.Left)]
    [InlineData(0x26, ShortcutKey.Up)]
    [InlineData(0x27, ShortcutKey.Right)]
    [InlineData(0x28, ShortcutKey.Down)]
    [InlineData(0xBC, ShortcutKey.Comma)]
    [InlineData(0x41, ShortcutKey.A)]
    [InlineData(0x4D, ShortcutKey.M)]
    [InlineData(0x5A, ShortcutKey.Z)]
    [InlineData(0x30, ShortcutKey.D0)]
    [InlineData(0x39, ShortcutKey.D9)]
    [InlineData(0x60, ShortcutKey.D0)] // numpad 0
    [InlineData(0x69, ShortcutKey.D9)] // numpad 9
    public void Virtual_keys_map_to_shortcut_keys(int virtualKey, ShortcutKey expected) =>
        Assert.Equal(expected, KeyRouting.ToShortcutKey(virtualKey));

    [Theory]
    [InlineData(0x10)] // Shift alone
    [InlineData(0x11)] // Ctrl alone
    [InlineData(0x12)] // Alt alone
    [InlineData(0x0D)] // Enter
    [InlineData(0x09)] // Tab
    [InlineData(0x70)] // F1
    public void Other_keys_are_not_shortcut_keys(int virtualKey) => Assert.Null(KeyRouting.ToShortcutKey(virtualKey));

    [Fact]
    public void Modifiers_combine()
    {
        Assert.Equal(KeyModifiers.None, KeyRouting.Modifiers(ctrl: false, shift: false, alt: false));
        Assert.Equal(KeyModifiers.Ctrl | KeyModifiers.Shift, KeyRouting.Modifiers(ctrl: true, shift: true, alt: false));
        Assert.Equal(KeyModifiers.Alt | KeyModifiers.Shift, KeyRouting.Modifiers(ctrl: false, shift: true, alt: true));
    }

    private static (FakePlayer Player, PlayerShortcuts Shortcuts) Create()
    {
        var player = new FakePlayer();
        return (player, new PlayerShortcuts(player));
    }

    [Theory]
    [InlineData(FocusedControl.None)]
    [InlineData(FocusedControl.Other)]
    [InlineData(FocusedControl.ListItem)]
    public void Space_plays_or_pauses_when_nothing_that_uses_it_has_focus(FocusedControl focus)
    {
        var (player, shortcuts) = Create();
        Assert.True(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Space, KeyModifiers.None), focus));
        Assert.Equal(["TogglePlayPause"], player.Calls);
    }

    // A focused button, switch or slider uses Space and the arrows itself (keyboard users press buttons with Space).
    [Theory]
    [InlineData(FocusedControl.TextInput)]
    [InlineData(FocusedControl.Button)]
    [InlineData(FocusedControl.Toggle)]
    [InlineData(FocusedControl.Selector)]
    [InlineData(FocusedControl.Slider)]
    public void Plain_keys_are_left_to_a_focused_control_that_uses_them(FocusedControl focus)
    {
        var (player, shortcuts) = Create();
        Assert.False(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Space, KeyModifiers.None), focus));
        Assert.False(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.M, KeyModifiers.None), focus));
        Assert.False(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Right, KeyModifiers.Shift), focus));
        Assert.Empty(player.Calls);
    }

    [Theory]
    [InlineData(FocusedControl.None)]
    [InlineData(FocusedControl.Button)]
    [InlineData(FocusedControl.Slider)]
    public void Ctrl_shortcuts_work_wherever_the_focus_is_but_a_text_box(FocusedControl focus)
    {
        var (player, shortcuts) = Create();
        Assert.True(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Right, KeyModifiers.Ctrl), focus));
        Assert.Equal(["Next"], player.Calls);
    }

    // Ctrl+Left/Right jump words, Ctrl+Shift+Down selects, Ctrl+A/C/V/X/Z/Y edit: a text box keeps them.
    [Fact]
    public void Text_editing_chords_go_to_a_focused_text_box()
    {
        var (player, shortcuts) = Create();
        player.Volume = 0.5;
        foreach (var chord in new[]
        {
            new KeyChord(ShortcutKey.Right, KeyModifiers.Ctrl), new KeyChord(ShortcutKey.Left, KeyModifiers.Ctrl),
            new KeyChord(ShortcutKey.Up, KeyModifiers.Ctrl), new KeyChord(ShortcutKey.Down, KeyModifiers.Ctrl),
            new KeyChord(ShortcutKey.Down, KeyModifiers.Ctrl | KeyModifiers.Shift),
        })
        {
            Assert.False(KeyRouting.Handle(shortcuts, chord, FocusedControl.TextInput), chord.ToString());
            Assert.False(KeyRouting.Handle(shortcuts, chord, FocusedControl.TextInput, isRepeat: true), chord.ToString());
        }
        Assert.Empty(player.Calls);
        Assert.Equal(0.5, player.Volume, 3);
    }

    [Fact]
    public void Unbound_keys_are_not_handled()
    {
        var (player, shortcuts) = Create();
        Assert.False(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Q, KeyModifiers.Ctrl), FocusedControl.None));
        Assert.Empty(player.Calls);
    }

    [Fact]
    public void App_actions_reach_the_app()
    {
        var (_, shortcuts) = Create();
        var requested = new List<ShortcutAction>();
        shortcuts.AppActionRequested += (_, a) => requested.Add(a);

        Assert.True(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.M, KeyModifiers.Ctrl), FocusedControl.TextInput));
        Assert.True(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Comma, KeyModifiers.Ctrl), FocusedControl.None));
        Assert.Equal([ShortcutAction.ToggleMiniPlayer, ShortcutAction.Settings], requested);
    }

    [Fact]
    public void Holding_Space_toggles_once()
    {
        var (player, shortcuts) = Create();
        var space = new KeyChord(ShortcutKey.Space, KeyModifiers.None);
        Assert.True(KeyRouting.Handle(shortcuts, space, FocusedControl.None));
        Assert.True(KeyRouting.Handle(shortcuts, space, FocusedControl.None, isRepeat: true)); // swallowed
        Assert.True(KeyRouting.Handle(shortcuts, space, FocusedControl.None, isRepeat: true));
        Assert.Equal(["TogglePlayPause"], player.Calls);
    }

    [Fact]
    public void Holding_a_seek_or_volume_key_repeats_it()
    {
        var (player, shortcuts) = Create();
        player.Volume = 0.5;
        var up = new KeyChord(ShortcutKey.Up, KeyModifiers.Ctrl);
        KeyRouting.Handle(shortcuts, up, FocusedControl.None);
        KeyRouting.Handle(shortcuts, up, FocusedControl.None, isRepeat: true);
        Assert.Equal(0.7, player.Volume, 3);
    }

    [Fact]
    public void A_repeated_key_left_to_the_focused_control_stays_with_it()
    {
        var (_, shortcuts) = Create();
        Assert.False(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Space, KeyModifiers.None), FocusedControl.Button, isRepeat: true));
        Assert.False(KeyRouting.Handle(shortcuts, new KeyChord(ShortcutKey.Q, KeyModifiers.Ctrl), FocusedControl.None, isRepeat: true));
    }

    [Fact]
    public void Holding_Ctrl_M_does_not_flicker_the_mini_player()
    {
        var (_, shortcuts) = Create();
        var count = 0;
        shortcuts.AppActionRequested += (_, _) => count++;
        var chord = new KeyChord(ShortcutKey.M, KeyModifiers.Ctrl);
        KeyRouting.Handle(shortcuts, chord, FocusedControl.None);
        KeyRouting.Handle(shortcuts, chord, FocusedControl.None, isRepeat: true);
        Assert.Equal(1, count);
    }
}
