using FlaUI.Core.Definitions;

namespace MusicApp.Windows.UiTests;

/// <summary>
/// The Phone sync screen in a fresh profile: not set up, so it offers hosting and pairing. Hosting is never
/// switched on here: opening the hub's port makes Windows Firewall ask, which would block the run.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class SyncTests(AppSession app)
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);

    private static void OnWindowsOnly() => Skip.IfNot(OperatingSystem.IsWindows(), "UI tests drive the Windows app");

    [SkippableFact]
    public void Phone_sync_offers_hosting_on_this_PC_and_pairing_with_a_hub()
    {
        OnWindowsOnly();
        app.Navigate("NavSync");
        app.WaitFor(app.ContentRoot, "SyncPage", AppSession.StartupTimeout);

        var host = app.WaitForInTree("SyncHostToggle", Short);
        Assert.Equal("Host sync on this PC", host.Name);
        Assert.Equal(ToggleState.Off, host.Patterns.Toggle.Pattern.ToggleState.Value);

        var link = app.WaitForInTree("SyncPairLinkBox", Short);
        Assert.Equal("Pairing link", link.Name);
        var pair = app.WaitForInTree("SyncPairButton", Short);
        Assert.False(pair.IsEnabled);
        Assert.NotNull(app.WaitForInTree("SyncAutoToggle", Short));
        // Not set up: no hub, so nothing to sync now or unpair.
        Assert.Null(app.Find("SyncNowButton"));
        Assert.Null(app.Find("SyncUnpairButton"));
    }

    [SkippableFact]
    public void Pasting_something_that_is_not_a_pairing_link_says_so()
    {
        OnWindowsOnly();
        app.Navigate("NavSync");
        app.WaitFor(app.ContentRoot, "SyncPage", AppSession.StartupTimeout);

        var link = app.WaitForInTree("SyncPairLinkBox", Short);
        link.Patterns.Value.Pattern.SetValue("not a pairing link");
        var pair = app.WaitForInTree("SyncPairButton", Short);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!pair.IsEnabled && clock.Elapsed < Short) Thread.Sleep(50);
        Assert.True(pair.IsEnabled);
        pair.Patterns.Invoke.Pattern.Invoke();

        var error = app.WaitForInTree("SyncPairError", Short);
        var text = string.Join(" ", error.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(t => t.Name));
        Assert.Contains("doesn't look like a MusicApp pairing link", text);

        // Leave the box empty for the next test.
        link.Patterns.Value.Pattern.SetValue("");
    }
}
