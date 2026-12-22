using System.Net;
using System.Text.Json.Nodes;
using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// Ported from shared/src/desktopTest/.../data/mistral/MistralClientImplTest.kt and MistralRequestEncodingTest.kt.
public sealed class CloudAiClientTests
{
    private const string SongAnswer = """{"title":"Blinding Lights","artist":"The Weeknd","alternates":[],"search_query":"Blinding Lights The Weeknd"}""";

    private readonly FakeSettingsStore _settings = new();
    private readonly FakeSecretStore _secrets = new();
    private readonly FakeJsonApi _api = new();
    private readonly CloudAiClient _client;

    public CloudAiClientTests() => _client = new CloudAiClient(_settings, _secrets, _api);

    private static JsonObject Body(FakeJsonApi.Request r) => JsonNode.Parse(r.Body)!.AsObject();

    [Fact]
    public async Task A_mistral_request_goes_to_mistral_with_its_key_and_model_and_exactly_this_json()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _settings.Update(s => s with { MistralModel = "mistral-medium-latest" });
        _api.Handler = _ => FakeJsonApi.Completion(SongAnswer);

        var result = await _client.ResolveSongQueryAsync("blinding lights");

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Blinding Lights", result.Value!.Title);
        var request = Assert.Single(_api.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.mistral.ai/v1/chat/completions", request.Url);
        Assert.Equal("Bearer mk", request.Headers["Authorization"]);
        Assert.False(request.Headers.ContainsKey("X-Title"));
        Assert.StartsWith("application/json", request.Headers["Content-Type"], StringComparison.Ordinal);
        var expected = new JsonObject
        {
            ["model"] = "mistral-medium-latest",
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = AiPrompts.SongQuery },
                new JsonObject { ["role"] = "user", ["content"] = "blinding lights" }),
            ["temperature"] = 0.3,
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
        };
        Assert.Equal(expected.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), request.Body);
        Assert.Contains("""\"title\": your best-guess""", request.Body, StringComparison.Ordinal); // quotes as \", not \u0022
    }

    [Fact]
    public async Task An_openrouter_request_carries_the_attribution_headers()
    {
        _settings.Update(s => s with { AiProvider = AiProvider.OpenRouter, OpenRouterModel = "meta-llama/llama-3.3-70b-instruct:free" });
        _secrets.Set(AiSecretNames.OpenRouterApiKey, "ork");
        _api.Handler = _ => FakeJsonApi.Completion(SongAnswer);

        Assert.True((await _client.ResolveSongQueryAsync("blinding lights")).IsSuccess);

        var request = Assert.Single(_api.Requests);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", request.Url);
        Assert.Equal("Bearer ork", request.Headers["Authorization"]);
        Assert.Equal("MusicApp", request.Headers["X-Title"]);
        Assert.Equal("https://github.com/CrazyMan28/music-app", request.Headers["HTTP-Referer"]);
        Assert.Equal("meta-llama/llama-3.3-70b-instruct:free", (string?)Body(request)["model"]);
    }

    [Fact]
    public async Task A_local_server_chat_has_no_key_and_sends_tools_with_auto_choice()
    {
        _settings.Update(s => s with { AiProvider = AiProvider.LocalServer, LocalServerUrl = "http://localhost:11434/v1", LocalServerModel = "llama3.2:latest" });
        _api.Handler = _ => FakeJsonApi.Completion("hi");
        var tool = new ChatTool("function", new ChatToolFunction("list_library", "List songs.", JsonNode.Parse("""{"type":"object","properties":{}}""")!.AsObject()));

        var result = await _client.ChatAsync([new ChatMessage("user", "hello")], [tool]);

        Assert.Equal("hi", result.Value!.Content);
        var request = Assert.Single(_api.Requests);
        Assert.Equal("http://localhost:11434/v1/chat/completions", request.Url);
        Assert.False(request.Headers.ContainsKey("Authorization"));
        Assert.Equal(
            """{"model":"llama3.2:latest","messages":[{"role":"user","content":"hello"}],"temperature":0.4,"tools":[{"type":"function","function":{"name":"list_library","description":"List songs.","parameters":{"type":"object","properties":{}}}}],"tool_choice":"auto"}""",
            request.Body);
    }

    [Fact]
    public async Task Tool_calls_and_tool_results_round_trip_in_the_openai_shape()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Json("""
            {"choices":[{"message":{"role":"assistant","content":"","tool_calls":[{"id":"c1","type":"function","function":{"name":"search_library","arguments":"{\"query\":\"abba\"}"}}]}}]}
            """);

        var reply = (await _client.ChatAsync([
            new ChatMessage("assistant", null, [new ToolCall("callA0001", "function", new ToolFunctionCall("list_playlists", "{}"))]),
            new ChatMessage("tool", "{\"ok\":true}", ToolCallId: "callA0001", Name: "list_playlists"),
        ], null)).Value!;

        var call = Assert.Single(reply.ToolCalls!);
        Assert.Equal(new ToolCall("c1", "function", new ToolFunctionCall("search_library", "{\"query\":\"abba\"}")), call);
        var body = _api.Requests.Single().Body;
        Assert.Contains("""{"role":"assistant","tool_calls":[{"id":"callA0001","type":"function","function":{"name":"list_playlists","arguments":"{}"}}]}""", body, StringComparison.Ordinal);
        Assert.Contains("""{"role":"tool","content":"{\"ok\":true}","tool_call_id":"callA0001","name":"list_playlists"}""", body, StringComparison.Ordinal);
        Assert.DoesNotContain("tool_choice", body, StringComparison.Ordinal);
        Assert.DoesNotContain("response_format", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unconfigured_provider_never_calls_the_network()
    {
        _settings.Update(s => s with { AiProvider = AiProvider.OpenRouter });

        var result = await _client.ResolveSongQueryAsync("anything");

        Assert.Equal(AiProviderMessages.NotConfigured(AiProvider.OpenRouter), result.Error);
        Assert.Empty(_api.Requests);
    }

    [Fact]
    public async Task A_server_that_rejects_json_mode_is_retried_without_it()
    {
        _settings.Update(s => s with { AiProvider = AiProvider.LocalServer, LocalServerUrl = AiEndpoints.LmStudioUrl, LocalServerModel = "qwen2.5-7b-instruct" });
        _api.Handler = r => r.Body.Contains("response_format", StringComparison.Ordinal)
            ? FakeJsonApi.Json("""{"error":"'response_format.type' must be 'json_schema' or 'text'"}""", HttpStatusCode.BadRequest)
            : FakeJsonApi.Completion(SongAnswer);

        Assert.True((await _client.ResolveSongQueryAsync("blinding lights")).IsSuccess);
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task A_rate_limit_keeps_the_search_directly_hint_for_name_that_song_only()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Json("{}", HttpStatusCode.TooManyRequests);
        var mistral = (await _client.ResolveSongQueryAsync("x")).Error!;
        Assert.Contains("rate-limiting", mistral, StringComparison.Ordinal);
        Assert.Contains("Just search directly instead", mistral, StringComparison.Ordinal);

        _settings.Update(s => s with { AiProvider = AiProvider.OpenRouter, OpenRouterModel = "google/gemma-3-27b-it:free" });
        _secrets.Set(AiSecretNames.OpenRouterApiKey, "ork");
        var openRouter = (await _client.ResolveSongQueryAsync("x")).Error!;
        Assert.Contains("free models have a daily cap", openRouter, StringComparison.Ordinal);
        Assert.Contains("Just search directly instead", openRouter, StringComparison.Ordinal);
        var recommend = (await _client.RecommendSongsAsync("x")).Error!;
        Assert.DoesNotContain("Just search directly instead", recommend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Discover_asks_for_more_variety_and_reads_the_songs()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Completion("""{"summary":"Gym","songs":[{"title":"Stronger","artist":"Kanye West","reason":"Pumps you up."}]}""");

        var result = await _client.RecommendSongsAsync("gym songs");

        Assert.Equal("Stronger", Assert.Single(result.Value!.Songs).Title);
        var body = Body(_api.Requests.Single());
        Assert.Equal(0.7, (double)body["temperature"]!);
        Assert.Equal(AiPrompts.Discovery, (string?)body["messages"]![0]!["content"]);
    }

    [Fact]
    public async Task Unreadable_or_empty_answers_get_the_old_apps_words()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Completion("I am not JSON");
        Assert.Equal(AiProviderMessages.Unreadable(AiProvider.Mistral), (await _client.ResolveSongQueryAsync("x")).Error);
        _api.Handler = _ => FakeJsonApi.Json("""{"choices":[]}""");
        Assert.Equal(AiProviderMessages.NoContent(AiProvider.Mistral), (await _client.RecommendSongsAsync("x")).Error);
        _api.Handler = _ => FakeJsonApi.Json("<html>");
        Assert.Equal(AiProviderMessages.NoContent(AiProvider.Mistral), (await _client.ChatAsync([new ChatMessage("user", "x")], null)).Error);
    }

    [Fact]
    public async Task Http_errors_map_to_the_provider_messages()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Json("{}", HttpStatusCode.PaymentRequired);
        Assert.Equal(AiProviderMessages.HttpError(new AiEndpoint(AiProvider.Mistral, AiEndpoints.MistralBaseUrl, "mk", "mistral-small-latest"), 402),
            (await _client.ChatAsync([new ChatMessage("user", "x")], null)).Error);
    }

    [Fact]
    public async Task Ollama_not_running_gets_a_friendly_message()
    {
        _api.Handler = _ => throw new HttpRequestException("Connection refused");
        var result = await _client.TestConnectionAsync(AiProvider.LocalServer, AiEndpoints.OllamaUrl);
        Assert.Equal("Ollama isn't running - start it, or install it from ollama.com/download.", result.Error);
    }

    [Fact]
    public async Task A_network_error_never_shows_the_key()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "sk-very-secret");
        _api.Handler = _ => throw new HttpRequestException("Name or service not known");
        var error = (await _client.ResolveSongQueryAsync("x")).Error!;
        Assert.StartsWith("Couldn't reach Mistral: Name or service not known", error, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-very-secret", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_throws_instead_of_reporting_an_error()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Gate = new TaskCompletionSource();
        using var cts = new CancellationTokenSource();
        var pending = _client.ResolveSongQueryAsync("x", cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task The_local_server_test_lists_models()
    {
        _api.Handler = _ => FakeJsonApi.Json("""{"object":"list","data":[{"id":"qwen2.5:3b"},{"id":"llama3.2:latest"}]}""");
        var result = await _client.TestConnectionAsync(AiProvider.LocalServer, "localhost:11434");
        Assert.Equal(["qwen2.5:3b", "llama3.2:latest"], result.Value!.Models);
        Assert.Equal("http://localhost:11434/v1/models", Assert.Single(_api.Requests).Url);
    }

    [Fact]
    public async Task A_local_server_without_models_says_how_to_pull_one()
    {
        _api.Handler = _ => FakeJsonApi.Json("""{"object":"list","data":[]}""");
        Assert.Contains("ollama pull llama3.2", (await _client.TestConnectionAsync(AiProvider.LocalServer, AiEndpoints.OllamaUrl)).Error, StringComparison.Ordinal);
        Assert.Contains("Download one in LM Studio", (await _client.TestConnectionAsync(AiProvider.LocalServer, AiEndpoints.LmStudioUrl)).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_openrouter_test_checks_the_key_then_lists_free_models_first()
    {
        _api.Handler = r => r.Path.EndsWith("/key", StringComparison.Ordinal)
            ? FakeJsonApi.Json("""{"data":{"label":"x"}}""")
            : FakeJsonApi.Json("""
                {"data":[{"id":"openai/gpt-4o","pricing":{"prompt":"0.0000025","completion":"0.00001"}},
                         {"id":"google/gemma-3-27b-it:free","pricing":{"prompt":"0","completion":"0"}}]}
                """);

        var info = (await _client.TestConnectionAsync(AiProvider.OpenRouter, " ork ")).Value!;

        Assert.Equal(["google/gemma-3-27b-it:free", "openai/gpt-4o"], info.Models);
        Assert.Equal(1, info.FreeModelCount);
        Assert.Equal(["/api/v1/key", "/api/v1/models"], _api.Requests.Select(r => r.Path));
        Assert.All(_api.Requests, r => Assert.Equal("Bearer ork", r.Headers["Authorization"]));
        Assert.All(_api.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task The_openrouter_test_reports_a_bad_key_without_fetching_models()
    {
        _api.Handler = _ => FakeJsonApi.Json("{}", HttpStatusCode.Unauthorized);
        Assert.StartsWith("OpenRouter rejected the API key", (await _client.TestConnectionAsync(AiProvider.OpenRouter, "bad")).Error, StringComparison.Ordinal);
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task The_mistral_test_lists_chat_models()
    {
        _api.Handler = _ => FakeJsonApi.Json("""{"data":[{"id":"mistral-small-latest"},{"id":"mistral-embed"}]}""");
        var info = (await _client.TestConnectionAsync(AiProvider.Mistral, "mk")).Value!;
        Assert.Equal(["mistral-small-latest"], info.Models);
        Assert.Equal("https://api.mistral.ai/v1/models", _api.Requests.Single().Url);
        Assert.Equal("Bearer mk", _api.Requests.Single().Headers["Authorization"]);
    }

    [Fact]
    public async Task Switching_provider_in_settings_takes_effect_on_the_next_request()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Completion(SongAnswer);
        await _client.ResolveSongQueryAsync("x");
        _settings.Update(s => s with { AiProvider = AiProvider.LocalServer, LocalServerModel = "m", LocalServerUrl = "localhost:1234" });
        await _client.ResolveSongQueryAsync("x");
        Assert.Equal(["https://api.mistral.ai/v1/chat/completions", "http://localhost:1234/v1/chat/completions"], _api.Requests.Select(r => r.Url));
    }

    [Fact]
    public async Task Detect_finds_ollama_first_then_lm_studio()
    {
        _api.Handler = r => r.Url.StartsWith(AiEndpoints.OllamaUrl, StringComparison.Ordinal)
            ? throw new HttpRequestException("refused")
            : FakeJsonApi.Json("""{"data":[{"id":"qwen2.5-7b-instruct"}]}""");

        var found = await _client.DetectLocalServerAsync();

        Assert.Equal(AiEndpoints.LmStudioUrl, found!.BaseUrl);
        Assert.Equal(LocalServerKind.LmStudio, found.Kind);
        Assert.Equal(["qwen2.5-7b-instruct"], found.Models);
        Assert.Equal([AiEndpoints.OllamaUrl + "/models", AiEndpoints.LmStudioUrl + "/models"], _api.Requests.Select(r => r.Url));
    }

    [Fact]
    public async Task Detect_finds_nothing_when_no_server_answers()
    {
        _api.Handler = _ => throw new HttpRequestException("refused");
        Assert.Null(await _client.DetectLocalServerAsync());
    }
}
