using MusicApp.Core.Ai;

namespace MusicApp.Presentation.Ai;

/// <summary>What an AI screen says about whether the AI can answer, and what to set up when it can't.</summary>
public sealed record AiStatusText(bool HasProblem, string Text);

public static class AiStatus
{
    public static AiStatusText Describe(AiReadiness readiness) => readiness.Kind switch
    {
        AiReadinessKind.Ready when readiness.Engine == AiEngine.OnDevice =>
            new(false, $"Answers come from {readiness.ModelName ?? "your model"} on this PC."),
        AiReadinessKind.Ready => new(false, $"Answers come from {(readiness.Provider ?? AiProvider.Mistral).ShortName()}."),
        AiReadinessKind.MissingModel => new(true, "Download or import a model in Settings > AI to run the AI on this PC."),
        _ => new(true, readiness.Provider switch
        {
            AiProvider.OpenRouter => "Add your OpenRouter API key and pick a model in Settings > AI to use this.",
            AiProvider.LocalServer => "Pick a model on your local server (Ollama or LM Studio) in Settings > AI to use this.",
            _ => "Add your Mistral API key in Settings > AI to use this.",
        }),
    };
}
