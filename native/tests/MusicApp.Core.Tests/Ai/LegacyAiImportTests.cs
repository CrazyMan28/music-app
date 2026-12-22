using System.Security.Cryptography;
using System.Text;
using MusicApp.Core.Ai;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// The old PC app's AI settings: keys in secrets/secure_prefs.enc (DesktopSecurePrefs.kt), the engine,
// provider and model pick in Java preferences (DesktopKeyValueStore / AppPreferences.kt).
public sealed class LegacyAiImportTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly FakeSettingsStore _settings = new();
    private readonly FakeSecretStore _secrets = new();

    public void Dispose() => _dir.Dispose();

    private string SecretsDir => Path.Combine(_dir.Path, "secrets");

    /// <summary>Writes secure_prefs.enc exactly as the old app did: 12-byte IV, then AES-GCM ciphertext and 128-bit tag.</summary>
    private void WriteOldSecurePrefs(string properties)
    {
        Directory.CreateDirectory(SecretsDir);
        var seed = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(Path.Combine(SecretsDir, "secure_prefs.key"), seed);
        var plain = Encoding.UTF8.GetBytes(properties);
        var iv = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(SHA256.HashData(seed), 16)) aes.Encrypt(iv, plain, cipher, tag);
        File.WriteAllBytes(Path.Combine(SecretsDir, "secure_prefs.enc"), [.. iv, .. cipher, .. tag]);
    }

    // What java.util.Properties.store wrote: a date comment, escaped ':' '=' and non-ASCII.
    private const string OldProperties = """
        #Fri Mar 06 10:15:00 CET 2026
        mistral_api_key=mk-123
        mistral_model=mistral-large-latest
        openrouter_api_key=sk-or-456
        openrouter_model=meta/some-model\:free
        local_server_url=http\://localhost\:1234/v1
        local_server_model=qwen \u00E9
        youtube_api_key=yt-789
        sync_connection={"host"\:"x"}
        """;

    [Fact]
    public void The_old_encrypted_prefs_file_is_read_with_its_key_file()
    {
        WriteOldSecurePrefs(OldProperties);

        var values = LegacySecurePrefs.Read(SecretsDir)!;

        Assert.Equal("mk-123", values["mistral_api_key"]);
        Assert.Equal("meta/some-model:free", values["openrouter_model"]);
        Assert.Equal("http://localhost:1234/v1", values["local_server_url"]);
        Assert.Equal("qwen é", values["local_server_model"]);
        Assert.Equal("""{"host":"x"}""", values["sync_connection"]);
    }

    [Fact]
    public void A_missing_or_unreadable_file_reads_as_nothing()
    {
        Assert.Null(LegacySecurePrefs.Read(SecretsDir));
        WriteOldSecurePrefs("mistral_api_key=x");
        File.WriteAllBytes(Path.Combine(SecretsDir, "secure_prefs.key"), new byte[32]); // the wrong key
        Assert.Null(LegacySecurePrefs.Read(SecretsDir));
        File.WriteAllBytes(Path.Combine(SecretsDir, "secure_prefs.enc"), new byte[5]);
        Assert.Null(LegacySecurePrefs.Read(SecretsDir));
    }

    [Theory]
    [InlineData("a=b", "a", "b")]
    [InlineData("a : b", "a", "b")]
    [InlineData("a b", "a", "b")]
    [InlineData("a\\=b=c\\\\d", "a=b", "c\\d")]
    [InlineData("a=line\\\n    two", "a", "linetwo")]
    [InlineData("! comment\na=\\tx\\n", "a", "\tx\n")]
    public void Java_properties_are_parsed_like_java(string text, string key, string value) =>
        Assert.Equal(value, JavaProperties.Parse(text)[key]);

    [Fact]
    public void Keys_go_to_the_secret_store_and_choices_to_the_settings()
    {
        var values = new LegacyAiValues(new Dictionary<string, string>
        {
            ["mistral_api_key"] = "mk-123",
            ["mistral_model"] = "mistral-large-latest",
            ["openrouter_api_key"] = "sk-or-456",
            ["openrouter_model"] = "meta/some-model:free",
            ["local_server_url"] = "http://localhost:1234/v1",
            ["local_server_model"] = "qwen",
        }, Engine: "ON_DEVICE", Provider: "OPENROUTER", ActiveLocalModel: "qwen2.5-1.5b-gguf");

        Assert.True(LegacyAiImport.Apply(values, _settings, _secrets));

        Assert.Equal("mk-123", _secrets.Get(AiSecretNames.MistralApiKey));
        Assert.Equal("sk-or-456", _secrets.Get(AiSecretNames.OpenRouterApiKey));
        var s = _settings.Current;
        Assert.Equal(("mistral-large-latest", "meta/some-model:free", "http://localhost:1234/v1", "qwen"),
            (s.MistralModel, s.OpenRouterModel, s.LocalServerUrl, s.LocalServerModel));
        Assert.Equal((AiEngine.OnDevice, AiProvider.OpenRouter, "qwen2.5-1.5b-gguf"), (s.AiEngine, s.AiProvider, s.ActiveLocalModel));
        Assert.True(s.LegacyAiImported);
        Assert.DoesNotContain("mk-123", System.Text.Json.JsonSerializer.Serialize(s), StringComparison.Ordinal);
    }

    [Fact]
    public void The_import_runs_once_and_never_overwrites_what_is_already_set()
    {
        _secrets.Set(AiSecretNames.MistralApiKey, "new-key");
        _settings.Update(s => s with { OpenRouterModel = "chosen-here", ActiveLocalModel = "phi-4-mini-gguf" });
        var values = new LegacyAiValues(new Dictionary<string, string>
        {
            ["mistral_api_key"] = "old-key",
            ["openrouter_model"] = "old-model",
            ["local_server_url"] = " ",
        }, Engine: "garbage", Provider: null, ActiveLocalModel: "qwen2.5-0.5b-gguf");

        Assert.True(LegacyAiImport.Apply(values, _settings, _secrets));
        Assert.Equal("new-key", _secrets.Get(AiSecretNames.MistralApiKey));
        Assert.Equal(("chosen-here", "phi-4-mini-gguf"), (_settings.Current.OpenRouterModel, _settings.Current.ActiveLocalModel));
        Assert.Equal(AiEndpoints.OllamaUrl, _settings.Current.LocalServerUrl);
        Assert.Equal((AiEngine.Cloud, AiProvider.Mistral), (_settings.Current.AiEngine, _settings.Current.AiProvider));

        _secrets.Set(AiSecretNames.MistralApiKey, null);
        Assert.False(LegacyAiImport.Apply(values, _settings, _secrets));
        Assert.Null(_secrets.Get(AiSecretNames.MistralApiKey));
    }

    [Fact]
    public void Nothing_to_import_still_marks_it_done()
    {
        Assert.True(LegacyAiImport.Apply(null, _settings, _secrets));
        Assert.True(_settings.Current.LegacyAiImported);
        Assert.Equal(new AppSettings() with { LegacyAiImported = true }, _settings.Current);
    }

    [Fact]
    public void Reading_the_old_app_combines_the_secrets_file_and_the_java_preferences()
    {
        WriteOldSecurePrefs("mistral_api_key=mk-123\n");
        var home = Path.Combine(_dir.Path, "home");
        var prefs = Path.Combine(home, ".java", ".userPrefs", "com", "crazyman28", "musicapp");
        Directory.CreateDirectory(prefs);
        File.WriteAllText(Path.Combine(prefs, "prefs.xml"), """
            <?xml version="1.0" encoding="UTF-8" standalone="no"?>
            <!DOCTYPE map SYSTEM "http://java.sun.com/dtd/preferences.dtd">
            <map MAP_XML_VERSION="1.0">
              <entry key="ai_engine" value="ON_DEVICE"/>
              <entry key="ai_provider" value="LOCAL_SERVER"/>
              <entry key="active_local_model" value="qwen2.5-0.5b-gguf"/>
            </map>
            """);

        var values = LegacyAiImport.ReadOldApp(new AppPaths(_dir.Path), OsKind.Linux, home)!;

        Assert.Equal("mk-123", values.SecurePrefs["mistral_api_key"]);
        Assert.Equal(("ON_DEVICE", "LOCAL_SERVER", "qwen2.5-0.5b-gguf"), (values.Engine, values.Provider, values.ActiveLocalModel));
        Assert.Null(LegacyAiImport.ReadOldApp(new AppPaths(Path.Combine(_dir.Path, "none")), OsKind.Linux, Path.Combine(_dir.Path, "nohome")));
    }

    [Theory]
    [InlineData("/O/N_/D/E/V/I/C/E", "ON_DEVICE")]
    [InlineData("qwen2.5-0.5b-gguf", "qwen2.5-0.5b-gguf")]
    [InlineData("a\\b//c", "a/b\\c")]
    [InlineData("/u00e9", "é")]
    public void Windows_java_preference_values_are_unescaped(string stored, string value) =>
        Assert.Equal(value, LegacyJavaPreferences.DecodeWindowsValue(stored));
}
