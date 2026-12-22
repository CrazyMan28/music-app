using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// Ported from shared/src/commonTest/.../data/mistral/AiEndpointsTest.kt.
public sealed class AiEndpointsTests
{
    [Fact]
    public void Mistral_uses_its_api_with_the_bearer_key_and_the_saved_model()
    {
        var secrets = new FakeSecretStore();
        secrets.Set(AiSecretNames.MistralApiKey, "mk");
        var endpoint = AiEndpoints.Resolve(AiProvider.Mistral, new AppSettings { MistralModel = "mistral-large-latest" }, secrets)!;

        Assert.Equal("https://api.mistral.ai/v1/chat/completions", endpoint.Url("chat/completions"));
        Assert.Equal(new Dictionary<string, string> { ["Authorization"] = "Bearer mk" }, endpoint.Headers());
        Assert.Equal("mistral-large-latest", endpoint.Model);
    }

    [Fact]
    public void Mistral_falls_back_to_mistral_small_latest()
    {
        var secrets = new FakeSecretStore();
        secrets.Set(AiSecretNames.MistralApiKey, "mk");

        Assert.Equal("mistral-small-latest", AiEndpoints.Resolve(AiProvider.Mistral, new AppSettings(), secrets)!.Model);
        Assert.Equal("mistral-small-latest", AiEndpoints.Resolve(AiProvider.Mistral, new AppSettings { MistralModel = " " }, secrets)!.Model);
    }

    [Fact]
    public void OpenRouter_adds_the_attribution_headers()
    {
        var secrets = new FakeSecretStore();
        secrets.Set(AiSecretNames.OpenRouterApiKey, "ork");
        var endpoint = AiEndpoints.Resolve(AiProvider.OpenRouter, new AppSettings { OpenRouterModel = "meta-llama/llama-3.3-70b-instruct:free" }, secrets)!;

        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", endpoint.Url("chat/completions"));
        Assert.Equal(new Dictionary<string, string>
        {
            ["Authorization"] = "Bearer ork",
            ["HTTP-Referer"] = "https://github.com/CrazyMan28/music-app",
            ["X-Title"] = "MusicApp",
        }, endpoint.Headers());
        Assert.Equal("meta-llama/llama-3.3-70b-instruct:free", endpoint.Model);
    }

    [Fact]
    public void The_local_server_sends_no_key()
    {
        var endpoint = AiEndpoints.Resolve(AiProvider.LocalServer,
            new AppSettings { LocalServerUrl = "http://localhost:1234/v1/", LocalServerModel = "qwen2.5-7b-instruct" }, new FakeSecretStore())!;

        Assert.Equal("http://localhost:1234/v1/chat/completions", endpoint.Url("chat/completions"));
        Assert.Empty(endpoint.Headers());
        Assert.Null(endpoint.ApiKey);
        Assert.Equal("qwen2.5-7b-instruct", endpoint.Model);
    }

    [Fact]
    public void Unconfigured_providers_resolve_to_null()
    {
        var secrets = new FakeSecretStore();
        var settings = new AppSettings();
        Assert.Null(AiEndpoints.Resolve(AiProvider.Mistral, settings, secrets));
        Assert.Null(AiEndpoints.Resolve(AiProvider.OpenRouter, settings, secrets));
        Assert.Null(AiEndpoints.Resolve(AiProvider.LocalServer, settings, secrets)); // the default URL alone isn't enough without a model
        secrets.Set(AiSecretNames.OpenRouterApiKey, "ork");
        Assert.Null(AiEndpoints.Resolve(AiProvider.OpenRouter, settings, secrets)); // a key without a model can't send a request
        secrets.Set(AiSecretNames.MistralApiKey, "  ");
        Assert.Null(AiEndpoints.Resolve(AiProvider.Mistral, settings, secrets)); // a blank key counts as none
    }

    [Fact]
    public void Connection_test_endpoints_use_the_typed_value()
    {
        var local = AiEndpoints.ForConnectionTest(AiProvider.LocalServer, " localhost:11434 ");
        Assert.Equal("http://localhost:11434/v1/models", local.Url("models"));
        var openRouter = AiEndpoints.ForConnectionTest(AiProvider.OpenRouter, " ork ");
        Assert.Equal("Bearer ork", openRouter.Headers()["Authorization"]);
        Assert.Equal("MusicApp", openRouter.Headers()["X-Title"]);
    }

    [Theory]
    [InlineData("localhost:11434", "http://localhost:11434/v1")]
    [InlineData("http://127.0.0.1:1234/", "http://127.0.0.1:1234/v1")]
    [InlineData("http://gaming-pc:11434/v1", "http://gaming-pc:11434/v1")]
    [InlineData("https://example.com/api/v1/", "https://example.com/api/v1")]
    [InlineData("  ", AiEndpoints.OllamaUrl)]
    public void Base_urls_are_normalized(string typed, string expected) =>
        Assert.Equal(expected, AiEndpoints.NormalizeBaseUrl(typed));

    [Fact]
    public void The_local_server_kind_comes_from_the_port()
    {
        Assert.Equal(LocalServerKind.Ollama, AiEndpoints.LocalServerKindOf(AiEndpoints.OllamaUrl));
        Assert.Equal(LocalServerKind.LmStudio, AiEndpoints.LocalServerKindOf(AiEndpoints.LmStudioUrl));
        Assert.Equal(LocalServerKind.Other, AiEndpoints.LocalServerKindOf("http://localhost:8080/v1"));
        Assert.Equal("LM Studio", LocalServerKind.LmStudio.Label());
    }

    [Fact]
    public void ToString_never_shows_the_key()
    {
        var endpoint = AiEndpoints.ForConnectionTest(AiProvider.Mistral, "secret-key");
        Assert.DoesNotContain("secret-key", endpoint.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Provider_names_match_the_old_app()
    {
        Assert.Equal("Mistral AI", AiProvider.Mistral.Label());
        Assert.Equal("Local model (Ollama / LM Studio)", AiProvider.LocalServer.Label());
        Assert.Equal("Local model", AiProvider.LocalServer.ShortName());
        Assert.True(AiProvider.OpenRouter.NeedsApiKey());
        Assert.False(AiProvider.LocalServer.NeedsApiKey());
    }
}
