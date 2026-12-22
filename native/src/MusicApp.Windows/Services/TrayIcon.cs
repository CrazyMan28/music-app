using System.ComponentModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Services;

/// <summary>
/// The MusicApp icon in the notification area (H.NotifyIcon): its tooltip is "Title — Artist", a left click
/// shows or hides the main window, and its menu has Play/Pause, Next, Previous, Mini player, Show MusicApp
/// and Quit. The menu is a native Windows menu (ContextMenuMode.PopupMenu), so it looks like every other
/// tray menu and needs no window of its own.
/// </summary>
internal sealed partial class TrayIcon : IDisposable
{
    private const int SmallIconMetric = 49; // SM_CXSMICON

    private readonly PlayerViewModel _player;
    private readonly TaskbarIcon _icon;
    private readonly MenuFlyoutItem _playPause;
    private System.Drawing.Icon? _image;
    private bool _disposed;

    public TrayIcon(DispatcherQueue ui, PlayerViewModel player, Action toggleMainWindow, Action toggleMiniPlayer, Action showMainWindow, Action quit)
    {
        _player = player;
        // Clicks may come from the icon's own message thread: run everything on the UI thread.
        RelayCommand OnUi(Action action) => new(() => ui.TryEnqueue(() =>
        {
            try { action(); }
            catch (Exception ex) { CrashLog.Error("Tray menu action failed", ex); }
        }));

        _playPause = new MenuFlyoutItem { Text = player.PlayPauseLabel, Command = OnUi(() => player.PlayPauseCommand.Execute(null)) };
        var menu = new MenuFlyout();
        menu.Items.Add(_playPause);
        menu.Items.Add(new MenuFlyoutItem { Text = "Next", Command = OnUi(() => player.NextCommand.Execute(null)) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Previous", Command = OnUi(() => player.PreviousCommand.Execute(null)) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Mini player", Command = OnUi(toggleMiniPlayer) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Show MusicApp", Command = OnUi(showMainWindow) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Quit MusicApp", Command = OnUi(quit) });

        _image = LoadIcon();
        _icon = new TaskbarIcon
        {
            ToolTipText = player.TrayToolTip,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            ContextFlyout = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = OnUi(toggleMainWindow),
        };
        if (_image is not null) _icon.Icon = _image;
        // Not in any window's visual tree, so create it now. No efficiency mode: it would slow the music down.
        _icon.ForceCreate(false);
        _player.PropertyChanged += OnPlayerChanged;
        CrashLog.Info("Tray icon created");
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed) return;
        try
        {
            switch (e.PropertyName)
            {
                case nameof(PlayerViewModel.TrayToolTip):
                    _icon.ToolTipText = _player.TrayToolTip;
                    break;
                case nameof(PlayerViewModel.PlayPauseLabel):
                    _playPause.Text = _player.PlayPauseLabel;
                    break;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not update the tray icon", ex);
        }
    }

    /// <summary>The app icon at the notification area's size (16 px at 100%, more on high-DPI screens).</summary>
    private static System.Drawing.Icon? LoadIcon()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Assets", "MusicApp.ico");
        try
        {
            var size = GetSystemMetrics(SmallIconMetric);
            return size > 0 ? new System.Drawing.Icon(file, size, size) : new System.Drawing.Icon(file);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not load the tray icon image", ex);
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _player.PropertyChanged -= OnPlayerChanged;
        try
        {
            _icon.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Tray icon already gone: {ex.Message}");
        }
        _image?.Dispose();
        _image = null;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
