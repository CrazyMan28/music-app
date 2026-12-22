using MusicApp.Core.Ai;

namespace MusicApp.Core.Tests.Ai;

// Ported from AiProviderMessagesTest.kt, plus the rest of AiProviderMessages.kt's table.
public sealed class AiProviderMessagesTests
{
    private static readonly AiEndpoint Mistral = new(AiProvider.Mistral, AiEndpoints.MistralBaseUrl, "key", "mistral-small-latest");
    private static readonly AiEndpoint OpenRouter = new(AiProvider.OpenRouter, AiEndpoints.OpenRouterBaseUrl, "key", "x/y:free");
    private static readonly AiEndpoint Ollama = new(AiProvider.LocalServer, AiEndpoints.OllamaUrl, null, "llama3.2");
    private static readonly AiEndpoint LmStudio = new(AiProvider.LocalServer, AiEndpoints.LmStudioUrl, null, "qwen");

    [Fact]
    public void Mistral_out_of_credit_says_to_add_credit_not_to_activate_a_free_plan()
    {
        var message = AiProviderMessages.HttpError(Mistral, 402);
        Assert.DoesNotContain("free plan", message, StringComparison.Ordinal);
        Assert.Contains("add credit", message.ToLowerInvariant(), StringComparison.Ordinal);
        Assert.Contains("console.mistral.ai", message, StringComparison.Ordinal);
        Assert.Contains("OpenRouter", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rejected_mistral_key_says_where_to_make_a_new_one() =>
        Assert.Equal("Mistral rejected the API key (HTTP 401). Check it in Settings, or make a new one at console.mistral.ai/api-keys.",
            AiProviderMessages.HttpError(Mistral, 401));

    [Fact]
    public void OpenRouter_errors_follow_the_old_app()
    {
        Assert.Equal("Your OpenRouter account is out of credits. Pick a model ending in \":free\" in Settings.", AiProviderMessages.HttpError(OpenRouter, 402));
        Assert.Equal("OpenRouter doesn't have the model \"x/y:free\" any more. Test your key in Settings and pick another one.", AiProviderMessages.HttpError(OpenRouter, 404));
        Assert.Contains("free models have a daily cap", AiProviderMessages.HttpError(OpenRouter, 429), StringComparison.Ordinal);
        Assert.Equal("OpenRouter request failed (HTTP 418): I'm a teapot.", AiProviderMessages.HttpError(OpenRouter, 418, "  I'm\n  a teapot "));
    }

    [Fact]
    public void Local_server_errors_name_the_server()
    {
        Assert.Equal("Ollama doesn't have \"llama3.2\". Run `ollama pull llama3.2` or pick another model in Settings.",
            AiProviderMessages.HttpError(Ollama, 404, "{\"error\":\"model not found\"}"));
        Assert.Equal("LM Studio doesn't have \"qwen\" loaded. Load it or pick another model in Settings.",
            AiProviderMessages.HttpError(LmStudio, 404, "Model is not loaded"));
        Assert.Equal("http://localhost:11434/v1 isn't an OpenAI-compatible address. For Ollama use http://localhost:11434/v1, for LM Studio http://localhost:1234/v1.",
            AiProviderMessages.HttpError(Ollama, 404));
        Assert.Equal("Local model is busy - wait a moment and try again.", AiProviderMessages.HttpError(Ollama, 429));
        Assert.Equal("Ollama couldn't answer (HTTP 500).", AiProviderMessages.HttpError(Ollama, 500));
    }

    [Fact]
    public void Network_errors_say_what_to_start()
    {
        Assert.Equal("Ollama isn't running - start it, or install it from ollama.com/download.", AiProviderMessages.NetworkError(Ollama, new HttpRequestException("refused")));
        Assert.StartsWith("LM Studio's server isn't running", AiProviderMessages.NetworkError(LmStudio, new HttpRequestException("refused")), StringComparison.Ordinal);
        Assert.Equal("Couldn't reach Mistral: no route. Check your internet connection.", AiProviderMessages.NetworkError(Mistral, new HttpRequestException("no route")));
    }

    [Fact]
    public void Setup_hints_offer_the_on_device_route_on_a_computer()
    {
        Assert.Equal("Set your Mistral API key in Settings first.", AiProviderMessages.NotConfigured(AiProvider.Mistral));
        Assert.Equal("Add your OpenRouter key in Settings (it has free models), or download a model to run AI offline on this computer.",
            AiProviderMessages.SetupHint(AiProvider.OpenRouter, offerOnDevice: true));
        Assert.Equal("Start Ollama or LM Studio on this computer and connect it in Settings.", AiProviderMessages.SetupHint(AiProvider.LocalServer, offerOnDevice: false));
        Assert.Equal("Mistral returned no answer. Try again.", AiProviderMessages.NoContent(AiProvider.Mistral));
        Assert.StartsWith("The local model gave an answer", AiProviderMessages.Unreadable(AiProvider.LocalServer), StringComparison.Ordinal);
    }
}
