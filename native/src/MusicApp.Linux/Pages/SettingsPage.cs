using MusicApp.Core;
using MusicApp.Core.Platform;
using MusicApp.Core.Playback;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;
using MusicApp.Linux.App;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>Settings: Appearance, Playback, Background, Discord, Storage and About, as a GNOME preferences page.</summary>
public sealed class SettingsPage
{
    private readonly UiContext _ui;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Adw.ComboRow _theme = Adw.ComboRow.New();
    private readonly Adw.SwitchRow _shareOnDiscord = Adw.SwitchRow.New();
    private readonly Adw.ActionRow _discordStatus = Adw.ActionRow.New();
    private readonly Gtk.Button _discordButton = Gtk.Button.NewWithLabel("Connect");
    private readonly Adw.SwitchRow _resume = Adw.SwitchRow.New();
    private readonly Adw.SwitchRow _normalize = Adw.SwitchRow.New();
    private readonly Adw.SwitchRow _pauseOtherApp = Adw.SwitchRow.New();
    private readonly Adw.SwitchRow _pauseUnplugged = Adw.SwitchRow.New();
    private readonly Adw.SwitchRow _resumeReconnect = Adw.SwitchRow.New();
    private readonly Adw.SpinRow _resumeSeconds = Adw.SpinRow.NewWithRange(5, 300, 5);
    private readonly Adw.SpinRow _crossfade = Adw.SpinRow.NewWithRange(0, Crossfade.MaxSeconds, 1);
    private readonly Adw.SwitchRow _closeToTray = Adw.SwitchRow.New();
    private readonly Adw.PreferencesGroup _background = Adw.PreferencesGroup.New();
    private readonly DesktopIntegration _desktop;
    private bool _updating;

