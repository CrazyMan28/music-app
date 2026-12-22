using MusicApp.Core;
using MusicApp.Core.Platform;
using MusicApp.Linux.Pages;

namespace MusicApp.Linux.Ui;

/// <summary>
/// The main window: a sidebar (Library, Search, Playlists, Settings) next to the selected page, and the
/// player bar along the bottom. Every page is built once and kept, so switching is instant.
/// </summary>
public sealed class MainWindow
{
    private static readonly (string Name, string Title, string Icon)[] Sections =
    [
        ("library", "Library", "folder-music-symbolic"),
        ("search", "Search", "system-search-symbolic"),
        ("playlists", "Playlists", "view-list-symbolic"),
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

    public void Toast(string message)
    {
        var toast = Adw.Toast.New(message);
        toast.SetTimeout(message.Length > 60 ? 8u : 4u);
        _toasts.AddToast(toast);
    }

    /// <summary>The library is open: builds every page once and shows the Library.</summary>
    public void Attach(CoreServices core)
    {
        var ui = new UiContext(core, _window, Toast, Navigate);
        _pages = Gtk.Stack.New();
        _pages.SetTransitionType(Gtk.StackTransitionType.None);
        _library = new LibraryPage(ui);
        _pages.AddNamed(_library.Widget, "library");
        _pages.AddNamed(new SearchPage(ui).Widget, "search");
        _pages.AddNamed(new PlaylistsPage(ui).Widget, "playlists");
        _pages.AddNamed(new SettingsPage(ui, _paths).Widget, "settings");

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
        sidebarView.AddTopBar(Adw.HeaderBar.New());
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
        var playerBar = new PlayerBar(ui);
        main.AddBottomBar(playerBar.Widget);
        main.SetBottomBarStyle(Adw.ToolbarStyle.Raised);
        _root.AddNamed(main, "main");
        _root.SetVisibleChildName("main");

        var narrow = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 600sp"));
        narrow.AddSetter(_split, "collapsed", new GObject.Value(true));
        playerBar.AddNarrowSetters(narrow);
        _window.AddBreakpoint(narrow);

        AddWindowAction("find", () => { Navigate("library"); _library.FocusFilter(); }, "<Control>f");
        AddWindowAction("show-settings", () => Navigate("settings"), "<Control>comma");
        AddWindowAction("show-search", () => Navigate("search"), "<Control>l");

        _sidebar.SelectRow(_sidebar.GetRowAtIndex(0));
        foreach (var message in Notices.Startup(core.StartupReport)) Toast(message);
        core.Player.Error += (_, message) => UiThread.Post(() => Toast(message));
    }

    private void AddWindowAction(string name, Action run, string accel)
    {
        var action = Gio.SimpleAction.New(name, null);
        action.OnActivate += (_, _) => run();
        _window.AddAction(action);
        _window.GetApplication()?.SetAccelsForAction($"win.{name}", [accel]);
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
