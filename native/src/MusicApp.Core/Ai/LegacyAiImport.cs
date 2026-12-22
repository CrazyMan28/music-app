using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>What the old PC app had: its <c>secure_prefs.enc</c> entries and its Java preferences for the AI.</summary>
/// <param name="Engine">"CLOUD" or "ON_DEVICE".</param>
/// <param name="Provider">"MISTRAL", "OPENROUTER" or "LOCAL_SERVER".</param>
public sealed record LegacyAiValues(IReadOnlyDictionary<string, string> SecurePrefs, string? Engine, string? Provider, string? ActiveLocalModel);

/// <summary>
/// Reads the old PC app's encrypted settings file (DesktopSecurePrefs.kt): <c>secure_prefs.enc</c> is a 12-byte IV
/// followed by AES-GCM ciphertext and its 128-bit tag, keyed with the SHA-256 of the raw bytes in
/// <c>secure_prefs.key</c> beside it; the plain text is a Java properties file. Never writes.
/// </summary>
public static class LegacySecurePrefs
{
    private const int IvLength = 12;
    private const int TagLength = 16;

    /// <summary>The entries, or null when there is no file or it can't be decrypted.</summary>
    public static IReadOnlyDictionary<string, string>? Read(string secretsDirectory)
    {
        var file = Path.Combine(secretsDirectory, "secure_prefs.enc");
        var keyFile = Path.Combine(secretsDirectory, "secure_prefs.key");
        try
        {
            if (!File.Exists(file) || !File.Exists(keyFile)) return null;
            var data = File.ReadAllBytes(file);
            if (data.Length < IvLength + TagLength) return null;
            var key = SHA256.HashData(File.ReadAllBytes(keyFile));
            var iv = data.AsSpan(0, IvLength);
            var cipher = data.AsSpan(IvLength, data.Length - IvLength - TagLength);
            var tag = data.AsSpan(data.Length - TagLength);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(key, TagLength)) aes.Decrypt(iv, cipher, tag, plain);
            // Properties.store writes ISO-8859-1 with \\u escapes for anything else.
            return JavaProperties.Parse(Encoding.Latin1.GetString(plain));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }
}

