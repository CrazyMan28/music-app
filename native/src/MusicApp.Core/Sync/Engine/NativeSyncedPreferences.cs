using System.Text.Json;
using System.Text.Json.Nodes;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// The synced preferences of this app. The theme and the Discord wish are the app's own settings;
/// what this app has no screen for yet (accent, library sort, artwork backdrop, recent searches and
/// prompts) is kept in a small JSON file so it travels between the user's other devices unchanged,
/// instead of being reset by the PC. The first time, the old PC app's values are taken over, so they
/// do not look like fresh edits and replace what the phone has.
/// </summary>
public sealed class NativeSyncedPreferences : ISyncedPreferences, IDisposable
{
    private const int MaxRecents = 8;
    private static readonly string[] Kept = [SyncedPreferenceKeys.Accent, SyncedPreferenceKeys.LibrarySort, SyncedPreferenceKeys.ArtworkBackdrop, SyncedPreferenceKeys.RecentSearches, SyncedPreferenceKeys.RecentPrompts];
    private static readonly string[] Sorts = ["RECENT", "TITLE", "ARTIST"];
    private static readonly string[] Themes = ["SYSTEM", "LIGHT", "DARK", "PURPLE"];

    private readonly ISettingsStore _settings;
    private readonly string _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private (ThemeChoice Theme, bool Discord) _seen;
    private int _applying;
    private bool _disposed;

    /// <param name="legacy">Reads a value the old PC app stored (Java preferences), or null.</param>
    public NativeSyncedPreferences(ISettingsStore settings, string file, Func<string, string?> legacy)
    {
        _settings = settings;
        _file = file;
        var seeded = Load();
        if (!seeded)
        {
            Seed(legacy);
            Save();
        }
        _seen = Seen(_settings.Current);
        _settings.Changed += OnSettingsChanged;
    }

    public event EventHandler? Changed;

