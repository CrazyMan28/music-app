using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace MusicApp.Windows.UiTests;

/// <summary>Keyboard shortcuts, the mini player, the player bar's new buttons and the new settings.</summary>
[Collection(AppCollection.Name)]
public sealed class ShellTests(AppSession app)
{
    private const string MiniPlayerTitle = "MusicApp mini player";
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);

    private static void OnWindowsOnly() => Skip.IfNot(OperatingSystem.IsWindows(), "UI tests drive the Windows app");

    /// <summary>The Library screen with keyboard focus on its first song (a list row: plain keys go to the player).</summary>
    private void FocusFirstSong()
    {
        app.Navigate("NavLibrary");
        var list = app.WaitFor("LibrarySongList", AppSession.StartupTimeout);
        AutomationElement? row = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (row is null && clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            row = list.FindFirstChild(cf => cf.ByControlType(ControlType.ListItem));
            if (row is null) Thread.Sleep(100);
        }
        Assert.NotNull(row);
        app.Window.SetForeground();
        row.Focus();
        Thread.Sleep(200);
    }

    private static double Volume(AutomationElement slider) => slider.Patterns.RangeValue.Pattern.Value.Value;

    private void CloseMiniPlayerIfOpen()
    {
        var mini = app.WaitForTopLevelWindow(MiniPlayerTitle, TimeSpan.FromMilliseconds(300));
        if (mini?.FindFirstDescendant(cf => cf.ByAutomationId("MiniPlayerClose")) is { } close) close.Patterns.Invoke.Pattern.Invoke();
        app.WaitForTopLevelWindowGone(MiniPlayerTitle, Short);
    }

    [SkippableFact]
    public void Space_reaches_the_player_from_a_song_row()
    {
        OnWindowsOnly();
        FocusFirstSong();
        var before = app.ReadAppLog().Count;

        Keyboard.Type(VirtualKeyShort.SPACE);

        Assert.True(app.WaitForLog("→ PlayPause", before, Short),
            $"Space did not reach the player.{Environment.NewLine}{app.SaveDiagnostics("space-shortcut")}");
    }

    [SkippableFact]
    public void M_mutes_and_unmutes()
    {
        OnWindowsOnly();
        FocusFirstSong();
        var slider = app.WaitFor("VolumeSlider", Short);
        var start = Volume(slider);

        Keyboard.Type(VirtualKeyShort.KEY_M);
        Assert.True(WaitUntil(() => Volume(slider) == 0), $"M did not mute (volume {Volume(slider)}).{Environment.NewLine}{app.SaveDiagnostics("mute")}");
        Assert.Equal("Unmute", app.WaitFor("MuteButton", Short).Name);

        Keyboard.Type(VirtualKeyShort.KEY_M);
        var expected = start > 0 ? start : 50;
        Assert.True(WaitUntil(() => Math.Abs(Volume(slider) - expected) < 0.5), $"M did not unmute to {expected} (volume {Volume(slider)}).");
    }

    [SkippableFact]
    public void Ctrl_comma_opens_Settings()
    {
        OnWindowsOnly();
        FocusFirstSong();

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_COMMA);

        app.WaitFor(app.ContentRoot, "SettingsPage", Short);
    }

    [SkippableFact]
    public void Ctrl_M_opens_and_closes_the_mini_player()
    {
        OnWindowsOnly();
        CloseMiniPlayerIfOpen();
        FocusFirstSong();
        try
        {
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_M);
            var mini = app.WaitForTopLevelWindow(MiniPlayerTitle, Short);
            Assert.True(mini is not null, $"Ctrl+M did not open the mini player.{Environment.NewLine}{app.SaveDiagnostics("ctrl-m")}");

            // Ctrl+M in the mini player closes it again.
            mini!.SetForeground();
            mini.Focus();
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_M);
            Assert.True(app.WaitForTopLevelWindowGone(MiniPlayerTitle, Short), "Ctrl+M in the mini player did not close it");
        }
        finally
        {
            CloseMiniPlayerIfOpen();
        }
    }

    [SkippableFact]
    public void The_mini_player_has_the_controls_and_opens_from_the_player_bar()
    {
        OnWindowsOnly();
        CloseMiniPlayerIfOpen();
        try
        {
            app.WaitFor("MiniPlayerButton", AppSession.StartupTimeout).Patterns.Invoke.Pattern.Invoke();
            var mini = app.WaitForTopLevelWindow(MiniPlayerTitle, Short);
            Assert.True(mini is not null, $"The player bar's button did not open the mini player.{Environment.NewLine}{app.SaveDiagnostics("mini-button")}");

            foreach (var id in new[]
                     {
                         // MiniPlayerRoot is a layout panel: UI Automation's control view leaves panels out.
                         "MiniPlayerTitle", "MiniPlayerArtist", "MiniPlayerPrevious", "MiniPlayerPlayPause",
                         "MiniPlayerNext", "MiniPlayerSeek", "MiniPlayerLike", "MiniPlayerMute", "MiniPlayerOpenFull", "MiniPlayerClose",
                     })
            {
                // The window shows before its content is in the UI Automation tree: wait for each control.
                Assert.True(app.WaitForInAnyWindow(id, Short) is not null, $"The mini player has no {id}{Environment.NewLine}{app.SaveDiagnostics($"mini-{id}")}");
            }
            Assert.Equal("Play", app.WaitForInAnyWindow("MiniPlayerPlayPause", Short)!.Name);
            Assert.Equal("Nothing playing", app.WaitForInAnyWindow("MiniPlayerTitle", Short)!.Name);

            app.WaitForInAnyWindow("MiniPlayerClose", Short)!.Patterns.Invoke.Pattern.Invoke();
            Assert.True(app.WaitForTopLevelWindowGone(MiniPlayerTitle, Short), "Close did not close the mini player");
        }
        finally
        {
            CloseMiniPlayerIfOpen();
        }
    }

    [SkippableFact]
    public void The_player_bar_has_sleep_timer_mini_player_and_mute()
    {
        OnWindowsOnly();
        Assert.Equal("Sleep timer", app.WaitFor("SleepTimerButton", AppSession.StartupTimeout).Name);
        Assert.Equal("Mini player", app.WaitFor("MiniPlayerButton", Short).Name);
        Assert.NotNull(app.WaitFor("MuteButton", Short));
    }

    [SkippableFact]
    public void Settings_has_the_playback_window_and_shortcut_settings()
    {
        OnWindowsOnly();
        app.Navigate("NavSettings");
        app.WaitFor("SettingsPage", Short);

        AssertToggle("ResumePlaybackToggle", "Resume where I left off", ToggleState.On);
        AssertToggle("PauseWhenHeadphonesUnpluggedToggle", "Pause when headphones are unplugged", ToggleState.On);
        AssertToggle("ResumeWhenHeadphonesReconnectToggle", "Resume when they're reconnected", ToggleState.Off);
        AssertToggle("NormalizeVolumeToggle", "Normalize volume", ToggleState.On);
        AssertToggle("CloseToTrayToggle", "Close button minimizes to the notification area", ToggleState.Off);
        Assert.NotNull(app.WaitForInTree("ReconnectWindowComboBox", Short));
        Assert.NotNull(app.WaitForInTree("SleepTimerComboBox", Short));
        Assert.NotNull(app.WaitForInTree("ShortcutsExpander", Short));
        app.Expand("DiscordExpander", Short); // its rows exist only once it is opened
        Assert.NotNull(app.WaitForInTree("DiscordPreview", Short));
        Assert.Equal("Play a song to see how your Discord profile will look.", app.WaitForInTree("DiscordPreviewText", Short).Name);
        // This output plays one song at a time, so there is no crossfade setting to show.
        var crossfade = app.Find("CrossfadeCard");
        Assert.True(crossfade is null || crossfade.Properties.IsOffscreen.ValueOrDefault, "Crossfade is shown although the output cannot do it");
    }

    private void AssertToggle(string id, string name, ToggleState expected)
    {
        var toggle = app.WaitForInTree(id, Short);
        Assert.Equal(name, toggle.Name);
        Assert.True(toggle.Patterns.Toggle.IsSupported, $"{id} is an on/off switch");
        Assert.Equal(expected, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
    }

    private static bool WaitUntil(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < Short)
        {
            if (condition()) return true;
            Thread.Sleep(50);
        }
        return false;
    }
}
