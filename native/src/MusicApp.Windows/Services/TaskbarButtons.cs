using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MusicApp.Presentation;
using MusicApp.Presentation.Shell;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Previous, Play/Pause and Next under the taskbar thumbnail of the main window (ITaskbarList3
/// ThumbBarAddButtons), like Media Player and Spotify. The buttons' clicks arrive as WM_COMMAND
/// (THBN_CLICKED), so the window is subclassed (comctl32 SetWindowSubclass, which chains with any other subclass
/// and is removed without disturbing them); Explorer restarts and the window being hidden to
/// the tray recreate the taskbar button, which "TaskbarButtonCreated" announces, and the buttons are added
/// again then. The icons are drawn in code (<see cref="TaskbarGlyphs"/>) in the colour of the taskbar's own
/// theme (<see cref="TaskbarTheme"/>), and drawn again when Windows switches light/dark. The COM calls go through the
/// interface's vtable with function pointers, so no COM interop marshalling is involved. Never throws:
/// the buttons are a nicety.
/// </summary>
internal sealed unsafe partial class TaskbarButtons : IDisposable
{
    private const uint PreviousId = 1, PlayPauseId = 2, NextId = 3;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const int THBN_CLICKED = 0x1800;
    private const uint THB_ICON = 0x2, THB_TOOLTIP = 0x4, THB_FLAGS = 0x8;
    private const uint THBF_ENABLED = 0x0, THBF_DISABLED = 0x1;
    private const uint WM_NCDESTROY = 0x0082;
    /// <summary>This class's id among the window's subclasses.</summary>
    private const nuint SubclassId = 0x4D415442; // "MATB"
    private const int SM_CXSMICON = 49;

    // ITaskbarList3 vtable slots (IUnknown 0-2, ITaskbarList 3-7, ITaskbarList2 8, ITaskbarList3 9-20).
    private const int SlotRelease = 2, SlotHrInit = 3, SlotThumbBarAddButtons = 15, SlotThumbBarUpdateButtons = 16;

    private static readonly Guid ClsidTaskbarList = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    private static readonly Guid IidTaskbarList3 = new("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf");

    /// <summary>The one instance, for the static window procedure.</summary>
    private static TaskbarButtons? s_current;

    private readonly nint _hwnd;
    private readonly PlayerViewModel _player;
    private readonly uint _taskbarButtonCreated;
    private Dictionary<TaskbarGlyph, nint> _icons = [];
    private nint _taskbar;
    private bool _subclassed;
    private bool _added;
    private bool _disposed;

    private TaskbarButtons(nint hwnd, PlayerViewModel player)
    {
        _hwnd = hwnd;
        _player = player;
        _taskbarButtonCreated = RegisterWindowMessageW("TaskbarButtonCreated");
    }

    /// <summary>Adds the buttons to <paramref name="hwnd"/>'s taskbar thumbnail; null if Windows has no taskbar list.</summary>
    public static TaskbarButtons? Create(nint hwnd, PlayerViewModel player)
    {
        try
        {
            var buttons = new TaskbarButtons(hwnd, player);
            if (!buttons.Start())
            {
                buttons.Dispose();
                return null;
            }
            return buttons;
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not add the taskbar buttons", ex);
            return null;
        }
    }

    private bool Start()
    {
        var clsid = ClsidTaskbarList;
        var iid = IidTaskbarList3;
        nint taskbar;
        var hr = CoCreateInstance(&clsid, 0, 1 /* CLSCTX_INPROC_SERVER */, &iid, &taskbar);
        _taskbar = taskbar;
        if (hr < 0 || _taskbar == 0)
        {
            CrashLog.Info($"No taskbar list (0x{hr:X8}): no taskbar buttons");
            return false;
        }
        hr = Call(SlotHrInit);
        if (hr < 0)
        {
            CrashLog.Info($"Taskbar list did not start (0x{hr:X8}): no taskbar buttons");
            return false;
        }

        _icons = MakeIcons();

        s_current = this;
        _subclassed = SetWindowSubclass(_hwnd, SubclassProcPointer, SubclassId, 0);
        if (!_subclassed)
        {
            s_current = null;
            CrashLog.Info("Could not watch the window for taskbar button clicks");
            return false;
        }

        AddOrUpdate(); // the taskbar button already exists (the window was shown before this)
        _player.PropertyChanged += OnPlayerChanged;
        CrashLog.Info("Taskbar buttons added");
        return true;
    }

    /// <summary>The four symbols at the small-icon size, dark on a light taskbar and white on a dark one.</summary>
    private Dictionary<TaskbarGlyph, nint> MakeIcons()
    {
        var size = GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForWindow(_hwnd));
        if (size <= 0) size = 16;
        var rgb = TaskbarTheme.SymbolColor(LightTaskbar());
        var icons = new Dictionary<TaskbarGlyph, nint>();
        foreach (var glyph in Enum.GetValues<TaskbarGlyph>()) icons[glyph] = MakeIcon(glyph, size, rgb);
        return icons;
    }

    /// <summary>The taskbar's theme (not the app's): HKCU\...\Themes\Personalize SystemUsesLightTheme.</summary>
    private static bool LightTaskbar()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(TaskbarTheme.PersonalizeKey);
            return TaskbarTheme.SystemUsesLightTheme(key?.GetValue(TaskbarTheme.SystemUsesLightThemeValue));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Windows switched light/dark: redraw the symbols for the new taskbar colour.</summary>
    private void OnThemeChanged()
    {
        if (_disposed || _taskbar == 0) return;
        var old = _icons;
        _icons = MakeIcons();
        AddOrUpdate();
        foreach (var icon in old.Values) if (icon != 0) DestroyIcon(icon); // the buttons now show the new ones
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.IsPlaying) or nameof(PlayerViewModel.HasSong)) AddOrUpdate();
    }

    private void AddOrUpdate()
    {
        if (_disposed || _taskbar == 0) return;
        try
        {
            var buttons = stackalloc THUMBBUTTON[3];
            var enabled = _player.HasSong ? THBF_ENABLED : THBF_DISABLED;
            Fill(&buttons[0], PreviousId, TaskbarGlyph.Previous, "Previous", enabled);
            Fill(&buttons[1], PlayPauseId, _player.IsPlaying ? TaskbarGlyph.Pause : TaskbarGlyph.Play, _player.PlayPauseLabel, enabled);
            Fill(&buttons[2], NextId, TaskbarGlyph.Next, "Next", enabled);
            var hr = CallButtons(_added ? SlotThumbBarUpdateButtons : SlotThumbBarAddButtons, buttons);
            // Added once per taskbar button; if it already has them, update instead.
            if (hr < 0 && !_added) hr = CallButtons(SlotThumbBarUpdateButtons, buttons);
            if (hr >= 0) _added = true;
            else CrashLog.Info($"Taskbar buttons not updated (0x{hr:X8})");
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not update the taskbar buttons", ex);
        }
    }

    private void Fill(THUMBBUTTON* button, uint id, TaskbarGlyph glyph, string tip, uint flags)
    {
        button->dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS;
        button->iId = id;
        button->iBitmap = 0;
        button->hIcon = _icons.TryGetValue(glyph, out var icon) ? icon : 0;
        button->dwFlags = flags;
        var length = Math.Min(tip.Length, 259);
        for (var i = 0; i < length; i++) button->szTip[i] = tip[i];
        button->szTip[length] = 0;
    }

    private void OnClicked(uint id)
    {
        switch (id)
        {
            case PreviousId: _player.PreviousCommand.Execute(null); break;
            case PlayPauseId: _player.PlayPauseCommand.Execute(null); break;
            case NextId: _player.NextCommand.Execute(null); break;
        }
    }

    private static nint SubclassProcPointer => (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint>)&SubclassProc;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint refData)
    {
        var self = s_current;
        if (self is null || !self._subclassed) return DefSubclassProc(hwnd, message, wParam, lParam);
        try
        {
            if (message == WM_NCDESTROY)
            {
                // The window is going: a subclass must remove itself now.
                RemoveWindowSubclass(hwnd, SubclassProcPointer, SubclassId);
                self._subclassed = false;
                return DefSubclassProc(hwnd, message, wParam, lParam);
            }
            if (message == WM_COMMAND && ((wParam.ToInt64() >> 16) & 0xFFFF) == THBN_CLICKED)
            {
                self.OnClicked((uint)(wParam.ToInt64() & 0xFFFF));
                return 0;
            }
            if (message == WM_SETTINGCHANGE && lParam != 0 && TaskbarTheme.IsThemeChange(Marshal.PtrToStringUni(lParam)))
            {
                self.OnThemeChanged();
            }
            if (self._taskbarButtonCreated != 0 && message == self._taskbarButtonCreated)
            {
                // A new taskbar button (Explorer restarted, or the window came back from the tray).
                self._added = false;
                self.AddOrUpdate();
            }
        }
        catch (Exception ex)
        {
            CrashLog.Error("Taskbar button message failed", ex);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private int Call(int slot)
    {
        var vtable = *(nint**)_taskbar;
        return ((delegate* unmanaged[Stdcall]<nint, int>)vtable[slot])(_taskbar);
    }

    private int CallButtons(int slot, THUMBBUTTON* buttons)
    {
        var vtable = *(nint**)_taskbar;
        return ((delegate* unmanaged[Stdcall]<nint, nint, uint, THUMBBUTTON*, int>)vtable[slot])(_taskbar, _hwnd, 3, buttons);
    }

    /// <summary>An HICON from the drawn symbol (32-bit with alpha; the AND mask is unused but required).</summary>
    private static nint MakeIcon(TaskbarGlyph glyph, int size, uint rgb)
    {
        var pixels = TaskbarGlyphs.Render(glyph, size, rgb);
        var color = MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray(); // BGRA, top row first
        var mask = new byte[(size + 15) / 16 * 2 * size];
        fixed (byte* andBits = mask)
        fixed (byte* xorBits = color)
        {
            return CreateIcon(0, size, size, 1, 32, andBits, xorBits);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _player.PropertyChanged -= OnPlayerChanged;
        try
        {
            // Takes out only this subclass, whatever was added after it (unlike restoring GWLP_WNDPROC).
            if (_subclassed && RemoveWindowSubclass(_hwnd, SubclassProcPointer, SubclassId)) _subclassed = false;
            if (s_current == this) s_current = null;
            if (_taskbar != 0)
            {
                var vtable = *(nint**)_taskbar;
                ((delegate* unmanaged[Stdcall]<nint, uint>)vtable[SlotRelease])(_taskbar);
                _taskbar = 0;
            }
            foreach (var icon in _icons.Values) if (icon != 0) DestroyIcon(icon);
            _icons.Clear();
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Taskbar buttons already gone: {ex.Message}");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct THUMBBUTTON
    {
        public uint dwMask;
        public uint iId;
        public uint iBitmap;
        public nint hIcon;
        public fixed ushort szTip[260];
        public uint dwFlags;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* instance);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hwnd, nint subclassProc, nuint id, nuint refData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint hwnd, nint subclassProc, nuint id);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint CreateIcon(nint instance, int width, int height, byte planes, byte bitsPerPixel, byte* andBits, byte* xorBits);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
