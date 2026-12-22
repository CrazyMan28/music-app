using System.Diagnostics;
using FlaUI.Core.Definitions;

namespace MusicApp.Windows.UiTests;

/// <summary>The real app, driven through UI Automation, against a seeded v3 library.</summary>
[Collection(AppCollection.Name)]
public sealed class MainWindowTests(AppSession app)
{
    /// <summary>The owner's complaint: every menu switch took about a second. Each must feel instant.</summary>
    private static readonly TimeSpan MaxSwitchTime = TimeSpan.FromMilliseconds(300);

    private static void OnWindowsOnly() => Skip.IfNot(OperatingSystem.IsWindows(), "UI tests drive the Windows app");

    [SkippableFact]
    public void The_window_is_called_MusicApp()
    {
        OnWindowsOnly();
        Assert.Equal("MusicApp", app.Window.Title);
    }

    [SkippableFact]
    public void The_library_lists_the_songs_from_the_old_apps_database()
    {
        OnWindowsOnly();
        app.Navigate("NavLibrary");
        var list = app.WaitFor("LibrarySongList", AppSession.StartupTimeout);

        var clock = Stopwatch.StartNew();
        string[] names = [];
        while (clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            names = list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Select(i => i.Name).ToArray();
            if (names.Length >= SeededLibrary.Songs.Length) break;
            Thread.Sleep(100);
        }

        Assert.Equal(SeededLibrary.Songs.Length, names.Length);
        foreach (var (_, title, artist) in SeededLibrary.Songs)
        {
            Assert.Contains(names, n => n.Contains(title, StringComparison.Ordinal) && n.Contains(artist, StringComparison.Ordinal));
        }
        Assert.Equal("2 songs", app.WaitFor("LibrarySongCount", TimeSpan.FromSeconds(5)).Name);
    }

    [SkippableFact]
    public void Settings_has_the_share_on_Discord_switch()
    {
        OnWindowsOnly();
        app.Navigate("NavSettings");
        app.WaitFor("SettingsPage", TimeSpan.FromSeconds(10));

        var toggle = app.WaitFor("ShareOnDiscordToggle", TimeSpan.FromSeconds(10));
        Assert.Equal("Share what I'm listening to on Discord", toggle.Name);
        Assert.True(toggle.Patterns.Toggle.IsSupported, "the Discord setting is an on/off switch");
        Assert.Equal(ToggleState.Off, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.NotNull(app.Find("DiscordStatusText"));
        Assert.NotNull(app.Find("DiscordConnectButton"));
    }

    [SkippableFact]
    public void Switching_screens_is_instant()
    {
        OnWindowsOnly();
        app.Navigate("NavLibrary");
        app.WaitFor("LibraryPage", AppSession.StartupTimeout);
        // Let the app finish building the other screens in the background, as a user would before clicking.
        Thread.Sleep(2000);

        var timings = new List<string>();
        foreach (var (item, page) in new[] { ("NavSettings", "SettingsPage"), ("NavSearch", "SearchPage"), ("NavLibrary", "LibraryPage") })
        {
            var clock = Stopwatch.StartNew();
            app.Navigate(item);
            app.WaitFor(page, TimeSpan.FromSeconds(5));
            clock.Stop();
            timings.Add($"{page}: {clock.ElapsedMilliseconds} ms");
            Assert.True(clock.Elapsed < MaxSwitchTime, $"Switching to {page} took {clock.ElapsedMilliseconds} ms (limit {MaxSwitchTime.TotalMilliseconds} ms). {string.Join(", ", timings)}");
        }
    }
}
