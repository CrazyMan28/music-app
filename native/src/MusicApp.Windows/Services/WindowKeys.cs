using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using MusicApp.Core.Playback;
using MusicApp.Presentation.Shell;
using Windows.System;
using Windows.UI.Core;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Keyboard shortcuts for a window: every key pressed anywhere in <c>root</c> is offered to
/// <see cref="PlayerShortcuts"/> (through <see cref="KeyRouting"/>, which leaves typing and a focused button's
/// Space alone) before the focused control sees it.
/// </summary>
internal static class WindowKeys
{
    public static void Attach(UIElement root, PlayerShortcuts shortcuts)
    {
        // Preview (tunnelling): runs before the focused control, so a list doesn't eat Space or Ctrl+Right.
        root.PreviewKeyDown += (_, e) =>
        {
            try
            {
                OnKeyDown(root, shortcuts, e);
            }
            catch (Exception ex)
            {
                CrashLog.Error("Keyboard shortcut failed", ex);
            }
        };
    }

    private static void OnKeyDown(UIElement root, PlayerShortcuts shortcuts, KeyRoutedEventArgs e)
    {
        if (KeyRouting.ToShortcutKey((int)e.Key) is not { } key) return;
        var modifiers = KeyRouting.Modifiers(IsDown(VirtualKey.Control), IsDown(VirtualKey.Shift), IsDown(VirtualKey.Menu));
        var chord = new KeyChord(key, modifiers);
        var focus = Classify(root.XamlRoot is { } xamlRoot ? FocusManager.GetFocusedElement(xamlRoot) : null);
        var repeat = e.KeyStatus.WasKeyDown;
        if (!KeyRouting.Handle(shortcuts, chord, focus, repeat)) return;
        e.Handled = true;
        // UI tests read this line to check the key reached the player.
        if (!repeat) CrashLog.Info($"Shortcut {chord} → {shortcuts.Map.Find(chord)}");
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>The kind of control that has focus. Order matters: CheckBox and ToggleButton are buttons too.</summary>
    internal static FocusedControl Classify(object? focused) => focused switch
    {
        null => FocusedControl.None,
        TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox => FocusedControl.TextInput,
        ToggleSwitch or ToggleButton => FocusedControl.Toggle,
        ButtonBase => FocusedControl.Button,
        ComboBox or ComboBoxItem => FocusedControl.Selector,
        Slider => FocusedControl.Slider,
        NavigationViewItem or SelectorItem or ListViewBase => FocusedControl.ListItem,
        _ => FocusedControl.Other,
    };
}