/// <summary>java.util.Properties.load: comments, separators, escapes and line continuations.</summary>
public static class JavaProperties
{
    public static IReadOnlyDictionary<string, string> Parse(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in LogicalLines(text))
        {
            var i = 0;
            var key = ReadToken(line, ref i, isKey: true);
            while (i < line.Length && line[i] is ' ' or '\t' or '\f') i++;
            if (i < line.Length && line[i] is '=' or ':') i++;
            while (i < line.Length && line[i] is ' ' or '\t' or '\f') i++;
            result[key] = ReadToken(line, ref i, isKey: false);
        }
        return result;
    }

    /// <summary>Lines with continuations joined (leading whitespace of a continued line dropped), comments and blanks skipped.</summary>
    private static IEnumerable<string> LogicalLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var current = new StringBuilder();
        var continuing = false;
        foreach (var raw in lines)
        {
            var line = raw.TrimStart(' ', '\t', '\f');
            if (!continuing && (line.Length == 0 || line[0] is '#' or '!')) continue;
            var trailing = 0;
            for (var j = line.Length - 1; j >= 0 && line[j] == '\\'; j--) trailing++;
            if (trailing % 2 == 1)
            {
                current.Append(line, 0, line.Length - 1);
                continuing = true;
                continue;
            }
            current.Append(line);
            continuing = false;
            yield return current.ToString();
            current.Clear();
        }
        if (current.Length > 0) yield return current.ToString();
    }

    private static string ReadToken(string line, ref int i, bool isKey)
    {
        var sb = new StringBuilder();
        while (i < line.Length)
        {
            var c = line[i];
            if (isKey && c is '=' or ':' or ' ' or '\t' or '\f') break;
            i++;
            if (c != '\\' || i >= line.Length)
            {
                sb.Append(c);
                continue;
            }
            var escaped = line[i++];
            switch (escaped)
            {
                case 't': sb.Append('\t'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 'f': sb.Append('\f'); break;
                case 'u' when i + 4 <= line.Length && int.TryParse(line.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code):
                    sb.Append((char)code);
                    i += 4;
                    break;
                default: sb.Append(escaped); break;
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// Brings the old PC app's AI setup over once: Mistral and OpenRouter keys into <see cref="ISecretStore"/>, models,
/// local server, engine, provider and on-device pick into <see cref="AppSettings"/>. Never overwrites a value that is
/// already set here, and marks <see cref="AppSettings.LegacyAiImported"/> so it doesn't run again.
/// </summary>
public static class LegacyAiImport
{
    public const string EngineKey = "ai_engine";
    public const string ProviderKey = "ai_provider";
    public const string ActiveLocalModelKey = "active_local_model";

    /// <summary>The old app's values, or null when it left nothing behind.</summary>
    public static LegacyAiValues? ReadOldApp(AppPaths paths, OsKind os, string home)
    {
        var secure = LegacySecurePrefs.Read(paths.SecretsDirectory);
        var engine = LegacyJavaPreferences.ReadString(os, home, EngineKey);
        var provider = LegacyJavaPreferences.ReadString(os, home, ProviderKey);
        var model = LegacyJavaPreferences.ReadString(os, home, ActiveLocalModelKey);
        if (secure is null && engine is null && provider is null && model is null) return null;
        return new LegacyAiValues(secure ?? new Dictionary<string, string>(), engine, provider, model);
    }

    /// <summary>Applies <paramref name="values"/> unless done before; true when this run did the import.</summary>
    public static bool Apply(LegacyAiValues? values, ISettingsStore settings, ISecretStore secrets)
    {
        if (settings.Current.LegacyAiImported) return false;
        if (values is not null)
        {
            ImportSecret(values, "mistral_api_key", AiSecretNames.MistralApiKey, secrets);
            ImportSecret(values, "openrouter_api_key", AiSecretNames.OpenRouterApiKey, secrets);
        }
        settings.Update(s =>
        {
            if (values is null) return s with { LegacyAiImported = true };
            var prefs = values.SecurePrefs;
            return s with
            {
                MistralModel = s.MistralModel == AiEndpoints.DefaultMistralModel ? Value(prefs, "mistral_model") ?? s.MistralModel : s.MistralModel,
                OpenRouterModel = s.OpenRouterModel ?? Value(prefs, "openrouter_model"),
                LocalServerUrl = s.LocalServerUrl == AiEndpoints.OllamaUrl ? Value(prefs, "local_server_url") ?? s.LocalServerUrl : s.LocalServerUrl,
                LocalServerModel = s.LocalServerModel ?? Value(prefs, "local_server_model"),
                AiEngine = s.AiEngine == AiEngine.Cloud && ParseEngine(values.Engine) is { } engine ? engine : s.AiEngine,
                AiProvider = s.AiProvider == AiProvider.Mistral && ParseProvider(values.Provider) is { } provider ? provider : s.AiProvider,
                ActiveLocalModel = s.ActiveLocalModel ?? Blank(values.ActiveLocalModel),
                LegacyAiImported = true,
            };
        });
        return true;
    }

    private static void ImportSecret(LegacyAiValues values, string legacyKey, string name, ISecretStore secrets)
    {
        if (Value(values.SecurePrefs, legacyKey) is { } value && string.IsNullOrWhiteSpace(secrets.Get(name))) secrets.Set(name, value);
    }

    private static string? Value(IReadOnlyDictionary<string, string> prefs, string key) => Blank(prefs.GetValueOrDefault(key));

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AiEngine? ParseEngine(string? value) => value switch
    {
        "CLOUD" => AiEngine.Cloud,
        "ON_DEVICE" => AiEngine.OnDevice,
        _ => null,
    };

    private static AiProvider? ParseProvider(string? value) => value switch
    {
        "MISTRAL" => AiProvider.Mistral,
        "OPENROUTER" => AiProvider.OpenRouter,
        "LOCAL_SERVER" => AiProvider.LocalServer,
        _ => null,
    };
}
