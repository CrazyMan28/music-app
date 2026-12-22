using MusicApp.Core.Platform;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>What the old PC app had: its <c>secure_prefs.enc</c> entries and its Java preferences for the AI.</summary>
/// <param name="Engine">"CLOUD" or "ON_DEVICE".</param>
/// <param name="Provider">"MISTRAL", "OPENROUTER" or "LOCAL_SERVER".</param>
public sealed record LegacyAiValues(IReadOnlyDictionary<string, string> SecurePrefs, string? Engine, string? Provider, string? ActiveLocalModel);

public static class LegacySecurePrefs
{
    public static IReadOnlyDictionary<string, string>? Read(string secretsDirectory) => throw new NotImplementedException();
}

public static class JavaProperties
{
    public static IReadOnlyDictionary<string, string> Parse(string text) => throw new NotImplementedException();
}

public static class LegacyAiImport
{
    public static LegacyAiValues? ReadOldApp(AppPaths paths, OsKind os, string home) => throw new NotImplementedException();
    public static bool Apply(LegacyAiValues? values, ISettingsStore settings, ISecretStore secrets) => throw new NotImplementedException();
}
