using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Ai;
using MusicApp.Core.Settings;

namespace MusicApp.Presentation.Ai;

/// <summary>An entry of the "Who answers" picker.</summary>
public sealed record AiEngineChoice(string Label, AiEngine Engine, AiProvider Provider);

/// <summary>
/// Settings > AI (AiSettingsScreen.kt): which AI answers, the API keys (saved in the secret store, never shown
/// again: the page only says "Saved"), "Test connection" with the model count, the model pickers, and the local
/// server's address with "Detect". Settings and readiness changes may arrive on any thread; they reach the page
/// through the dispatcher.
/// </summary>
public sealed partial class AiSettingsViewModel : ObservableObject
{
    public const string MistralKeysUrl = "https://console.mistral.ai/api-keys";
    public const string OpenRouterKeysUrl = "https://openrouter.ai/keys";
    public const string OpenRouterFreeModelsUrl = "https://openrouter.ai/models?q=free";
    public const string OllamaDownloadUrl = "https://ollama.com/download";
    public const string LmStudioDownloadUrl = "https://lmstudio.ai/download";

    private readonly IAiAssistant _ai;
    private readonly ICloudAi _cloud;
    private readonly ISettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly IPlatformShell _shell;
    private readonly IUiDispatcher _ui;
    private bool _syncing;

    public AiSettingsViewModel(IAiAssistant ai, ICloudAi cloud, ISettingsStore settings, ISecretStore secrets, IPlatformShell shell, IUiDispatcher ui)
    {
        _ai = ai;
        _cloud = cloud;
        _settings = settings;
        _secrets = secrets;
        _shell = shell;
        _ui = ui;
        Sync(settings.Current);
        RefreshKeys();
        RefreshStatus();
        _settings.Changed += (_, current) => _ui.Post(() => Sync(current));
        _ai.ReadinessChanged += (_, _) => _ui.Post(() =>
        {
            RefreshKeys();
            RefreshStatus();
        });
    }

