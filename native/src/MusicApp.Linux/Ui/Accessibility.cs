using System.Runtime.InteropServices;

namespace MusicApp.Linux.Ui;

/// <summary>
/// Accessible names for icon-only buttons and unlabeled controls, so screen readers (and the smoke
/// test, through AT-SPI) can find them. gtk_accessible_update_property is variadic, so the generated
/// bindings skip it; it is called directly with one property and the -1 terminator.
/// </summary>
public static partial class Accessibility
{
    public static void SetLabel(Gtk.Widget widget, string label) =>
        gtk_accessible_update_property(widget.Handle.DangerousGetHandle(), (int)Gtk.AccessibleProperty.Label, label, -1);

    [LibraryImport("libgtk-4.so.1", StringMarshalling = StringMarshalling.Utf8)]
    private static partial void gtk_accessible_update_property(IntPtr accessible, int property, string value, int terminator);
}
