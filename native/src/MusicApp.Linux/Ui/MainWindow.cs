using MusicApp.Core;
using MusicApp.Core.Platform;
using MusicApp.Core.Playback;
using MusicApp.Linux.Pages;

namespace MusicApp.Linux.Ui;

/// <summary>
/// The main window: a sidebar (Library, Search, Ask AI, Playlists, Phone sync, Settings) next to the selected page, and the
/// player bar along the bottom. Every page is built once and kept, so switching is instant.
/// </summary>
public sealed class MainWindow
{
    private static readonly (string Name, string Title, string Icon)[] Sections =
    [
        ("library", "Library", "folder-music-symbolic"),
        ("search", "Search", "system-search-symbolic"),
        ("ask", "Ask AI", "chat-message-new-symbolic"),
        ("playlists", "Playlists", "view-list-symbolic"),
        ("sync", "Phone sync", "phone-symbolic"),
        ("settings", "Settings", "emblem-system-symbolic"),
    ];

    private readonly Adw.ApplicationWindow _window;
    private readonly Adw.ToastOverlay _toasts = Adw.ToastOverlay.New();
    private readonly Gtk.Stack _root = Gtk.Stack.New();
    private readonly AppPaths _paths;
    private Gtk.Stack? _pages;
    private Gtk.ListBox? _sidebar;
    private Adw.NavigationSplitView? _split;
    private Adw.NavigationPage? _contentPage;
    private LibraryPage? _library;
    private SearchPage? _search;
    private PlayerBar? _playerBar;
    private MiniPlayer? _mini;
    private CoreServices? _core;
    private DesktopIntegration? _desktop;

    public MainWindow(Adw.Application app, AppPaths paths)
    {
        _paths = paths;
        _window = Adw.ApplicationWindow.New(app);
        _window.SetTitle("MusicApp");
        _window.SetDefaultSize(1100, 720);
        _window.SetSizeRequest(360, 480);

        var loading = Adw.StatusPage.New();
        loading.SetTitle("Opening your library…");
        var spinner = Gtk.Spinner.New();
        spinner.SetSizeRequest(32, 32);
        spinner.Start();
        loading.SetChild(spinner);
        var loadingView = Adw.ToolbarView.New();
        loadingView.AddTopBar(Adw.HeaderBar.New());
        loadingView.SetContent(loading);
        _root.AddNamed(loadingView, "loading");

        _window.SetContent(_root);
    }

    public Adw.ApplicationWindow Widget => _window;

    public void Present() => _window.Present();

    /// <summary>Shows or hides the mini player (Ctrl+M, the player bar's button, the tray menu).</summary>
    public void ToggleMiniPlayer()
    {
        if (_mini is null) return;
        _mini.Toggle();
        _playerBar?.ShowMiniPlayerOpen(_mini.Visible);
    }

    public void Toast(string message)
    {
        var toast = Adw.Toast.New(message);
        toast.SetTimeout(message.Length > 60 ? 8u : 4u);
        _toasts.AddToast(toast);
    }

