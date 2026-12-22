using MusicApp.Core.Ai;
using MusicApp.Core.Settings;

namespace MusicApp.Linux.Ui;

/// <summary>What the AI screens say and offer, without GTK (so it is unit-tested).</summary>
public static class AiUiModel
{
    /// <summary>The AI engine picker: the three providers, then a model on this computer.</summary>
    public static IReadOnlyList<string> EngineLabels { get; } =
        ["Mistral AI", "OpenRouter", "Local server", "On this computer"];

    private static readonly AiProvider[] Providers = [AiProvider.Mistral, AiProvider.OpenRouter, AiProvider.LocalServer];
    private const int OnDeviceIndex = 3;

    /// <summary>Mistral's models to pick from before a connection test lists the account's own.</summary>
    public static IReadOnlyList<string> MistralDefaults { get; } =
        [AiEndpoints.DefaultMistralModel, "mistral-medium-latest", "mistral-large-latest", "open-mistral-nemo"];

    public static int EngineIndex(AppSettings settings) =>
        settings.AiEngine == AiEngine.OnDevice ? OnDeviceIndex : Array.IndexOf(Providers, settings.AiProvider);

    public static void ApplyEngine(IAiAssistant ai, int index)
    {
        if (index == OnDeviceIndex) ai.SelectOnDevice();
        else if (index >= 0 && index < Providers.Length) ai.SelectCloud(Providers[index]);
        else throw new ArgumentOutOfRangeException(nameof(index), index, "Not an engine choice");
    }

    public static AiProblem? Problem(AiReadiness readiness) => readiness.Kind switch
    {
        AiReadinessKind.Ready => null,
        AiReadinessKind.MissingModel => new AiProblem("Download a model",
            "The AI runs on this computer, but no model is installed yet. Download one in AI settings, or pick a cloud provider.",
            "Open AI settings"),
        _ => readiness.Provider switch
        {
            AiProvider.LocalServer => new AiProblem("Set up the local server",
                "Start Ollama or LM Studio, then pick its address and a model in AI settings.", "Open AI settings"),
            AiProvider.OpenRouter => new AiProblem("Set up OpenRouter",
                "Add your OpenRouter API key and choose a model in AI settings.", "Open AI settings"),
            var p => new AiProblem($"Set up {(p ?? AiProvider.Mistral).ShortName()}",
                $"Add your {(p ?? AiProvider.Mistral).ShortName()} API key in AI settings.", "Open AI settings"),
        },
    };

    /// <summary>Library chat uses tools, so it always runs on the cloud provider (or local server), even when the rest is on device.</summary>
    public static AiProblem? ChatProblem(AiReadiness readiness) =>
        Problem(readiness) is { } p
            ? p with { Description = $"Library chat needs Mistral, OpenRouter or a local server. {p.Description}" }
            : null;

    public static string KeyStatus(string? stored) =>
        string.IsNullOrWhiteSpace(stored) ? "No key yet" : "A key is saved. Type a new one to replace it.";

    public static string? KeyPage(AiProvider provider) => provider switch
    {
        AiProvider.Mistral => "https://console.mistral.ai/api-keys",
        AiProvider.OpenRouter => "https://openrouter.ai/keys",
        _ => null,
    };

    public static IReadOnlyList<string> ModelChoices(string? saved, IReadOnlyList<string> found)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(saved)) list.Add(saved);
        foreach (var m in found)
            if (!string.IsNullOrWhiteSpace(m) && !list.Contains(m)) list.Add(m);
        return list;
    }

    public static string TestMessage(AiResult<AiConnectionInfo> result)
    {
        if (!result.IsSuccess) return result.Error!;
        var info = result.Value!;
        var models = Count(info.Models.Count, "model");
        return info.FreeModelCount is { } free ? $"Connected. {models}, {free} free." : $"Connected. {models}.";
    }

    public static string DetectMessage(LocalServerDetection? found)
    {
        if (found is null) return "Neither Ollama nor LM Studio answered on this computer.";
        var name = found.Kind switch
        {
            LocalServerKind.Ollama => "Ollama",
            LocalServerKind.LmStudio => "LM Studio",
            _ => "a server",
        };
        return $"Found {name} with {Count(found.Models.Count, "model")}.";
    }

    public static CatalogModelState CatalogState(LocalModelSpec spec, IReadOnlyList<InstalledModel> installed,
        IReadOnlyDictionary<string, ModelDownload> downloads, InstalledModel? active)
    {
        if (downloads.TryGetValue(spec.Id, out var d))
        {
            return d.State switch
            {
                ModelDownloadState.Failed => new(CatalogModelState.Kind.Failed, null, d.Error ?? "The download failed."),
                ModelDownloadState.Running when d.Total > 0 => new(CatalogModelState.Kind.Downloading, d.Fraction,
                    $"{ModelFiles.FormatBytes(d.Bytes)} of {ModelFiles.FormatBytes(d.Total)}"),
                _ => new(CatalogModelState.Kind.Downloading, null, "Starting…"),
            };
        }
        if (installed.Any(m => m.Id == spec.Id))
            return new(active?.Id == spec.Id ? CatalogModelState.Kind.InUse : CatalogModelState.Kind.Installed, null, null);
        return new(CatalogModelState.Kind.NotInstalled, null, null);
    }

    public static string CatalogSubtitle(LocalModelSpec spec) =>
        $"{ModelFiles.FormatBytes(spec.SizeBytes)} · needs {spec.MinRamGb} GB of memory · {spec.License}";

    public static string StorageLine(long used, long free) =>
        $"{(used > 0 ? $"Models use {ModelFiles.FormatBytes(used)}" : "No models yet")} · {ModelFiles.FormatBytes(free)} free";

    public const int ChatMaxInput = LibraryChatAssistant.MaxInput;

    /// <summary>The chat only deletes after this dialog (LibraryChatAssistant.ConfirmPendingAsync).</summary>
    public static ConfirmText ConfirmText(PendingLibraryConfirm pending) => pending.Action switch
    {
        PendingLibraryAction.DeleteSong => new($"Delete “{pending.Label}”?",
            "The song and its file are removed from this computer.", "Delete song"),
        _ => new($"Delete playlist “{pending.Label}”?",
            "The playlist goes away; its songs stay in your library.", "Delete playlist"),
    };

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
}

/// <summary>An Adw.AlertDialog's words.</summary>
public sealed record ConfirmText(string Heading, string Body, string Button);

/// <summary>Why the AI can't answer, for a status page or banner, with a button to AI settings.</summary>
public sealed record AiProblem(string Title, string Description, string Button);

/// <summary>A catalog model's row: what to offer, the progress fraction, and a detail line.</summary>
public sealed record CatalogModelState(CatalogModelState.Kind State, double? Fraction, string? Detail)
{
    public enum Kind { NotInstalled, Downloading, Failed, Installed, InUse }
}
