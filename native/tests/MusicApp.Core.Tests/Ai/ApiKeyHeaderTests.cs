using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

/// <summary>A saved key that can't go into an Authorization header is never echoed in what the user sees.</summary>
public sealed class ApiKeyHeaderTests
{
    private readonly FakeSettingsStore _settings = new();
    private readonly FakeSecretStore _secrets = new();
    private readonly FakeJsonApi _api = new();

    private static async Task<string> Text(Func<Task<string?>> call)
    {
        try
        {
            return await call() ?? "";
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            return e.Message;
        }
    }

    [Theory]
    [InlineData("sk-a,b")]
    [InlineData("sk-\"quoted\"")]
    [InlineData("sk-line\nbreak")]
    public async Task A_key_with_characters_a_header_cannot_carry_is_reported_without_the_key(string key)
    {
        _secrets.Set(AiSecretNames.MistralApiKey, key);
        _api.Handler = _ => FakeJsonApi.Completion("{}");
        using var client = new CloudAiClient(_settings, _secrets, _api);

        var answer = await Text(async () => (await client.ResolveSongQueryAsync("x")).Error);
        var test = await Text(async () => (await client.TestConnectionAsync(AiProvider.Mistral, key)).Error);

        foreach (var text in new[] { answer, test })
        {
            Assert.DoesNotContain(key, text);
            Assert.Contains("API key", text); // "isn't valid (it has spaces, commas…)" for a saved key, "can't have" when typed
        }
        Assert.Empty(_api.Requests);
    }

    [Fact]
    public void Real_looking_keys_are_usable_and_broken_ones_are_not()
    {
        Assert.True(ApiKeyCharacters.AreValid("sk-or-v1-0123456789abcdef"));
        Assert.True(ApiKeyCharacters.AreValid("Abc123_-.~+/="));
        Assert.False(ApiKeyCharacters.AreValid("sk-a,b"));
        Assert.False(ApiKeyCharacters.AreValid("two words"));
        Assert.False(ApiKeyCharacters.AreValid("ключ"));
        Assert.False(ApiKeyCharacters.AreValid(""));
    }
}
