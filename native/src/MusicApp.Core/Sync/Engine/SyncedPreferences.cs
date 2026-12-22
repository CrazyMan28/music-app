namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// The preferences that sync (SyncedPreferences in RecordMapper.kt): an allowlist, so API keys and
/// anything device specific are never read or written here. Values use the Kotlin app's encoding.
/// </summary>
public interface ISyncedPreferences
{
    /// <summary>Raised when the user changes a synced preference here (not when <see cref="Apply"/> runs).</summary>
    event EventHandler? Changed;

    /// <summary>The current values; a preference without a value (no accent chosen) is absent.</summary>
    IReadOnlyDictionary<string, string> Read();

    /// <summary>Applies a value from another device. Unknown keys and bad values are ignored.</summary>
    void Apply(string key, string value);
}

public static class SyncedPreferenceKeys
{
    public const string Accent = "accent";
    public const string LibrarySort = "library_sort";
    public const string ArtworkBackdrop = "artwork_backdrop";
    public const string RecentSearches = "recent_searches";
    public const string RecentPrompts = "recent_prompts";
    public const string ThemeMode = "theme_mode";
    public const string DiscordPresence = "discord_presence";

    /// <summary>The separator of the recent-searches and recent-prompts lists.</summary>
    public const string ListSeparator = "\u001F";

    public static readonly IReadOnlyList<string> All = [Accent, LibrarySort, ArtworkBackdrop, RecentSearches, RecentPrompts, ThemeMode, DiscordPresence];

    /// <summary>What a preference holds on a fresh install: not a choice, so it must not compete with one.</summary>
    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        [LibrarySort] = "RECENT",
        [ArtworkBackdrop] = "true",
        [RecentSearches] = "",
        [RecentPrompts] = "",
        [ThemeMode] = "SYSTEM",
        [DiscordPresence] = "false",
    };

    public static bool IsDefault(string key, string value) => Defaults.TryGetValue(key, out var d) && d == value;
}
