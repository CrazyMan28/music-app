using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace MusicApp.Windows.UiTests;

/// <summary>The Ask AI screen and AI settings are there and usable without a key (the test profile has none).</summary>
[Collection(AppCollection.Name)]
public sealed class AiTests(AppSession app)
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);

    private static void OnWindowsOnly() => Skip.IfNot(OperatingSystem.IsWindows(), "UI tests drive the Windows app");

    private static void SelectTab(AutomationElement tab)
    {
        if (tab.Patterns.SelectionItem.IsSupported) tab.Patterns.SelectionItem.Pattern.Select();
        else if (tab.Patterns.Invoke.IsSupported) tab.Patterns.Invoke.Pattern.Invoke();
        else tab.Click();
        Thread.Sleep(200);
    }

    [SkippableFact]
    public void Ask_AI_has_name_that_song_recommendations_and_library_chat()
    {
        OnWindowsOnly();
        app.Navigate("NavAskAi");
        app.WaitFor(app.ContentRoot, "AskAiPage", AppSession.StartupTimeout);

        Assert.NotNull(app.WaitFor("SongDescriptionBox", Short));
        Assert.NotNull(app.WaitFor("IdentifyButton", Short));

        SelectTab(app.WaitFor("AskAiRecommendTab", Short));
        Assert.NotNull(app.WaitFor("RecommendPromptBox", Short));
        Assert.NotNull(app.WaitFor("RecommendButton", Short));

        SelectTab(app.WaitFor("AskAiChatTab", Short));
        Assert.NotNull(app.WaitFor("ChatInputBox", Short));
        Assert.NotNull(app.WaitFor("NewChatButton", Short));
        Assert.NotNull(app.WaitFor("ChatSessionList", Short));
        Assert.NotNull(app.WaitFor("ChatHint", Short));
        // No key in the test profile: nothing can be sent yet.
        Assert.False(app.WaitFor("ChatSendButton", Short).IsEnabled);

        SelectTab(app.WaitFor("AskAiNameTab", Short));
    }

    [SkippableFact]
    public void Without_a_key_Ask_AI_says_what_to_set_up_and_opens_AI_settings()
    {
        OnWindowsOnly();
        app.Navigate("NavAskAi");
        app.WaitFor(app.ContentRoot, "AskAiPage", AppSession.StartupTimeout);
        SelectTab(app.WaitFor("AskAiNameTab", Short));

        var status = app.WaitFor("AskAiStatus", Short);
        var text = string.Join(" ", status.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(t => t.Name));
        Assert.Contains("Settings > AI", text);

        app.WaitFor("AskAiOpenSettingsButton", Short).Patterns.Invoke.Pattern.Invoke();
        app.WaitFor(app.ContentRoot, "AiSettingsPage", Short);
    }

    [SkippableFact]
    public void AI_settings_has_engine_keys_test_detect_help_and_models()
    {
        OnWindowsOnly();
        app.Navigate("NavAiSettings");
        app.WaitFor(app.ContentRoot, "AiSettingsPage", AppSession.StartupTimeout);

        var engine = app.WaitFor("AiEngineComboBox", Short);
        Assert.Equal("AI engine", engine.Name);
        Assert.NotNull(app.WaitForInTree("MistralKeyBox", Short));
        Assert.NotNull(app.WaitForInTree("MistralSaveKeyButton", Short));
        Assert.NotNull(app.WaitForInTree("MistralTestButton", Short));
        Assert.NotNull(app.WaitForInTree("MistralModelComboBox", Short));
        Assert.Equal("Not set", app.WaitForInTree("MistralKeyStatus", Short).Name);
        Assert.NotNull(app.WaitForInTree("OpenRouterExpander", Short));
        Assert.NotNull(app.WaitForInTree("LocalServerExpander", Short));
        Assert.NotNull(app.WaitForInTree("AiKeyHelpExpander", Short));
        Assert.NotNull(app.WaitForInTree("ImportModelButton", Short));
        Assert.StartsWith("Models use", app.WaitForInTree("ModelStorageText", Short).Name);

        var catalog = app.WaitForInTree("ModelCatalogList", Short);
        Assert.NotEmpty(catalog.FindAllChildren());
    }

    [SkippableFact]
    public void Settings_links_to_AI_settings()
    {
        OnWindowsOnly();
        app.Navigate("NavSettings");
        app.WaitFor(app.ContentRoot, "SettingsPage", Short);
        var card = app.WaitForInTree("OpenAiSettingsCard", Short);
        if (card.Patterns.Invoke.IsSupported) card.Patterns.Invoke.Pattern.Invoke();
        else card.Click();
        app.WaitFor(app.ContentRoot, "AiSettingsPage", Short);
    }
}
