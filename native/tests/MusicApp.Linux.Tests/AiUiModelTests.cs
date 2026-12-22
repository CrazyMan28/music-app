using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class AiUiModelTests
{
    [Fact]
    public void Engine_choices_are_the_three_providers_then_this_computer()
    {
        Assert.Equal(["Mistral AI", "OpenRouter", "Local server", "On this computer"], AiUiModel.EngineLabels);
        Assert.Equal(0, AiUiModel.EngineIndex(new AppSettings { AiEngine = AiEngine.Cloud, AiProvider = AiProvider.Mistral }));
        Assert.Equal(1, AiUiModel.EngineIndex(new AppSettings { AiEngine = AiEngine.Cloud, AiProvider = AiProvider.OpenRouter }));
        Assert.Equal(2, AiUiModel.EngineIndex(new AppSettings { AiEngine = AiEngine.Cloud, AiProvider = AiProvider.LocalServer }));
        // On device wins whatever provider is remembered for the cloud.
        Assert.Equal(3, AiUiModel.EngineIndex(new AppSettings { AiEngine = AiEngine.OnDevice, AiProvider = AiProvider.OpenRouter }));
    }

    [Fact]
    public void Choosing_an_engine_selects_the_cloud_provider_or_on_device()
    {
        var ai = new RecordingAi();
        AiUiModel.ApplyEngine(ai, 1);
        AiUiModel.ApplyEngine(ai, 2);
        AiUiModel.ApplyEngine(ai, 3);
        AiUiModel.ApplyEngine(ai, 0);
        Assert.Equal(["cloud OpenRouter", "cloud LocalServer", "on-device", "cloud Mistral"], ai.Calls);
        Assert.Throws<ArgumentOutOfRangeException>(() => AiUiModel.ApplyEngine(ai, 4));
    }

    [Fact]
    public void Ready_needs_no_message()
    {
        Assert.Null(AiUiModel.Problem(AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral)));
    }

    [Fact]
    public void A_missing_key_names_the_provider_and_points_at_settings()
    {
        var p = AiUiModel.Problem(AiReadiness.MissingKey(AiProvider.OpenRouter))!;
        Assert.Equal("Set up OpenRouter", p.Title);
        Assert.Contains("API key", p.Description);
        Assert.Contains("model", p.Description);
        Assert.Equal("Open AI settings", p.Button);

        var mistral = AiUiModel.Problem(AiReadiness.MissingKey(AiProvider.Mistral))!;
        Assert.Equal("Set up Mistral", mistral.Title);
        Assert.Contains("API key", mistral.Description);
    }

    [Fact]
    public void A_local_server_without_a_model_says_to_pick_one()
    {
        var p = AiUiModel.Problem(AiReadiness.MissingKey(AiProvider.LocalServer))!;
        Assert.Equal("Set up the local server", p.Title);
        Assert.Contains("Ollama", p.Description);
        Assert.DoesNotContain("API key", p.Description);
    }

    [Fact]
    public void On_device_without_a_model_says_to_download_one()
    {
        var p = AiUiModel.Problem(AiReadiness.MissingModel)!;
        Assert.Equal("Download a model", p.Title);
        Assert.Contains("on this computer", p.Description);
    }

    [Fact]
    public void Chat_problems_explain_that_chat_needs_a_provider()
    {
        var p = AiUiModel.ChatProblem(AiReadiness.MissingKey(AiProvider.Mistral))!;
        Assert.Contains("Library chat", p.Description);
        Assert.Null(AiUiModel.ChatProblem(AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral)));
    }

    [Fact]
    public void Stored_keys_are_never_shown_only_whether_one_is_saved()
    {
        Assert.Equal("A key is saved. Type a new one to replace it.", AiUiModel.KeyStatus("sk-secret-123"));
        Assert.Equal("No key yet", AiUiModel.KeyStatus(null));
        Assert.Equal("No key yet", AiUiModel.KeyStatus("  "));
        Assert.DoesNotContain("sk-secret", AiUiModel.KeyStatus("sk-secret-123"));
    }

    [Fact]
    public void Key_links_go_to_each_providers_key_page()
    {
        Assert.Equal("https://console.mistral.ai/api-keys", AiUiModel.KeyPage(AiProvider.Mistral));
        Assert.Equal("https://openrouter.ai/keys", AiUiModel.KeyPage(AiProvider.OpenRouter));
        Assert.Null(AiUiModel.KeyPage(AiProvider.LocalServer));
    }

    [Fact]
    public void Model_choices_keep_the_saved_model_first_and_drop_duplicates()
    {
        Assert.Equal(["b", "a", "c"], AiUiModel.ModelChoices("b", ["a", "b", "c"]));
        Assert.Equal(["a", "c"], AiUiModel.ModelChoices(null, ["a", "c", "a"]));
        Assert.Equal(["x"], AiUiModel.ModelChoices("x", []));
        Assert.Empty(AiUiModel.ModelChoices("  ", []));
    }

    [Fact]
    public void Mistral_offers_its_usual_models_before_a_test()
    {
        var choices = AiUiModel.ModelChoices(AiEndpoints.DefaultMistralModel, AiUiModel.MistralDefaults);
        Assert.Equal(AiEndpoints.DefaultMistralModel, choices[0]);
        Assert.Contains("mistral-large-latest", choices);
    }

    [Fact]
    public void Test_results_say_how_many_models_and_free_ones()
    {
        Assert.Equal("Connected. 3 models.", AiUiModel.TestMessage(AiResult<AiConnectionInfo>.Success(new(["a", "b", "c"]))));
        Assert.Equal("Connected. 1 model.", AiUiModel.TestMessage(AiResult<AiConnectionInfo>.Success(new(["a"]))));
        Assert.Equal("Connected. 3 models, 2 free.", AiUiModel.TestMessage(AiResult<AiConnectionInfo>.Success(new(["a", "b", "c"], 2))));
        Assert.Equal("Wrong key", AiUiModel.TestMessage(AiResult<AiConnectionInfo>.Failure("Wrong key")));
    }

    [Fact]
    public void Detection_names_the_server_or_says_none_answered()
    {
        Assert.Equal("Found Ollama with 2 models.", AiUiModel.DetectMessage(new LocalServerDetection(AiEndpoints.OllamaUrl, LocalServerKind.Ollama, ["a", "b"])));
        Assert.Equal("Found LM Studio with 1 model.", AiUiModel.DetectMessage(new LocalServerDetection(AiEndpoints.LmStudioUrl, LocalServerKind.LmStudio, ["a"])));
        Assert.Equal("Found a server with 0 models.", AiUiModel.DetectMessage(new LocalServerDetection("http://x/v1", LocalServerKind.Other, [])));
        Assert.Equal("Neither Ollama nor LM Studio answered on this computer.", AiUiModel.DetectMessage(null));
    }

    private static readonly LocalModelSpec Spec = LocalModelCatalog.Gguf[1];

    [Fact]
    public void A_catalog_model_can_be_downloaded_when_nothing_is_going_on()
    {
        var state = AiUiModel.CatalogState(Spec, [], new Dictionary<string, ModelDownload>(), active: null);
        Assert.Equal(CatalogModelState.Kind.NotInstalled, state.State);
    }

    [Fact]
    public void A_running_download_shows_its_fraction_and_bytes()
    {
        var downloads = new Dictionary<string, ModelDownload>
        {
            [Spec.Id] = new(Spec.Id, ModelDownloadState.Running, 250_000_000, 1_000_000_000),
        };
        var state = AiUiModel.CatalogState(Spec, [], downloads, active: null);
        Assert.Equal(CatalogModelState.Kind.Downloading, state.State);
        Assert.Equal(0.25, state.Fraction);
        Assert.Equal("250 MB of 1.0 GB", state.Detail);
    }

    [Fact]
    public void A_queued_download_has_no_fraction_yet()
    {
        var downloads = new Dictionary<string, ModelDownload> { [Spec.Id] = new(Spec.Id, ModelDownloadState.Queued) };
        var state = AiUiModel.CatalogState(Spec, [], downloads, active: null);
        Assert.Equal(CatalogModelState.Kind.Downloading, state.State);
        Assert.Null(state.Fraction);
        Assert.Equal("Starting…", state.Detail);
    }

    [Fact]
    public void A_failed_download_shows_the_error()
    {
        var downloads = new Dictionary<string, ModelDownload> { [Spec.Id] = new(Spec.Id, ModelDownloadState.Failed, Error: "Disk full") };
        var state = AiUiModel.CatalogState(Spec, [], downloads, active: null);
        Assert.Equal(CatalogModelState.Kind.Failed, state.State);
        Assert.Equal("Disk full", state.Detail);
    }

    [Fact]
    public void An_installed_model_is_installed_or_in_use()
    {
        var installed = new InstalledModel(Spec.Id, Spec.Name, "/m/x.gguf", Spec.Format, Spec.MaxTokens, false);
        Assert.Equal(CatalogModelState.Kind.Installed, AiUiModel.CatalogState(Spec, [installed], new Dictionary<string, ModelDownload>(), active: null).State);
        Assert.Equal(CatalogModelState.Kind.InUse, AiUiModel.CatalogState(Spec, [installed], new Dictionary<string, ModelDownload>(), active: installed).State);
    }

    [Fact]
    public void Catalog_subtitle_has_size_ram_and_license()
    {
        Assert.Equal("1.1 GB · needs 8 GB of memory · Apache 2.0", AiUiModel.CatalogSubtitle(Spec));
    }

    [Fact]
    public void Storage_line_says_used_and_free()
    {
        Assert.Equal("Models use 1.1 GB · 20.0 GB free", AiUiModel.StorageLine(1_117_320_736, 20_000_000_000));
        Assert.Equal("No models yet · 20.0 GB free", AiUiModel.StorageLine(0, 20_000_000_000));
    }

    [Fact]
    public void Chat_deletes_are_confirmed_with_what_goes()
    {
        var song = AiUiModel.ConfirmText(new PendingLibraryConfirm(PendingLibraryAction.DeleteSong, 4, "Night Drive – The Synths"));
        Assert.Equal("Delete “Night Drive – The Synths”?", song.Heading);
        Assert.Contains("file", song.Body);
        Assert.Equal("Delete song", song.Button);
        var playlist = AiUiModel.ConfirmText(new PendingLibraryConfirm(PendingLibraryAction.DeletePlaylist, 2, "Road trip"));
        Assert.Equal("Delete playlist “Road trip”?", playlist.Heading);
        Assert.Contains("songs stay", playlist.Body);
        Assert.Equal("Delete playlist", playlist.Button);
    }

    [Fact]
    public void Chat_input_is_capped()
    {
        Assert.Equal(LibraryChatAssistant.MaxInput, AiUiModel.ChatMaxInput);
    }

    private sealed class RecordingAi : IAiAssistant
    {
        public List<string> Calls { get; } = [];
        public void SelectCloud(AiProvider provider) => Calls.Add($"cloud {provider}");
        public void SelectOnDevice() => Calls.Add("on-device");
        public AiReadiness Readiness() => throw new NotSupportedException();
        public AiReadiness ChatReadiness() => throw new NotSupportedException();
        public event EventHandler? ReadinessChanged { add { } remove { } }
        public void UseOnDeviceModel(string modelId) => throw new NotSupportedException();
        public void SetApiKey(AiProvider provider, string? key) => throw new NotSupportedException();
        public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AiResult<IReadOnlyList<MusicApp.Core.Online.SearchResult>>> FindCandidatesAsync(SongQuery query, int maxResults = AiAssistant.MaxCandidates, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AiResult<NameThatSongResult>> NameThatSongAsync(string description, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<MusicApp.Core.Online.SearchResult?> FindMatchAsync(SongRecommendation recommendation, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, MusicApp.Core.Online.SearchResult?>> FindMatchesAsync(IReadOnlyList<SongRecommendation> recommendations, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
