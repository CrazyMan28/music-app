using MusicApp.Core;
using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;
using MusicApp.Linux.App;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>Settings: Appearance, Discord, Storage and About, as a GNOME preferences page.</summary>
public sealed class SettingsPage
{
    private readonly UiContext _ui;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Adw.ComboRow _theme = Adw.ComboRow.New();
    private readonly Adw.SwitchRow _shareOnDiscord = Adw.SwitchRow.New();
    private readonly Adw.ActionRow _discordStatus = Adw.ActionRow.New();
    private readonly Gtk.Button _discordButton = Gtk.Button.NewWithLabel("Connect");
    private bool _updating;

    public SettingsPage(UiContext ui, AppPaths paths)
    {
        _ui = ui;
        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New("Settings", ""));
        _view.AddTopBar(header);

        var page = Adw.PreferencesPage.New();

        // Appearance
        var appearance = Adw.PreferencesGroup.New();
        appearance.SetTitle("Appearance");
        _theme.SetTitle("Theme");
        _theme.SetSubtitle("System follows your desktop's light or dark style");
        _theme.SetModel(Gtk.StringList.New(ThemeMap.Labels));
        _theme.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "selected") return;
            var theme = ThemeMap.FromIndex(_theme.GetSelected());
            _ui.Core.Settings.Update(s => s with { Theme = theme });
        };
        appearance.Add(_theme);
        page.Add(appearance);

        // Discord
        var discord = Adw.PreferencesGroup.New();
        discord.SetTitle("Discord");
        discord.SetDescription("Shows the song you're playing as “Listening to” on your Discord profile. Needs the Discord app running on this computer.");
        _shareOnDiscord.SetTitle("Share what I'm listening to on Discord");
        _shareOnDiscord.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "active") return;
            var share = _shareOnDiscord.GetActive();
            _ui.Core.Settings.Update(s => s with { ShareOnDiscord = share });
            _ui.Run(() => share ? _ui.Core.Discord.ConnectAsync() : _ui.Core.Discord.DisconnectAsync(), "Discord");
        };
        discord.Add(_shareOnDiscord);
        _discordStatus.SetTitle("Status");
        _discordStatus.SetUseMarkup(false);
        _discordButton.SetValign(Gtk.Align.Center);
        _discordButton.OnClicked += (_, _) => _ui.Run(() => _ui.Core.Discord.ConnectAsync(), "Discord");
        _discordStatus.AddSuffix(_discordButton);
        discord.Add(_discordStatus);
        page.Add(discord);

        // Storage
        var storage = Adw.PreferencesGroup.New();
        storage.SetTitle("Storage");
        var folder = Adw.ActionRow.New();
        folder.SetTitle("Data folder");
        folder.SetSubtitle(paths.DataDirectory);
        folder.SetUseMarkup(false);
        folder.SetSubtitleSelectable(true);
        var open = Gtk.Button.NewWithLabel("Open");
        open.SetValign(Gtk.Align.Center);
        open.OnClicked += (_, _) => _ui.Run(() =>
        {
            Directory.CreateDirectory(paths.DataDirectory);
            return Dialogs.OpenFolderAsync(_ui.Window, paths.DataDirectory);
        }, "Could not open the folder");
        folder.AddSuffix(open);
        storage.Add(folder);
        page.Add(storage);

        // About
        var aboutGroup = Adw.PreferencesGroup.New();
        aboutGroup.SetTitle("About");
        var about = Adw.ActionRow.New();
        about.SetTitle("About MusicApp");
        about.SetSubtitle($"Version {Version}");
        about.SetActivatable(true);
        about.AddSuffix(Gtk.Image.NewFromIconName("go-next-symbolic"));
        about.OnActivated += (_, _) => ShowAbout();
        aboutGroup.Add(about);
        page.Add(aboutGroup);

        _view.SetContent(page);

        ShowSettings(ui.Core.Settings.Current);
        ShowDiscord(ui.Core.Discord.Status);
        ui.Core.Settings.Changed += (_, s) => UiThread.Post(() => ShowSettings(s));
        ui.Core.Discord.StatusChanged += (_, s) => UiThread.Post(() => ShowDiscord(s));
    }

    public Gtk.Widget Widget => _view;

    private static string Version => typeof(SettingsPage).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    private void ShowSettings(AppSettings s)
    {
        _updating = true;
        try
        {
            if (_theme.GetSelected() != ThemeMap.ToIndex(s.Theme)) _theme.SetSelected(ThemeMap.ToIndex(s.Theme));
            if (_shareOnDiscord.GetActive() != s.ShareOnDiscord) _shareOnDiscord.SetActive(s.ShareOnDiscord);
        }
        finally
        {
            _updating = false;
        }
        ShowDiscord(_ui.Core.Discord.Status);
    }

    private void ShowDiscord(DiscordStatus status)
    {
        var view = Notices.Discord(status, _ui.Core.Settings.Current.ShareOnDiscord);
        _discordStatus.SetSubtitle(view.Subtitle);
        _discordButton.SetVisible(view.ButtonLabel is not null);
        if (view.ButtonLabel is { } label) _discordButton.SetLabel(label);
    }

    private void ShowAbout()
    {
        var about = Adw.AboutDialog.New();
        about.SetApplicationName("MusicApp");
        about.SetApplicationIcon(Program.AppId);
        about.SetVersion(Version);
        about.SetDeveloperName("CrazyMan28");
        about.SetDevelopers(["CrazyMan28"]);
        about.SetComments("Describe a song and MusicApp finds, downloads and plays it.");
        about.SetWebsite("https://github.com/CrazyMan28/music-app");
        about.SetIssueUrl("https://github.com/CrazyMan28/music-app/issues");
        about.Present(_ui.Window);
    }
}
