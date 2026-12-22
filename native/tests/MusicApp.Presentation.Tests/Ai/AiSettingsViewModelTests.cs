using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Presentation.Ai;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests.Ai;

public class AiSettingsViewModelTests
{
    private readonly FakeAi _ai = new();
    private readonly FakeCloudAi _cloud = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeSecrets _secrets = new();
    private readonly FakeShell _shell = new();
    private readonly QueueDispatcher _ui = new();

    private AiSettingsViewModel Create() => new(_ai, _cloud, _settings, _secrets, _shell, _ui);

    [Fact]
    public void Engine_choice_follows_the_settings_and_selects_through_the_assistant()
    {
        _settings.Update(s => s with { AiEngine = AiEngine.Cloud, AiProvider = AiProvider.OpenRouter });
        var vm = Create();
        Assert.Equal(["Mistral AI (cloud)", "OpenRouter (cloud, free models)", "Local server (Ollama or LM Studio)", "On this PC (no internet)"], vm.EngineChoices.Select(c => c.Label));
        Assert.Equal(1, vm.EngineIndex);
        Assert.True(vm.IsOpenRouter);
        Assert.False(vm.IsMistral);

        vm.EngineIndex = 3;
        Assert.Equal(["SelectOnDevice"], _ai.Calls);
        vm.EngineIndex = 2;
        Assert.Equal("SelectCloud(LocalServer)", _ai.Calls[^1]);
    }

    [Fact]
    public void Settings_changes_on_any_thread_reach_the_page_on_the_ui_thread()
    {
        var vm = Create();
        _settings.Update(s => s with { AiEngine = AiEngine.OnDevice });
        Assert.False(vm.IsOnDevice);
        _ui.RunAll();
        Assert.True(vm.IsOnDevice);
        Assert.Equal(3, vm.EngineIndex);
    }

    [Fact]
    public void Saving_a_key_stores_it_and_shows_Saved_never_the_key()
    {
        var vm = Create();
        Assert.Equal("Not set", vm.MistralKeyStatus);

        vm.SaveApiKey(AiProvider.Mistral, "  sk-123  ");
        Assert.Equal("SetApiKey(Mistral,  sk-123  )", _ai.Calls.Single());
        _secrets.Set(AiSecretNames.MistralApiKey, "sk-123");
        vm.SaveApiKey(AiProvider.Mistral, "sk-123");

        Assert.Equal("Saved", vm.MistralKeyStatus);
        Assert.True(vm.HasMistralKey);
        Assert.DoesNotContain("sk-123", vm.MistralKeyStatus);
    }

    [Fact]
    public void A_blank_key_is_not_saved_over_the_old_one_but_remove_clears_it()
    {
        _secrets.Set(AiSecretNames.OpenRouterApiKey, "old");
        var vm = Create();
        vm.SaveApiKey(AiProvider.OpenRouter, "  ");
        Assert.Empty(_ai.Calls);
        Assert.Equal("Saved", vm.OpenRouterKeyStatus);

        vm.RemoveApiKey(AiProvider.OpenRouter);
        Assert.Equal("SetApiKey(OpenRouter,null)", _ai.Calls.Single());
    }