    public IReadOnlyList<AiEngineChoice> EngineChoices { get; } =
    [
        new("Mistral AI (cloud)", AiEngine.Cloud, AiProvider.Mistral),
        new("OpenRouter (cloud, free models)", AiEngine.Cloud, AiProvider.OpenRouter),
        new("Local server (Ollama or LM Studio)", AiEngine.Cloud, AiProvider.LocalServer),
        new("On this PC (no internet)", AiEngine.OnDevice, AiProvider.Mistral),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMistral), nameof(IsOpenRouter), nameof(IsLocalServer), nameof(IsOnDevice))]
    public partial int EngineIndex { get; set; }

    public bool IsMistral => EngineIndex == 0;
    public bool IsOpenRouter => EngineIndex == 1;
    public bool IsLocalServer => EngineIndex == 2;
    public bool IsOnDevice => EngineIndex == 3;

    partial void OnEngineIndexChanged(int value)
    {
        if (_syncing || value < 0 || value >= EngineChoices.Count) return;
        var choice = EngineChoices[value];
        if (choice.Engine == AiEngine.OnDevice) _ai.SelectOnDevice();
        else _ai.SelectCloud(choice.Provider);
    }

    [ObservableProperty]
    public partial bool HasProblem { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    // Keys: the page shows whether one is saved, never the key.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MistralKeyStatus))]
    public partial bool HasMistralKey { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpenRouterKeyStatus))]
    public partial bool HasOpenRouterKey { get; private set; }

    public string MistralKeyStatus => HasMistralKey ? "Saved" : "Not set";
    public string OpenRouterKeyStatus => HasOpenRouterKey ? "Saved" : "Not set";

    // Models

    [ObservableProperty]
    public partial string MistralModel { get; set; } = AiEndpoints.DefaultMistralModel;

    [ObservableProperty]
    public partial string OpenRouterModel { get; set; } = "";

    [ObservableProperty]
    public partial string LocalServerModel { get; set; } = "";

    [ObservableProperty]
    public partial string LocalServerUrl { get; set; } = AiEndpoints.OllamaUrl;

    public ObservableCollection<string> MistralModels { get; } = [];
    public ObservableCollection<string> OpenRouterModels { get; } = [];
    public ObservableCollection<string> LocalServerModels { get; } = [];

    [ObservableProperty]
    public partial string? MistralTestResult { get; private set; }

    [ObservableProperty]
    public partial string? OpenRouterTestResult { get; private set; }

    [ObservableProperty]
    public partial string? LocalServerTestResult { get; private set; }

    [ObservableProperty]
    public partial bool IsTesting { get; private set; }

    partial void OnMistralModelChanged(string value)
    {
        if (_syncing) return;
        var model = value.Trim();
        _settings.Update(s => s with { MistralModel = model.Length == 0 ? AiEndpoints.DefaultMistralModel : model });
    }

    partial void OnOpenRouterModelChanged(string value)
    {
        if (_syncing) return;
        var model = value.Trim();
        _settings.Update(s => s with { OpenRouterModel = model.Length == 0 ? null : model });
    }

    partial void OnLocalServerModelChanged(string value)
    {
        if (_syncing) return;
        var model = value.Trim();
        _settings.Update(s => s with { LocalServerModel = model.Length == 0 ? null : model });
    }

    partial void OnLocalServerUrlChanged(string value)
    {
        if (_syncing) return;
        var url = value.Trim();
        _settings.Update(s => s with { LocalServerUrl = url.Length == 0 ? AiEndpoints.OllamaUrl : url });
    }

    /// <summary>Saves a typed key. A blank box leaves the saved key alone (use <see cref="RemoveApiKey"/> to clear it).</summary>
    public void SaveApiKey(AiProvider provider, string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || !provider.NeedsApiKey()) return;
        if (!ApiKeyCharacters.AreValid(key.Trim()))
        {
            SetTestResult(provider, ApiKeyCharacters.Message); // never the key itself
            return;
        }
        _ai.SetApiKey(provider, key);
        RefreshKeys();
        RefreshStatus();
    }

    public void RemoveApiKey(AiProvider provider)
    {
        if (!provider.NeedsApiKey()) return;
        _ai.SetApiKey(provider, null);
        RefreshKeys();
        RefreshStatus();
    }

    /// <summary>
    /// Tests the key just typed, or the saved one when the box is empty; the local server is tested at its address.
    /// The models it lists fill that provider's picker.
    /// </summary>
    public async Task TestConnectionAsync(AiProvider provider, string? typed)
    {
        var value = provider == AiProvider.LocalServer
            ? LocalServerUrl.Trim()
            : !string.IsNullOrWhiteSpace(typed) ? typed.Trim() : SavedKey(provider) ?? "";
        if (provider != AiProvider.LocalServer && value.Length == 0)
        {
            SetTestResult(provider, $"Paste your {provider.ShortName()} API key first.");
            return;
        }
        IsTesting = true;
        SetTestResult(provider, "Testing…");
        try
        {
            var result = await Task.Run(() => _cloud.TestConnectionAsync(provider, value)).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                if (!result.IsSuccess)
                {
                    SetTestResult(provider, $"Couldn't connect: {AiErrorText.Scrub(result.Error, value)}");
                    return;
                }
                var info = result.Value!;
                var text = $"Connected. {Models(info.Models.Count)} available";
                if (info.FreeModelCount is { } free) text += $", {free} free";
                SetTestResult(provider, text + ".");
                Fill(ModelsFor(provider), info.Models);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => SetTestResult(provider, $"Couldn't connect: {AiErrorText.For(ex, value)}")).ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() => IsTesting = false).ConfigureAwait(false);
        }
    }

    /// <summary>Looks for Ollama or LM Studio on this PC and fills in its address and models.</summary>
    [RelayCommand]
    public async Task DetectLocalServerAsync()
    {
        IsTesting = true;
        LocalServerTestResult = "Looking for Ollama and LM Studio…";
        try
        {
            var found = await Task.Run(() => _cloud.DetectLocalServerAsync()).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                if (found is null)
                {
                    LocalServerTestResult = "No local server found. Start Ollama or LM Studio, then try again.";
                    return;
                }
                LocalServerUrl = found.BaseUrl;
                Fill(LocalServerModels, found.Models);
                var name = found.Kind switch { LocalServerKind.Ollama => "Ollama", LocalServerKind.LmStudio => "LM Studio", _ => "a local server" };
                LocalServerTestResult = $"Found {name} with {Models(found.Models.Count)}.";
                if (string.IsNullOrWhiteSpace(LocalServerModel) && found.Models.Count > 0) LocalServerModel = found.Models[0];
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => LocalServerTestResult = $"Couldn't look for a local server: {AiErrorText.For(ex)}").ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() => IsTesting = false).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url)) _shell.OpenUri(url);
    }

    private static string Models(int count) => count == 1 ? "1 model" : $"{count} models";

    private string? SavedKey(AiProvider provider) =>
        AiSecretNames.For(provider) is { } name && _secrets.Get(name) is { } key && !string.IsNullOrWhiteSpace(key) ? key : null;

    private ObservableCollection<string> ModelsFor(AiProvider provider) => provider switch
    {
        AiProvider.Mistral => MistralModels,
        AiProvider.OpenRouter => OpenRouterModels,
        _ => LocalServerModels,
    };

    private void SetTestResult(AiProvider provider, string text)
    {
        switch (provider)
        {
            case AiProvider.Mistral: MistralTestResult = text; break;
            case AiProvider.OpenRouter: OpenRouterTestResult = text; break;
            default: LocalServerTestResult = text; break;
        }
    }

    private static void Fill(ObservableCollection<string> target, IReadOnlyList<string> models)
    {
        target.Clear();
        foreach (var m in models) target.Add(m);
    }

    private void RefreshKeys()
    {
        HasMistralKey = SavedKey(AiProvider.Mistral) is not null;
        HasOpenRouterKey = SavedKey(AiProvider.OpenRouter) is not null;
    }

    private void RefreshStatus()
    {
        var status = AiStatus.Describe(_ai.Readiness());
        HasProblem = status.HasProblem;
        StatusText = status.Text;
    }

    private void Sync(AppSettings s)
    {
        _syncing = true;
        try
        {
            EngineIndex = s.AiEngine == AiEngine.OnDevice ? 3 : s.AiProvider switch
            {
                AiProvider.OpenRouter => 1,
                AiProvider.LocalServer => 2,
                _ => 0,
            };
            MistralModel = string.IsNullOrWhiteSpace(s.MistralModel) ? AiEndpoints.DefaultMistralModel : s.MistralModel;
            OpenRouterModel = s.OpenRouterModel ?? "";
            LocalServerModel = s.LocalServerModel ?? "";
            LocalServerUrl = s.LocalServerUrl ?? AiEndpoints.OllamaUrl;
        }
        finally
        {
            _syncing = false;
        }
        RefreshStatus();
    }
}
