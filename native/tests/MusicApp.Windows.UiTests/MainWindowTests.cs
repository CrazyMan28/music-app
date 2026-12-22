using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using FlaUI.Core.Definitions;

namespace MusicApp.Windows.UiTests;

/// <summary>The real app, driven through UI Automation, against a seeded v3 library.</summary>
[Collection(AppCollection.Name)]
public sealed class MainWindowTests(AppSession app)
{
    /// <summary>
    /// The owner's complaint: every menu switch took about a second. The app logs how long each switch took
    /// until the new screen is laid out ("Switched to SettingsPage in 12 ms"); that must feel instant.
    /// </summary>
    private static readonly TimeSpan MaxSwitchTime = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The same switch seen from outside: click, then UI Automation finds the new screen's heading. That
    /// includes cross-process tree searches and polling, so it only catches gross regressions.
    /// </summary>
    private static readonly TimeSpan MaxObservedSwitchTime = TimeSpan.FromMilliseconds(1000);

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

        // Further down the page now, so possibly scrolled out of view: in the tree is enough. The status and
        // Connect rows are inside the Discord expander, which WinUI only fills in once it is opened.
        app.Expand("DiscordExpander", TimeSpan.FromSeconds(10));
        var toggle = app.WaitForInTree("ShareOnDiscordToggle", TimeSpan.FromSeconds(10));
        Assert.Equal("Share what I'm listening to on Discord", toggle.Name);
        Assert.True(toggle.Patterns.Toggle.IsSupported, "the Discord setting is an on/off switch");
        Assert.Equal(ToggleState.Off, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.NotNull(app.WaitForInTree("DiscordStatusText", TimeSpan.FromSeconds(10)));
        Assert.NotNull(app.WaitForInTree("DiscordConnectButton", TimeSpan.FromSeconds(10)));
    }

    [SkippableFact]
    public void Switching_screens_is_instant()
    {
        OnWindowsOnly();
        app.Navigate("NavLibrary");
        app.WaitFor(app.ContentRoot, "LibraryPage", AppSession.StartupTimeout);
        // Let the app finish building the other screens in the background, as a user would before clicking.
        Thread.Sleep(2000);

        var observed = new List<string>();
        var logged = new List<string>();
        foreach (var (item, page) in new[] { ("NavSettings", "SettingsPage"), ("NavSearch", "SearchPage"), ("NavLibrary", "LibraryPage") })
        {
            var logLinesBefore = app.ReadAppLog().Count;
            var clock = Stopwatch.StartNew();
            app.Navigate(item);
            app.WaitFor(app.ContentRoot, page, TimeSpan.FromSeconds(5));
            clock.Stop();
            observed.Add($"{page}: {clock.ElapsedMilliseconds} ms");

            var appTime = WaitForLoggedSwitch(page, logLinesBefore);
            logged.Add($"{page}: {appTime.TotalMilliseconds:0} ms");
            Console.WriteLine($"Switch to {page}: app {appTime.TotalMilliseconds:0} ms, seen by UI Automation {clock.ElapsedMilliseconds} ms");

            Assert.True(appTime < MaxSwitchTime,
                $"The app took {appTime.TotalMilliseconds:0} ms to switch to {page} (limit {MaxSwitchTime.TotalMilliseconds} ms). App: {string.Join(", ", logged)}");
            Assert.True(clock.Elapsed < MaxObservedSwitchTime,
                $"Switching to {page} took {clock.ElapsedMilliseconds} ms as seen by UI Automation (limit {MaxObservedSwitchTime.TotalMilliseconds} ms). " +
                $"Observed: {string.Join(", ", observed)}. App: {string.Join(", ", logged)}");
        }
    }

    /// <summary>The app's own "Switched to &lt;page&gt; in &lt;n&gt; ms" line written after <paramref name="skipLines"/>.</summary>
    private TimeSpan WaitForLoggedSwitch(string page, int skipLines)
    {
        var pattern = new Regex($@"Switched to {Regex.Escape(page)} in (\d+) ms");
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            foreach (var line in app.ReadAppLog().Skip(skipLines))
            {
                var match = pattern.Match(line);
                if (match.Success) return TimeSpan.FromMilliseconds(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            Thread.Sleep(50);
        }
        throw new TimeoutException($"The app did not log its switch to {page} within 5 s.{Environment.NewLine}{app.SaveDiagnostics($"no-switch-log-{page}")}");
    }
}