    [Fact]
    public async Task Test_connection_uses_the_typed_key_or_else_the_saved_one_and_lists_the_models()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "saved");
        _cloud.TestResult = AiResult<AiConnectionInfo>.Success(new AiConnectionInfo(["mistral-small-latest", "mistral-large-latest"]));
        var vm = Create();

        await vm.TestConnectionAsync(AiProvider.Mistral, "typed").DrainingUi(_ui);
        await vm.TestConnectionAsync(AiProvider.Mistral, "").DrainingUi(_ui);

        Assert.Equal([(AiProvider.Mistral, "typed"), (AiProvider.Mistral, "saved")], _cloud.Tests);
        Assert.Equal("Connected. 2 models available.", vm.MistralTestResult);
        Assert.Equal(["mistral-small-latest", "mistral-large-latest"], vm.MistralModels);
    }

    [Fact]
    public async Task OpenRouter_shows_how_many_models_are_free_and_failures_say_why()
    {
        _cloud.TestResult = AiResult<AiConnectionInfo>.Success(new AiConnectionInfo(["a:free", "b"], FreeModelCount: 1));
        var vm = Create();
        await vm.TestConnectionAsync(AiProvider.OpenRouter, "k").DrainingUi(_ui);
        Assert.Equal("Connected. 2 models available, 1 free.", vm.OpenRouterTestResult);

        _cloud.TestResult = AiResult<AiConnectionInfo>.Failure("OpenRouter rejected the API key.");
        await vm.TestConnectionAsync(AiProvider.OpenRouter, "k").DrainingUi(_ui);
        Assert.Equal("Couldn't connect: OpenRouter rejected the API key.", vm.OpenRouterTestResult);
    }

    [Fact]
    public async Task A_key_that_breaks_the_request_is_never_shown_back()
    {
        _cloud.Throws = () => new FormatException("The format of value 'Bearer sk-a,b' is invalid.");
        var vm = Create();
        await vm.TestConnectionAsync(AiProvider.Mistral, "sk-a,b").DrainingUi(_ui);
        Assert.DoesNotContain("sk-a,b", vm.MistralTestResult);
        Assert.Contains("characters an API key can't have", vm.MistralTestResult);

        _cloud.Throws = () => new InvalidOperationException("Request to https://x failed with header Bearer sk-secret-123");
        await vm.TestConnectionAsync(AiProvider.Mistral, "sk-secret-123").DrainingUi(_ui);
        Assert.DoesNotContain("sk-secret-123", vm.MistralTestResult);
    }

    [Fact]
    public void A_key_with_characters_no_API_key_has_is_not_saved()
    {
        var vm = Create();
        vm.SaveApiKey(AiProvider.Mistral, "sk-a,b");
        vm.SaveApiKey(AiProvider.OpenRouter, "sk-\"quoted\"");
        vm.SaveApiKey(AiProvider.OpenRouter, "sk-two words");
        Assert.Empty(_ai.Calls);
        Assert.Equal("That key has characters an API key can't have.", vm.MistralTestResult);
        Assert.DoesNotContain("quoted", vm.OpenRouterTestResult);
        Assert.Equal("Not set", vm.MistralKeyStatus);
    }

    [Fact]
    public async Task The_local_server_is_tested_at_its_address_and_detect_fills_it_in()
    {
        var vm = Create();
        vm.LocalServerUrl = "http://pc:11434/v1";
        await vm.TestConnectionAsync(AiProvider.LocalServer, "").DrainingUi(_ui);
        Assert.Equal((AiProvider.LocalServer, "http://pc:11434/v1"), _cloud.Tests.Single());
        Assert.Equal("http://pc:11434/v1", _settings.Current.LocalServerUrl);

        _cloud.Detection = new LocalServerDetection("http://localhost:1234/v1", LocalServerKind.LmStudio, ["qwen", "llama"]);
        await vm.DetectLocalServerAsync().DrainingUi(_ui);
        Assert.Equal("http://localhost:1234/v1", vm.LocalServerUrl);
        Assert.Equal(["qwen", "llama"], vm.LocalServerModels);
        Assert.Equal("Found LM Studio with 2 models.", vm.LocalServerTestResult);
        Assert.Equal("qwen", _settings.Current.LocalServerModel);

        _cloud.Detection = null;
        await vm.DetectLocalServerAsync().DrainingUi(_ui);
        Assert.Equal("No local server found. Start Ollama or LM Studio, then try again.", vm.LocalServerTestResult);
    }

    [Fact]
    public void Model_choices_are_saved_to_the_settings()
    {
        var vm = Create();
        Assert.Equal(AiEndpoints.DefaultMistralModel, vm.MistralModel);
        vm.MistralModel = "mistral-large-latest";
        vm.OpenRouterModel = " meta-llama/llama-3.3-70b-instruct:free ";
        vm.LocalServerModel = "llama3.2";
        Assert.Equal("mistral-large-latest", _settings.Current.MistralModel);
        Assert.Equal("meta-llama/llama-3.3-70b-instruct:free", _settings.Current.OpenRouterModel);
        Assert.Equal("llama3.2", _settings.Current.LocalServerModel);
    }

    [Fact]
    public void Key_links_open_in_the_browser()
    {
        var vm = Create();
        vm.OpenLinkCommand.Execute(AiSettingsViewModel.MistralKeysUrl);
        vm.OpenLinkCommand.Execute(AiSettingsViewModel.OpenRouterKeysUrl);
        Assert.Equal(["OpenUri(https://console.mistral.ai/api-keys)", "OpenUri(https://openrouter.ai/keys)"], _shell.Calls);
    }

    [Fact]
    public void Status_follows_readiness()
    {
        _ai.Ready = AiReadiness.MissingKey(AiProvider.Mistral);
        var vm = Create();
        Assert.True(vm.HasProblem);
        _ai.Ready = AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral);
        _ai.RaiseReadinessChanged();
        _ui.RunAll();
        Assert.False(vm.HasProblem);
        Assert.Equal("Answers come from Mistral.", vm.StatusText);
    }
}