    public IReadOnlyDictionary<string, string> Read()
    {
        var current = _settings.Current;
        lock (_gate)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (_values.TryGetValue(SyncedPreferenceKeys.Accent, out var accent)) result[SyncedPreferenceKeys.Accent] = accent;
            result[SyncedPreferenceKeys.LibrarySort] = _values.GetValueOrDefault(SyncedPreferenceKeys.LibrarySort, "RECENT");
            result[SyncedPreferenceKeys.ArtworkBackdrop] = _values.GetValueOrDefault(SyncedPreferenceKeys.ArtworkBackdrop, "true");
            result[SyncedPreferenceKeys.RecentSearches] = _values.GetValueOrDefault(SyncedPreferenceKeys.RecentSearches, "");
            result[SyncedPreferenceKeys.RecentPrompts] = _values.GetValueOrDefault(SyncedPreferenceKeys.RecentPrompts, "");
            // A theme this app shows differently (Purple shows as Dark) is passed on as it came, while it still applies.
            result[SyncedPreferenceKeys.ThemeMode] = _values.TryGetValue(SyncedPreferenceKeys.ThemeMode, out var raw) && ToChoice(raw) == current.Theme ? raw : FromChoice(current.Theme);
            result[SyncedPreferenceKeys.DiscordPresence] = current.ShareOnDiscord ? "true" : "false";
            return result;
        }
    }

    public void Apply(string key, string value)
    {
        switch (key)
        {
            case SyncedPreferenceKeys.ThemeMode:
                if (!Themes.Contains(value)) return;
                lock (_gate) _values[key] = value;
                UpdateSettings(s => s with { Theme = ToChoice(value) });
                break;
            case SyncedPreferenceKeys.DiscordPresence:
                if (StrictBool(value) is not { } share) return;
                UpdateSettings(s => s with { ShareOnDiscord = share });
                return;
            default:
                if (Normalize(key, value) is not { } normalized) return;
                lock (_gate) _values[key] = normalized;
                break;
        }
        Save();
    }

    /// <summary>The settings store saves the theme and Discord; a change made by Apply is not announced as the user's.</summary>
    private void UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        Interlocked.Increment(ref _applying);
        try
        {
            _settings.Update(change);
            lock (_gate) _seen = Seen(_settings.Current);
        }
        finally
        {
            Interlocked.Decrement(ref _applying);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings now)
    {
        bool changed;
        var forgetRawTheme = false;
        var byUser = Volatile.Read(ref _applying) == 0;
        lock (_gate)
        {
            if (_disposed) return;
            var seen = Seen(now);
            changed = seen != _seen;
            // The user picked a theme here: a value another device sent (Purple shown as Dark) no longer describes it.
            if (byUser && seen.Theme != _seen.Theme) forgetRawTheme = _values.Remove(SyncedPreferenceKeys.ThemeMode);
            _seen = seen;
        }
        if (forgetRawTheme) Save();
        if (changed && byUser) Changed?.Invoke(this, EventArgs.Empty);
    }

    private static (ThemeChoice Theme, bool Discord) Seen(AppSettings s) => (s.Theme, s.ShareOnDiscord);

    // ---- values ---------------------------------------------------------------------------------------------

    private static string? Normalize(string key, string value) => key switch
    {
        SyncedPreferenceKeys.Accent => string.IsNullOrWhiteSpace(value) ? null : value,
        SyncedPreferenceKeys.LibrarySort => Sorts.Contains(value) ? value : null,
        SyncedPreferenceKeys.ArtworkBackdrop => StrictBool(value) is { } b ? (b ? "true" : "false") : null,
        SyncedPreferenceKeys.RecentSearches or SyncedPreferenceKeys.RecentPrompts => NormalizeList(value),
        _ => null,
    };

    private static string NormalizeList(string value) =>
        string.Join(SyncedPreferenceKeys.ListSeparator, value.Split(SyncedPreferenceKeys.ListSeparator).Where(v => !string.IsNullOrWhiteSpace(v)).Take(MaxRecents));

    /// <summary>Kotlin's toBooleanStrictOrNull: only "true" and "false".</summary>
    private static bool? StrictBool(string value) => value switch { "true" => true, "false" => false, _ => null };

    private static ThemeChoice ToChoice(string theme) => theme switch
    {
        "LIGHT" => ThemeChoice.Light,
        "DARK" or "PURPLE" => ThemeChoice.Dark,
        _ => ThemeChoice.System,
    };

    private static string FromChoice(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Light => "LIGHT",
        ThemeChoice.Dark => "DARK",
        _ => "SYSTEM",
    };

    /// <summary>Takes over what the old app stored, reading it the way the old app did. A choice already made here stands.</summary>
    private void Seed(Func<string, string?> legacy)
    {
        if (legacy(SyncedPreferenceKeys.Accent) is { } accent && Normalize(SyncedPreferenceKeys.Accent, accent) is { } a) _values[SyncedPreferenceKeys.Accent] = a;
        if (legacy(SyncedPreferenceKeys.LibrarySort) is { } sort && Sorts.Contains(sort)) _values[SyncedPreferenceKeys.LibrarySort] = sort;
        // java.util.prefs getBoolean: "true"/"false" in any case.
        if (legacy(SyncedPreferenceKeys.ArtworkBackdrop) is { } backdrop && bool.TryParse(backdrop, out var b)) _values[SyncedPreferenceKeys.ArtworkBackdrop] = b ? "true" : "false";
        if (legacy(SyncedPreferenceKeys.RecentSearches) is { } searches) _values[SyncedPreferenceKeys.RecentSearches] = NormalizeList(searches);
        if (legacy(SyncedPreferenceKeys.RecentPrompts) is { } prompts) _values[SyncedPreferenceKeys.RecentPrompts] = NormalizeList(prompts);

        var current = _settings.Current;
        var defaults = new AppSettings();
        if (legacy(SyncedPreferenceKeys.ThemeMode) is { } theme && Themes.Contains(theme) && current.Theme == defaults.Theme)
        {
            _values[SyncedPreferenceKeys.ThemeMode] = theme;
            if (ToChoice(theme) != current.Theme) _settings.Update(s => s with { Theme = ToChoice(theme) });
        }
        if (legacy(SyncedPreferenceKeys.DiscordPresence) is { } discord && bool.TryParse(discord, out var share) && current.ShareOnDiscord == defaults.ShareOnDiscord && share != current.ShareOnDiscord)
            _settings.Update(s => s with { ShareOnDiscord = share });
    }

    // ---- the file -------------------------------------------------------------------------------------------

    private bool Load()
    {
        try
        {
            if (!File.Exists(_file)) return false;
            if (JsonNode.Parse(File.ReadAllText(_file)) is not JsonObject root) return false;
            if (root["values"] is JsonObject values)
            {
                foreach (var (key, node) in values)
                {
                    if (node is JsonValue v && v.TryGetValue<string>(out var s) && (Kept.Contains(key) || key == SyncedPreferenceKeys.ThemeMode)) _values[key] = s;
                }
            }
            return root["seeded"] is JsonValue seeded && seeded.TryGetValue<bool>(out var done) && done;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private void Save()
    {
        JsonObject root;
        lock (_gate)
        {
            var values = new JsonObject();
            foreach (var (k, v) in _values.OrderBy(p => p.Key, StringComparer.Ordinal)) values[k] = v;
            root = new JsonObject { ["seeded"] = true, ["values"] = values };
        }
        try
        {
            if (Path.GetDirectoryName(_file) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, root.ToJsonString());
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Kept in memory; written again with the next change.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _settings.Changed -= OnSettingsChanged;
    }
}