    /// <summary>The library is open: builds every page once and shows the Library.</summary>
    public void Attach(CoreServices core, DesktopIntegration desktop)
    {
        _core = core;
        _desktop = desktop;
        var ui = new UiContext(core, _window, Toast, Navigate);
        _pages = Gtk.Stack.New();
        _pages.SetTransitionType(Gtk.StackTransitionType.None);
        _library = new LibraryPage(ui);
        _search = new SearchPage(ui);
        _pages.AddNamed(_library.Widget, "library");
        _pages.AddNamed(_search.Widget, "search");
        _pages.AddNamed(new PlaylistsPage(ui).Widget, "playlists");
        _pages.AddNamed(new AskAiPage(ui).Widget, "ask");
        _pages.AddNamed(new SyncPage(ui).Widget, "sync");
        _pages.AddNamed(new SettingsPage(ui, _paths, desktop).Widget, "settings");
        // Not in the sidebar: opened from Settings and from Ask AI when the AI isn't set up.
        _pages.AddNamed(new AiSettingsPage(ui).Widget, "ai-settings");

        _sidebar = Gtk.ListBox.New();
        _sidebar.AddCssClass("navigation-sidebar");
        foreach (var (_, title, icon) in Sections)
        {
            var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
            box.Append(Gtk.Image.NewFromIconName(icon));
            var label = Gtk.Label.New(title);
            label.SetXalign(0);
            box.Append(label);
            _sidebar.Append(box);
        }
        _sidebar.OnRowActivated += (_, args) => ShowSection(args.Row.GetIndex());
        _sidebar.OnRowSelected += (_, args) => { if (args.Row is { } row) ShowSection(row.GetIndex()); };

        var sidebarView = Adw.ToolbarView.New();
        var sidebarHeader = Adw.HeaderBar.New();
        var menu = Gio.Menu.New();
        menu.Append("Keyboard Shortcuts", "win.shortcuts");
        menu.Append("Mini Player", "win.mini-player");
        menu.Append("About MusicApp", "win.about");
        menu.Append("Quit", "app.quit");
        var menuButton = Gtk.MenuButton.New();
        menuButton.SetIconName("open-menu-symbolic");
        menuButton.SetMenuModel(menu);
        menuButton.SetTooltipText("Main menu");
        menuButton.SetPrimary(true);
        Accessibility.SetLabel(menuButton, "Main menu");
        sidebarHeader.PackEnd(menuButton);
        sidebarView.AddTopBar(sidebarHeader);
        var sidebarScroll = Gtk.ScrolledWindow.New();
        sidebarScroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        sidebarScroll.SetChild(_sidebar);
        sidebarView.SetContent(sidebarScroll);
        var sidebarPage = Adw.NavigationPage.New(sidebarView, "MusicApp");

        _contentPage = Adw.NavigationPage.New(_pages, "Library");
        _split = Adw.NavigationSplitView.New();
        _split.SetSidebar(sidebarPage);
        _split.SetContent(_contentPage);
        _split.SetMinSidebarWidth(200);
        _split.SetMaxSidebarWidth(260);

        // Toasts float above the player bar, not over it.
        _toasts.SetChild(_split);
        var main = Adw.ToolbarView.New();
        main.SetContent(_toasts);
        _mini = new MiniPlayer(ui, desktop.Art, desktop.Sizes, () => { _window.Present(); });
        _mini.Window.OnHide += (_, _) => _playerBar?.ShowMiniPlayerOpen(false);
        var playerBar = _playerBar = new PlayerBar(ui, desktop.Art, ToggleMiniPlayer);
        main.AddBottomBar(playerBar.Widget);
        main.SetBottomBarStyle(Adw.ToolbarStyle.Raised);
        _root.AddNamed(main, "main");
        _root.SetVisibleChildName("main");

        var narrow = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 600sp"));
        narrow.AddSetter(_split, "collapsed", new GObject.Value(true));
        playerBar.AddNarrowSetters(narrow);
        _window.AddBreakpoint(narrow);

        // Ctrl+F, Ctrl+K, Ctrl+M, Ctrl+, and the player keys are the engine's ShortcutMap (KeyboardShortcuts).
        KeyboardShortcuts.Attach(_window, core.Shortcuts);
        core.Shortcuts.AppActionRequested += (_, action) => UiThread.Post(() => OnAppAction(action));
        AddWindowAction("show-search", () => { Navigate("search"); _search.FocusEntry(); }, "<Control>l");
        AddWindowAction("shortcuts", () => KeyboardShortcuts.ShowHelp(_window, core.Shortcuts.Map), "<Control>question");
        AddWindowAction("mini-player", ToggleMiniPlayer, null);
        AddWindowAction("ask-ai", () => Navigate("ask"), "<Control><Shift>a");
        AddWindowAction("about", () => SettingsPage.ShowAbout(_window), null);
        _window.OnCloseRequest += (_, _) =>
        {
            if (KeepPlayingInBackground()) return true;
            // The (hidden) mini player is an app window too: closing this one still quits.
            _window.GetApplication()?.Quit();
            return false;
        };

        _sidebar.SelectRow(_sidebar.GetRowAtIndex(0));
        foreach (var message in Notices.Startup(core.StartupReport)) Toast(message);
        core.Player.Error += (_, message) => UiThread.Post(() => Toast(message));
    }

    private void AddWindowAction(string name, Action run, string? accel)
    {
        var action = Gio.SimpleAction.New(name, null);
        action.OnActivate += (_, _) => run();
        _window.AddAction(action);
        if (accel is not null) _window.GetApplication()?.SetAccelsForAction($"win.{name}", [accel]);
    }

    /// <summary>The shortcuts the engine leaves to the app.</summary>
    private void OnAppAction(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.LikeCurrent: _playerBar?.ToggleLike(); break;
            case ShortcutAction.ToggleMiniPlayer: ToggleMiniPlayer(); break;
            case ShortcutAction.Library: Navigate("library"); break;
            case ShortcutAction.Settings: Navigate("settings"); break;
            case ShortcutAction.Search:
                // Find in the Library when it is open, otherwise search YouTube Music.
                if (_pages?.GetVisibleChildName() == "library") _library?.FocusFilter();
                else
                {
                    Navigate("search");
                    _search?.FocusEntry();
                }
                break;
        }
    }

    /// <summary>
    /// With "Close button keeps playing" on and a tray to come back from, closing hides the window instead of
    /// quitting. True: the close was handled (the window only hid).
    /// </summary>
    private bool KeepPlayingInBackground()
    {
        if (_core is null || _desktop is null) return false;
        if (!_core.Settings.Current.CloseToTray || !_desktop.TrayAvailable) return false;
        _window.SetVisible(false);
        return true;
    }

    private void ShowSection(int index)
    {
        if (_pages is null || index < 0 || index >= Sections.Length) return;
        var (name, title, _) = Sections[index];
        if (_pages.GetVisibleChildName() != name) _pages.SetVisibleChildName(name);
        _contentPage!.SetTitle(title);
        _split!.SetShowContent(true);
    }

    private void Navigate(string name)
    {
        var index = Array.FindIndex(Sections, s => s.Name == name);
        if (index >= 0 && _sidebar is not null) _sidebar.SelectRow(_sidebar.GetRowAtIndex(index));
        else if (name == "ai-settings" && _pages is not null)
        {
            _sidebar?.UnselectAll();
            _pages.SetVisibleChildName(name);
            _contentPage!.SetTitle("AI");
            _split!.SetShowContent(true);
        }
    }

    public void ShowStartupError(Exception error, string? logFile)
    {
        var page = Adw.StatusPage.New();
        page.SetIconName("dialog-error-symbolic");
        page.SetTitle("MusicApp could not open your library");
        page.SetDescription($"{error.Message}\n\nYour songs have not been changed. Details are in {logFile ?? "the log"}.");
        var view = Adw.ToolbarView.New();
        view.AddTopBar(Adw.HeaderBar.New());
        view.SetContent(page);
        _root.AddNamed(view, "error");
        _root.SetVisibleChildName("error");
    }
}
