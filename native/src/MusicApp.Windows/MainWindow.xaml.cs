using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using MusicApp.Core.Playback;
using MusicApp.WinUI.Pages;
using MusicApp.WinUI.Services;
using Windows.Graphics;

namespace MusicApp.WinUI;

/// <summary>
/// The one window: Windows 11 title bar, Mica, the navigation pane (Library, Search, Playlists, Settings)
/// and the player bar. Screens are cached and switched without transitions, so switching is instant.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> PageTypes = new()
    {
        ["library"] = typeof(LibraryPage),
        ["search"] = typeof(SearchPage),
        ["playlists"] = typeof(PlaylistsPage),
        [ShellNavigation.AskAi] = typeof(AskAiPage),
        [ShellNavigation.AiSettings] = typeof(AiSettingsPage),
        [ShellNavigation.Sync] = typeof(SyncPage),
        ["settings"] = typeof(SettingsPage),
    };

    private ViewModels? _viewModels;
    private string _currentTag = "library";

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "MusicApp.ico"));
        UseBackdrop();
        PlaceOnScreen();

        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        };

        ContentFrame.NavigationFailed += (_, e) =>
        {
            // A page that can't load (XAML or resource error) must not leave an empty window with no trace.
            e.Handled = true;
            CrashLog.Error($"Could not open {e.SourcePageType?.Name}", e.Exception);
            ShowStartupError(e.Exception, CrashLog.FilePath);
        };
        ContentFrame.Navigated += (_, e) => CrashLog.Info($"Showing {e.SourcePageType?.Name} ({e.NavigationMode})");

        NavView.SelectedItem = LibraryItem;
    }

    /// <summary>The user closed the window (X, Alt+F4, taskbar). The app hides it to the tray or exits.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The player bar's mini player button.</summary>
    public event EventHandler? MiniPlayerToggleRequested;

    /// <summary>Called once the engine is up: shows the screens and the player bar, and starts the keyboard shortcuts.</summary>
    public void Attach(ViewModels viewModels, PlayerShortcuts shortcuts)
    {
        _viewModels = viewModels;
        Player.Attach(viewModels.Player, viewModels.SleepTimer);
        Player.MiniPlayerRequested += (_, _) => MiniPlayerToggleRequested?.Invoke(this, EventArgs.Empty);
        Player.Visibility = Visibility.Visible;
        WindowKeys.Attach(RootGrid, shortcuts);
        ShellNavigation.Requested += tag =>
        {
            var item = NavView.MenuItems.Concat(NavView.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag as string == tag);
            if (item is not null) ShowScreen(item);
        };
        viewModels.AskAi.AiSettingsRequested += (_, _) => ShellNavigation.Go(ShellNavigation.AiSettings);
        viewModels.LibraryChat.AiSettingsRequested += (_, _) => ShellNavigation.Go(ShellNavigation.AiSettings);
        LoadingPanel.Visibility = Visibility.Collapsed;
        Navigate(_currentTag);

        // Build the other screens now, while the user looks at the first one, so the first switch to
        // each is as instant as the later ones (they stay cached: NavigationCacheMode.Required).
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, WarmUpPages);
    }

    /// <summary>A shortcut for the app rather than the player (like, search, library, settings).</summary>
    public void RunAppAction(ShortcutAction action)
    {
        if (_viewModels is null) return;
        switch (action)
        {
            case ShortcutAction.LikeCurrent:
                if (_viewModels.Player.ToggleLikeCommand.CanExecute(null)) _viewModels.Player.ToggleLikeCommand.Execute(null);
                break;
            case ShortcutAction.Search:
                ShowScreen(SearchItem);
                // After the switch has been laid out, so the box can take focus.
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => (ContentFrame.Content as SearchPage)?.FocusSearchBox());
                break;
            case ShortcutAction.Library:
                ShowScreen(LibraryItem);
                break;
            case ShortcutAction.Settings:
                ShowScreen(SettingsItem);
                break;
        }
    }

    private void ShowScreen(NavigationViewItem item)
    {
        if (!AppWindow.IsVisible) BringToFront();
        NavView.SelectedItem = item;
    }

    public void ShowStartupError(Exception error, string? logFile)
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        ErrorText.Text = error.Message;
        LogLink.Visibility = logFile is not null && File.Exists(logFile) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Another launch of MusicApp asked for this window.</summary>
    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        AppWindow.Show();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag) Navigate(tag);
    }

    private void Navigate(string tag)
    {
        _currentTag = tag;
        if (_viewModels is null || !PageTypes.TryGetValue(tag, out var pageType)) return;
        if (ContentFrame.CurrentSourcePageType == pageType) return;
        var clock = Stopwatch.StartNew();
        if (!NavigateFrame(pageType)) return;
        // The switch is done once the new screen has been laid out and is about to be drawn. UI tests read
        // this line from the log ("Switched to <page> in <n> ms") to check switching stays instant.
        void OnRendering(object? sender, object e)
        {
            CompositionTarget.Rendering -= OnRendering;
            CrashLog.Info(string.Create(CultureInfo.InvariantCulture, $"Switched to {pageType.Name} in {clock.Elapsed.TotalMilliseconds:0} ms"));
        }
        CompositionTarget.Rendering += OnRendering;
    }

    private bool NavigateFrame(Type pageType)
    {
        try
        {
            var shown = ContentFrame.Navigate(pageType, _viewModels, new SuppressNavigationTransitionInfo());
            if (!shown) CrashLog.Info($"Navigation to {pageType.Name} did not happen (Frame.Navigate returned false)");
            return shown;
        }
        catch (Exception ex)
        {
            CrashLog.Error($"Could not open {pageType.Name}", ex);
            ShowStartupError(ex, CrashLog.FilePath);
            return false;
        }
    }

    private void WarmUpPages()
    {
        if (_viewModels is null) return;
        var clock = Stopwatch.StartNew();
        foreach (var pageType in PageTypes.Values)
        {
            if (pageType != ContentFrame.CurrentSourcePageType) NavigateFrame(pageType);
        }
        // Back to the screen the user is on (the one selected in the menu), whatever the frame showed when
        // warming up started: otherwise the app opens on the last screen built (Settings) instead of Library.
        if (_currentTag is not null && PageTypes.TryGetValue(_currentTag, out var selected) &&
            ContentFrame.CurrentSourcePageType != selected)
        {
            NavigateFrame(selected);
        }
        CrashLog.Info($"Warm-up done; showing {ContentFrame.CurrentSourcePageType?.Name}");
        CrashLog.Info(string.Create(CultureInfo.InvariantCulture, $"Screens built in {clock.Elapsed.TotalMilliseconds:0} ms"));
    }

    private void OnPaneToggleRequested(TitleBar sender, object args) => NavView.IsPaneOpen = !NavView.IsPaneOpen;

    private void OnOpenLogClick(object sender, RoutedEventArgs e)
    {
        if (CrashLog.FilePath is { } file) new WindowsShell().ShowInFolder(file);
    }

    private void UseBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        else
        {
            RootGrid.Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
        }
    }

    /// <summary>1200×780 (at 100% scaling), centered on the screen it opens on, never bigger than it.</summary>
    private void PlaceOnScreen()
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (scale <= 0) scale = 1;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(760 * scale);
            presenter.PreferredMinimumHeight = (int)(480 * scale);
        }

        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Math.Min((int)(1200 * scale), work.Width);
        var height = Math.Min((int)(780 * scale), work.Height);
        AppWindow.MoveAndResize(new RectInt32(
            work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2,
            width,
            height));
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);
}
