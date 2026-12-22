using System.Runtime.InteropServices;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Ui;

/// <summary>
/// The player's keyboard shortcuts on a window: a capture-phase key controller turns key presses into
/// <see cref="KeyChord"/>s for <see cref="PlayerShortcuts.Handle"/>, before focused buttons or lists see them
/// (Space plays or pauses wherever the focus is), except that plain keys go to a text field being typed in.
/// </summary>
public static partial class KeyboardShortcuts
{
    public static void Attach(Gtk.Window window, PlayerShortcuts shortcuts)
    {
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        keys.OnKeyPressed += (controller, args) =>
        {
            var chord = GdkKeys.ToChord(args.Keyval, args.State, Unshifted(window, args.Keycode, args.State, controller.GetGroup()));
            if (chord is not { } c) return false;
            // Plain keys (Space, M) belong to a text field, and to a dialog's or menu's buttons.
            var focus = window.GetFocus();
            var typing = focus is Gtk.Editable
                || focus?.GetAncestor(Adw.Dialog.GetGType()) is not null
                || focus?.GetAncestor(Gtk.Popover.GetGType()) is not null;
            return shortcuts.Handle(c, typing);
        };
        window.AddController(keys);
    }

    /// <summary>The key's symbol without Shift (Shift+0 is ')' on a US keyboard, but still the 0 key).</summary>
    private static uint? Unshifted(Gtk.Window window, uint keycode, Gdk.ModifierType state, uint group)
    {
        if (!state.HasFlag(Gdk.ModifierType.ShiftMask)) return null;
        var display = window.GetDisplay().Handle.DangerousGetHandle();
        return gdk_display_translate_key(display, keycode, state & ~Gdk.ModifierType.ShiftMask, (int)group, out var keyval, out _, out _, out _)
            ? keyval
            : null;
    }

    [LibraryImport("libgtk-4.so.1")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool gdk_display_translate_key(IntPtr display, uint keycode, Gdk.ModifierType state, int group,
        out uint keyval, out int effectiveGroup, out int level, out Gdk.ModifierType consumed);

    /// <summary>The Keyboard Shortcuts window (Ctrl+?): every binding of the map, playback first.</summary>
    public static void ShowHelp(Gtk.Widget parent, ShortcutMap map)
    {
        var page = Adw.PreferencesPage.New();
        var rows = ShortcutHelp.Rows(map);
        foreach (var (title, playback) in new[] { ("Playback", true), ("Go to", false) })
        {
            var group = Adw.PreferencesGroup.New();
            group.SetTitle(title);
            foreach (var row in rows.Where(r => ShortcutHelp.IsPlayback(r.Action) == playback && r.Keys.Count > 0))
                group.Add(Row(row.Title, row.Keys));
            if (!playback)
            {
                group.Add(Row("Ask AI", ["Ctrl+Shift+A"]));
                group.Add(Row("Keyboard shortcuts", ["Ctrl+?"]));
                group.Add(Row("Quit", ["Ctrl+Q"]));
            }
            page.Add(group);
        }
        var view = Adw.ToolbarView.New();
        view.AddTopBar(Adw.HeaderBar.New());
        view.SetContent(page);
        var dialog = Adw.Dialog.New();
        dialog.SetTitle("Keyboard Shortcuts");
        dialog.SetContentWidth(440);
        dialog.SetContentHeight(620);
        dialog.SetChild(view);
        dialog.Present(parent);
    }

    private static Adw.ActionRow Row(string title, IReadOnlyList<string> keys)
    {
        var row = Adw.ActionRow.New();
        row.SetTitle(title);
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        box.SetValign(Gtk.Align.Center);
        for (var i = 0; i < keys.Count; i++)
        {
            if (i > 0)
            {
                var or = Gtk.Label.New("or");
                or.AddCssClass("dim-label");
                box.Append(or);
            }
            foreach (var part in Parts(keys[i]))
            {
                var cap = Gtk.Label.New(part);
                cap.AddCssClass("keycap");
                box.Append(cap);
            }
        }
        row.AddSuffix(box);
        Accessibility.SetLabel(row, $"{title}: {string.Join(" or ", keys)}");
        return row;
    }

    /// <summary>"Ctrl+Shift+Down" → Ctrl, Shift, ↓ ("Ctrl++" style chords keep their plus).</summary>
    private static IEnumerable<string> Parts(string chord)
    {
        var parts = chord.EndsWith("++", StringComparison.Ordinal) ? [.. chord[..^2].Split('+'), "+"] : chord.Split('+');
        return parts.Select(p => p switch { "Left" => "←", "Right" => "→", "Up" => "↑", "Down" => "↓", _ => p });
    }
}
