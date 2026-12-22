using MusicApp.Core.Ai;
using MusicApp.Presentation.Ai;

namespace MusicApp.Presentation.Tests.Ai;

public class AiStatusTests
{
    [Fact]
    public void Ready_has_no_problem_and_names_what_answers()
    {
        var cloud = AiStatus.Describe(AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.OpenRouter));
        Assert.False(cloud.HasProblem);
        Assert.Equal("Answers come from OpenRouter.", cloud.Text);

        var local = AiStatus.Describe(AiReadiness.Ready(AiEngine.OnDevice, "Qwen 2.5 1.5B"));
        Assert.Equal("Answers come from Qwen 2.5 1.5B on this PC.", local.Text);
    }

    [Fact]
    public void Missing_setup_says_what_to_do_in_settings()
    {
        Assert.Equal("Add your Mistral API key in Settings > AI to use this.", AiStatus.Describe(AiReadiness.MissingKey(AiProvider.Mistral)).Text);
        Assert.Equal("Add your OpenRouter API key and pick a model in Settings > AI to use this.", AiStatus.Describe(AiReadiness.MissingKey(AiProvider.OpenRouter)).Text);
        Assert.Equal("Pick a model on your local server (Ollama or LM Studio) in Settings > AI to use this.", AiStatus.Describe(AiReadiness.MissingKey(AiProvider.LocalServer)).Text);
        var model = AiStatus.Describe(AiReadiness.MissingModel);
        Assert.True(model.HasProblem);
        Assert.Equal("Download or import a model in Settings > AI to run the AI on this PC.", model.Text);
    }
}