    public SettingsPage(UiContext ui, AppPaths paths, DesktopIntegration desktop)
    {
        _ui = ui;
        _desktop = desktop;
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

        // Playback
        var playback = Adw.PreferencesGroup.New();
        playback.SetTitle("Playback");
        Switch(_resume, "Resume where I left off", "Opens with the last queue, paused at the same spot", (s, v) => s with { ResumePlaybackOnStart = v });
        Switch(_normalize, "Normalize volume", "Plays every song at a similar loudness", (s, v) => s with { NormalizeVolume = v });
        Switch(_pauseOtherApp, "Pause when another app plays", "Lets a video or a call take over the sound", (s, v) => s with { PauseWhenOtherAppPlays = v });
        Switch(_pauseUnplugged, "Pause when headphones are unplugged",
            desktop.WatchesHeadphones ? "Also when Bluetooth disconnects or the sound would move to the speakers" : "Needs PulseAudio or PipeWire (pactl)",
            (s, v) => s with { PauseWhenHeadphonesUnplugged = v });
        _pauseUnplugged.SetSensitive(desktop.WatchesHeadphones);
        Switch(_resumeReconnect, "Resume when they're back", "Plays on if the headphones come back soon after", (s, v) => s with { ResumeWhenHeadphonesReconnect = v });
        _resumeSeconds.SetTitle("Within (seconds)");
        _resumeSeconds.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "value") return;
            var seconds = (int)_resumeSeconds.GetValue();
            _ui.Core.Settings.Update(s => s with { ResumeWhenHeadphonesReconnectSeconds = seconds });
        };
        _crossfade.SetTitle("Crossfade (seconds)");
        _crossfade.SetSubtitle("Blends the end of a song into the next; 0 is a gapless change");
        _crossfade.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "value") return;
            var seconds = (int)_crossfade.GetValue();
            _ui.Core.Settings.Update(s => s with { CrossfadeSeconds = seconds });
        };
        _crossfade.SetVisible(desktop.CanCrossfade);
        foreach (var row in new Gtk.Widget[] { _resume, _normalize, _crossfade, _pauseOtherApp, _pauseUnplugged, _resumeReconnect, _resumeSeconds })
            playback.Add(row);
        page.Add(playback);

        // Background (only with a tray to come back from)
        _background.SetTitle("Background");
        Switch(_closeToTray, "Close button keeps playing in the background", "MusicApp stays in the tray; quit from its menu", (s, v) => s with { CloseToTray = v });
        _background.Add(_closeToTray);
        page.Add(_background);
        ShowTray();
        if (desktop.Tray is { } tray) tray.AvailabilityChanged += (_, _) => UiThread.Post(ShowTray);

        // Discord
        var discord = Adw.PreferencesGroup.New();
        discord.SetTitle("Discord");
        discord.SetDescription("Shows the song you're playing as “Listening to” on your Discord profile. Needs the Discord app running on this computer.");
        _shareOnDiscord.SetTitle("Share what I'm listening to on Discord");
        _shareOnDiscord.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "active") return;
            // The engine connects to Discord, or clears the status and disconnects, when this setting changes.
            var share = _shareOnDiscord.GetActive();
            _ui.Core.Settings.Update(s => s with { ShareOnDiscord = share });
        };
        discord.Add(_shareOnDiscord);
        _discordStatus.SetTitle("Status");
        _discordStatus.SetUseMarkup(false);
        _discordButton.SetValign(Gtk.Align.Center);
        _discordButton.OnClicked += (_, _) => _ui.Run(() => _ui.Core.Discord.ConnectAsync(), "Discord");
        _discordStatus.AddSuffix(_discordButton);
        discord.Add(_discordStatus);
        page.Add(discord);

        // AI
        var aiGroup = Adw.PreferencesGroup.New();
        aiGroup.SetTitle("AI");
        var ai = Adw.ActionRow.New();
        ai.SetTitle("AI and models");
        ai.SetSubtitle("Mistral, OpenRouter, a local server or a model on this computer");
        ai.SetActivatable(true);
        ai.AddSuffix(Gtk.Image.NewFromIconName("go-next-symbolic"));
        ai.OnActivated += (_, _) => _ui.Navigate("ai-settings");
        aiGroup.Add(ai);
        page.Add(aiGroup);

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
            paths.CreateDataDirectory();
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
        about.OnActivated += (_, _) => ShowAbout(_ui.Window);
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
            Set(_resume, s.ResumePlaybackOnStart);
            Set(_normalize, s.NormalizeVolume);
            Set(_pauseOtherApp, s.PauseWhenOtherAppPlays);
            Set(_pauseUnplugged, s.PauseWhenHeadphonesUnplugged);
            Set(_resumeReconnect, s.ResumeWhenHeadphonesReconnect);
            Set(_closeToTray, s.CloseToTray);
            if ((int)_resumeSeconds.GetValue() != s.ResumeWhenHeadphonesReconnectSeconds) _resumeSeconds.SetValue(s.ResumeWhenHeadphonesReconnectSeconds);
            if ((int)_crossfade.GetValue() != s.CrossfadeSeconds) _crossfade.SetValue(Math.Clamp(s.CrossfadeSeconds, 0, Crossfade.MaxSeconds));
            var reconnect = _desktop.WatchesHeadphones && s.PauseWhenHeadphonesUnplugged;
            _resumeReconnect.SetSensitive(reconnect);
            _resumeSeconds.SetSensitive(reconnect && s.ResumeWhenHeadphonesReconnect);
        }
        finally
        {
            _updating = false;
        }
        ShowDiscord(_ui.Core.Discord.Status);
    }

    private static void Set(Adw.SwitchRow row, bool value)
    {
        if (row.GetActive() != value) row.SetActive(value);
    }

    private void Switch(Adw.SwitchRow row, string title, string subtitle, Func<AppSettings, bool, AppSettings> change)
    {
        row.SetTitle(title);
        row.SetSubtitle(subtitle);
        row.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "active") return;
            var value = row.GetActive();
            _ui.Core.Settings.Update(s => change(s, value));
        };
    }

    private void ShowTray() => _background.SetVisible(_desktop.TrayAvailable);

    private void ShowDiscord(DiscordStatus status)
    {
        var view = Notices.Discord(status, _ui.Core.Settings.Current.ShareOnDiscord);
        _discordStatus.SetSubtitle(view.Subtitle);
        _discordButton.SetVisible(view.ButtonLabel is not null);
        if (view.ButtonLabel is { } label) _discordButton.SetLabel(label);
    }

    public static void ShowAbout(Gtk.Widget parent)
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
        about.Present(parent);
    }
}
