using System.Net;
using System.Text.Json.Nodes;
using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// Review fixes: CompleteAsync never throws for bad saved values, clearer messages, Magistral content chunks,
// and Mistral-safe tool-call ids.
public sealed class CloudAiRobustnessTests
{
    private readonly FakeSettingsStore _settings = new();
    private readonly FakeSecretStore _secrets = new();
    private readonly FakeJsonApi _api = new();
    private readonly CloudAiClient _client;

    public CloudAiRobustnessTests() => _client = new CloudAiClient(_settings, _secrets, _api);

    [Fact]
    public async Task A_saved_key_with_a_line_break_is_a_failure_that_never_shows_the_key()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk-secret\nvalue");
        var result = await _client.ResolveSongQueryAsync("x");
        Assert.False(result.IsSuccess);
        Assert.DoesNotContain("mk-secret", result.Error!, StringComparison.Ordinal);
        Assert.Equal("The saved Mistral API key isn't valid (it has spaces, commas or line breaks in it). Paste it again in Settings.", result.Error);
        Assert.Empty(_api.Requests);
    }

    [Theory]
    [InlineData("http://bad host:1234/v1")]
    [InlineData("ftp://localhost:1234/v1")]
    public async Task A_saved_local_server_address_the_app_cant_use_is_a_failure(string url)
    {
        _settings.Update(s => s with { AiProvider = AiProvider.LocalServer, LocalServerUrl = url, LocalServerModel = "m" });
        var result = await _client.ChatAsync([new ChatMessage("user", "hi")], null);
        Assert.Equal($"{url} isn't a web address the app can use. Fix the local server address in Settings (for example {AiEndpoints.OllamaUrl}).", result.Error);
    }

    [Fact]
    public async Task An_openrouter_model_without_tool_support_says_so()
    {
        _settings.Update(s => s with { AiProvider = AiProvider.OpenRouter, OpenRouterModel = "some/model:free" });
        _secrets.Set(AiSecretNames.OpenRouterApiKey, "ork");
        _api.Handler = _ => FakeJsonApi.Json("""{"error":{"message":"No endpoints found that support tool use. Try disabling \"tools\"."}}""", HttpStatusCode.NotFound);

        var result = await _client.ChatAsync([new ChatMessage("user", "hi")], LibraryChatTools.Definitions);

        Assert.Equal("The OpenRouter model \"some/model:free\" can't use tools, which library chat needs. Pick another model in Settings.", result.Error);
    }

    [Fact]
    public async Task The_apps_own_timeout_on_a_local_server_is_not_called_not_running()
    {
        var endpoint = new AiEndpoint(AiProvider.LocalServer, AiEndpoints.OllamaUrl, null, "m");
        Assert.Equal("The local AI server took too long to answer. A big model may still be loading - try again, or pick a smaller model.",
            AiProviderMessages.NetworkError(endpoint, new TaskCanceledException("The operation was canceled.")));
        Assert.Equal("Mistral took too long to answer. Try again.",
            AiProviderMessages.NetworkError(new AiEndpoint(AiProvider.Mistral, AiEndpoints.MistralBaseUrl, "k", "m"), new TaskCanceledException()));
    }

    [Fact]
    public void Messages_never_end_in_a_double_full_stop()
    {
        var mistral = new AiEndpoint(AiProvider.Mistral, AiEndpoints.MistralBaseUrl, "k", "m");
        Assert.Equal("Couldn't reach Mistral: Connection refused. Check your internet connection.",
            AiProviderMessages.NetworkError(mistral, new HttpRequestException("Connection refused.")));
        Assert.Equal("Mistral request failed (HTTP 400): Bad thing.", AiProviderMessages.HttpError(mistral, 400, "Bad thing."));
    }

    [Fact]
    public void Content_sent_as_chunks_is_joined_from_its_text_chunks()
    {
        var message = OpenAiCompatibleProvider.ParseCompletion("""
            {"choices":[{"message":{"role":"assistant","content":[
              {"type":"thinking","thinking":[{"type":"text","text":"hmm"}]},
              {"type":"text","text":"Hello "},{"type":"text","text":"there"}]}}]}
            """);
        Assert.Equal("Hello there", message!.Content);
    }

    [Fact]
    public async Task Tool_call_ids_from_other_providers_are_rewritten_consistently_for_mistral()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "mk");
        _api.Handler = _ => FakeJsonApi.Completion("ok");
        var history = new List<ChatMessage>
        {
            new("user", "hi"),
            new("assistant", null, [new ToolCall("call_0", "function", new ToolFunctionCall("list_library", "{}")), new ToolCall("abcDEF123", "function", new ToolFunctionCall("list_playlists", "{}"))]),
            new("tool", "{}", ToolCallId: "call_0", Name: "list_library"),
            new("tool", "{}", ToolCallId: "abcDEF123", Name: "list_playlists"),
        };

        Assert.True((await _client.ChatAsync(history, null)).IsSuccess);

        var messages = JsonNode.Parse(Assert.Single(_api.Requests).Body)!["messages"]!.AsArray();
        var callIds = messages[1]!["tool_calls"]!.AsArray().Select(c => (string)c!["id"]!).ToList();
        Assert.Matches("^[A-Za-z0-9]{9}$", callIds[0]);
        Assert.Equal("abcDEF123", callIds[1]); // already valid: unchanged
        Assert.Equal(callIds[0], (string)messages[2]!["tool_call_id"]!);
        Assert.Equal("abcDEF123", (string)messages[3]!["tool_call_id"]!);
    }

    [Fact]
    public async Task Other_providers_keep_their_tool_call_ids()
    {
        _settings.Update(s => s with { AiProvider = AiProvider.LocalServer, LocalServerModel = "m" });
        _api.Handler = _ => FakeJsonApi.Completion("ok");
        await _client.ChatAsync([new("assistant", null, [new ToolCall("call_0", "function", new ToolFunctionCall("x", "{}"))]), new("tool", "{}", ToolCallId: "call_0")], null);
        Assert.Contains("\"call_0\"", Assert.Single(_api.Requests).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ab\ncd")]
    [InlineData("ab,cd")]
    [InlineData("ab cd")]
    [InlineData("ab\u0001cd")]
    public void Saving_a_key_with_characters_a_key_cant_contain_is_refused(string key)
    {
        var ai = new AiAssistant(_settings, _secrets, _client, new FakeOnDeviceAi(), new FakeOnDeviceAi(), new FakeMusicSearch());
        var e = Assert.Throws<ArgumentException>(() => ai.SetApiKey(AiProvider.Mistral, key));
        Assert.DoesNotContain("ab", e.Message, StringComparison.Ordinal);
        Assert.Null(_secrets.Get(AiSecretNames.MistralApiKey));
        ai.SetApiKey(AiProvider.Mistral, "  good-key  ");
        Assert.Equal("good-key", _secrets.Get(AiSecretNames.MistralApiKey));
    }
}
