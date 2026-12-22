using System.Runtime.InteropServices;

namespace MusicApp.Linux.Ui;

/// <summary>
/// "Always on top" for a window. GTK 4 dropped gtk_window_set_keep_above, and Wayland lets only the compositor
/// decide (GNOME: Super+Space or the title bar's menu → Always on Top). On X11 the window manager is asked with
/// the EWMH <c>_NET_WM_STATE_ABOVE</c> message, which Mutter, KWin, Xfwm, Muffin and Openbox honour.
/// </summary>
public static partial class KeepAbove
{
    private const int ClientMessage = 33;
    private const long SubstructureNotifyMask = 1L << 19, SubstructureRedirectMask = 1L << 20;

    /// <summary>True when this window can be kept on top by the app (an X11 session).</summary>
    public static bool Supported(Gtk.Window window) =>
        window.GetDisplay().GetType().Name == "X11Display" || GTypeName(window.GetDisplay().Handle.DangerousGetHandle()) == "GdkX11Display";

    /// <summary>Asks the window manager to keep <paramref name="window"/> above others (or not). False when it can't be asked.</summary>
    public static bool Set(Gtk.Window window, bool above)
    {
        if (!Supported(window) || window.GetSurface() is not { } surface) return false;
        try
        {
            var xdisplay = gdk_x11_display_get_xdisplay(window.GetDisplay().Handle.DangerousGetHandle());
            var xid = gdk_x11_surface_get_xid(surface.Handle.DangerousGetHandle());
            if (xdisplay == IntPtr.Zero || xid == 0) return false;
            var state = XInternAtom(xdisplay, "_NET_WM_STATE", 0);
            var aboveAtom = XInternAtom(xdisplay, "_NET_WM_STATE_ABOVE", 0);
            var ev = new byte[192]; // XEvent
            void Put(int offset, long value) => BitConverter.TryWriteBytes(ev.AsSpan(offset, 8), value);
            BitConverter.TryWriteBytes(ev.AsSpan(0, 4), ClientMessage);
            BitConverter.TryWriteBytes(ev.AsSpan(16, 4), 1); // send_event
            Put(24, xdisplay);
            Put(32, (long)xid);
            Put(40, (long)state);
            BitConverter.TryWriteBytes(ev.AsSpan(48, 4), 32); // format
            Put(56, above ? 1 : 0); // _NET_WM_STATE_ADD / _REMOVE
            Put(64, (long)aboveAtom);
            Put(72, 0);
            Put(80, 1); // from a normal application
            var root = XDefaultRootWindow(xdisplay);
            XSendEvent(xdisplay, root, 0, SubstructureRedirectMask | SubstructureNotifyMask, ev);
            XFlush(xdisplay);
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static string? GTypeName(IntPtr instance)
    {
        if (instance == IntPtr.Zero) return null;
        var gtype = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance)); // GTypeInstance → GTypeClass → GType
        return Marshal.PtrToStringUTF8(g_type_name(gtype));
    }

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial IntPtr g_type_name(IntPtr type);

    [LibraryImport("libgtk-4.so.1")]
    private static partial IntPtr gdk_x11_display_get_xdisplay(IntPtr display);

    [LibraryImport("libgtk-4.so.1")]
    private static partial ulong gdk_x11_surface_get_xid(IntPtr surface);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial ulong XInternAtom(IntPtr display, string name, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial ulong XDefaultRootWindow(IntPtr display);

    [LibraryImport("libX11.so.6")]
    private static partial int XSendEvent(IntPtr display, ulong window, int propagate, long mask, byte[] ev);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(IntPtr display);
}
