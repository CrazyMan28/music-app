using MusicApp.Core.Settings;
using MusicApp.Core.Sync.Engine;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync.Engine;

/// <summary>What the old PC app left behind is picked up: its sync credentials and its synced preferences.</summary>
public sealed class LegacyAndPreferencesTests : IDisposable
{
    private readonly TempDir _temp = new();
    public void Dispose() => _temp.Dispose();

    private sealed class MemorySecrets : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Get(string name) => Values.GetValueOrDefault(name);

        public void Set(string name, string? value)
        {
            if (value == null) Values.Remove(name);
            else Values[name] = value;
        }
    }

    private string LegacySecretsDir()
    {
        var dir = _temp.File("secrets");
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Sync", "Fixtures", "legacy-secrets")))
            File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
        return dir;
    }

    // ---- the old app's encrypted secure_prefs.enc (written by a real JVM: see MakeSecurePrefs.java.txt) ----

    [Fact]
    public void The_old_apps_secure_prefs_file_is_decrypted_and_parsed_like_java_properties()
    {
        var props = LegacySecurePrefs.Read(LegacySecretsDir())!;

        Assert.Equal("not-a-real-key", props["mistral_api_key"]);
        Assert.Equal("""{"epoch":"epoch-1","hubId":"hub-1","seq":77}""", props["sync_cursor"]);
        Assert.Equal("line1\nline2\t!", props["  odd key"]);
        var connection = HubConnection.FromJson(props["sync_connection"])!;
        Assert.Equal("Büro ☃ = #1", connection.Name);
        Assert.Equal("token: secret", connection.DeviceToken);
        Assert.True(connection.IsLocalHost);
    }

    [Fact]
    public void A_missing_or_damaged_file_reads_as_nothing()
    {
        Assert.Null(LegacySecurePrefs.Read(_temp.File("nowhere")));
        var dir = LegacySecretsDir();
        var enc = Path.Combine(dir, "secure_prefs.enc");
        var bytes = File.ReadAllBytes(enc);
        bytes[^1] ^= 1;
        File.WriteAllBytes(enc, bytes);
        Assert.Null(LegacySecurePrefs.Read(dir));
    }

    [Fact]
    public void Java_properties_escapes_and_continuations_are_read()
    {
        var props = LegacySecurePrefs.ParseProperties("# comment\n! also\nplain=value\nspaced : x y \ncont=a\\\n    b\nuni=\\u00e9\\t\\=\nkey\\ with\\ space=1\nempty\n");
        Assert.Equal("value", props["plain"]);
        Assert.Equal("x y ", props["spaced"]);
        Assert.Equal("ab", props["cont"]);
        Assert.Equal("é\t=", props["uni"]);
        Assert.Equal("1", props["key with space"]);
        Assert.Equal("", props["empty"]);
        Assert.False(props.ContainsKey("# comment"));
    }

    [Fact]
    public void Sync_credentials_come_from_the_secret_store_and_are_imported_once_from_the_old_app()
    {
        var secrets = new MemorySecrets();
        var dir = LegacySecretsDir();
        var store = new SecretSyncCredentialStore(secrets, dir);

        Assert.Equal("hub-1", HubConnection.FromJson(store.ConnectionJson)!.HubId);
        Assert.Equal(77, SyncCursor.FromJson(store.CursorJson)!.Seq);
        Assert.Equal(store.ConnectionJson, secrets.Get(SecretSyncCredentialStore.ConnectionSecret));

        // Unpairing in the new app is not undone by the old file at the next start.
        store.ConnectionJson = null;
        store.CursorJson = null;
        var again = new SecretSyncCredentialStore(secrets, dir);
        Assert.Null(again.ConnectionJson);
        Assert.Null(again.CursorJson);
        Assert.True(File.Exists(Path.Combine(dir, "secure_prefs.enc"))); // the old app's file is never touched
    }

    // ---- the native app's synced preferences ----------------------------------------------------------

    private static Func<string, string?> Legacy(Dictionary<string, string> values) => key => values.GetValueOrDefault(key);

    [Fact]
    public void Theme_and_discord_map_to_the_native_settings_and_the_rest_is_kept_for_other_devices()
    {
        var settings = new FakeSettingsStore();
        var prefs = new NativeSyncedPreferences(settings, _temp.File("synced-preferences.json"), Legacy([]));

        Assert.Equal(new Dictionary<string, string>
        {
            ["library_sort"] = "RECENT", ["artwork_backdrop"] = "true", ["recent_searches"] = "", ["recent_prompts"] = "",
            ["theme_mode"] = "SYSTEM", ["discord_presence"] = "false",
        }, prefs.Read());

        prefs.Apply("theme_mode", "DARK");
        prefs.Apply("discord_presence", "true");
        prefs.Apply("accent", "TEAL");
        prefs.Apply("library_sort", "ARTIST");
        prefs.Apply("artwork_backdrop", "false");
        prefs.Apply("recent_searches", "a\u001F \u001Fb");
        Assert.Equal(ThemeChoice.Dark, settings.Current.Theme);
        Assert.True(settings.Current.ShareOnDiscord);

        var reopened = new NativeSyncedPreferences(settings, _temp.File("synced-preferences.json"), Legacy([]));
        var read = reopened.Read();
        Assert.Equal("DARK", read["theme_mode"]);
        Assert.Equal("true", read["discord_presence"]);
        Assert.Equal("TEAL", read["accent"]);
        Assert.Equal("ARTIST", read["library_sort"]);
        Assert.Equal("false", read["artwork_backdrop"]);
        Assert.Equal("a\u001Fb", read["recent_searches"]);
    }

    [Fact]
    public void Bad_values_from_other_devices_are_ignored()
    {
        var settings = new FakeSettingsStore();
        var prefs = new NativeSyncedPreferences(settings, _temp.File("p.json"), Legacy([]));
        prefs.Apply("theme_mode", "SEPIA");
        prefs.Apply("library_sort", "random");
        prefs.Apply("artwork_backdrop", "yes");
        prefs.Apply("discord_presence", "TRUE");
        prefs.Apply("accent", "  ");
        prefs.Apply("api_key", "x");
        Assert.Equal(ThemeChoice.System, settings.Current.Theme);
        Assert.False(settings.Current.ShareOnDiscord);
        Assert.Equal("RECENT", prefs.Read()["library_sort"]);
        Assert.False(prefs.Read().ContainsKey("accent"));
        Assert.False(prefs.Read().ContainsKey("api_key"));
    }

    [Fact]
    public void A_purple_theme_from_the_phone_shows_dark_here_without_being_pushed_back_as_dark()
    {
        var settings = new FakeSettingsStore();
        var prefs = new NativeSyncedPreferences(settings, _temp.File("p.json"), Legacy([]));
        prefs.Apply("theme_mode", "PURPLE");
        Assert.Equal(ThemeChoice.Dark, settings.Current.Theme);
        Assert.Equal("PURPLE", prefs.Read()["theme_mode"]);

        settings.Update(s => s with { Theme = ThemeChoice.Light }); // the user picks another theme here
        Assert.Equal("LIGHT", prefs.Read()["theme_mode"]);
        settings.Update(s => s with { Theme = ThemeChoice.Dark }); // ...and then Dark: their choice, not the phone's Purple
        Assert.Equal("DARK", prefs.Read()["theme_mode"]);

        var reopened = new NativeSyncedPreferences(settings, _temp.File("p.json"), Legacy([]));
        Assert.Equal("DARK", reopened.Read()["theme_mode"]);
    }

    [Fact]
    public void Changes_the_user_makes_here_are_announced_but_applied_values_are_not()
    {
        var settings = new FakeSettingsStore();
        var prefs = new NativeSyncedPreferences(settings, _temp.File("p.json"), Legacy([]));
        var changes = 0;
        prefs.Changed += (_, _) => changes++;

        prefs.Apply("theme_mode", "LIGHT");
        settings.Update(s => s with { Volume = 0.1 }); // not a synced setting
        Assert.Equal(0, changes);
        settings.Update(s => s with { Theme = ThemeChoice.Dark });
        settings.Update(s => s with { ShareOnDiscord = true });
        Assert.Equal(2, changes);
        prefs.Dispose();
        settings.Update(s => s with { Theme = ThemeChoice.Light });
        Assert.Equal(2, changes);
    }

    [Fact]
    public void The_old_apps_values_are_taken_over_the_first_time_so_they_are_not_pushed_as_changes()
    {
        var settings = new FakeSettingsStore();
        var legacy = Legacy(new()
        {
            ["accent"] = "ROSE", ["library_sort"] = "TITLE", ["artwork_backdrop"] = "FALSE", ["recent_searches"] = "x\u001Fy",
            ["recent_prompts"] = "", ["theme_mode"] = "PURPLE", ["discord_presence"] = "true",
        });
        var prefs = new NativeSyncedPreferences(settings, _temp.File("p.json"), legacy);

        var read = prefs.Read();
        Assert.Equal("ROSE", read["accent"]);
        Assert.Equal("TITLE", read["library_sort"]);
        Assert.Equal("false", read["artwork_backdrop"]);
        Assert.Equal("x\u001Fy", read["recent_searches"]);
        Assert.Equal("PURPLE", read["theme_mode"]);
        Assert.Equal("true", read["discord_presence"]);
        Assert.Equal(ThemeChoice.Dark, settings.Current.Theme);
        Assert.True(settings.Current.ShareOnDiscord);

        // Only once: later the native app's own choices stand.
        settings.Update(s => s with { Theme = ThemeChoice.Light, ShareOnDiscord = false });
        var again = new NativeSyncedPreferences(settings, _temp.File("p.json"), legacy);
        Assert.Equal("LIGHT", again.Read()["theme_mode"]);
        Assert.Equal("false", again.Read()["discord_presence"]);
    }

    [Fact]
    public void A_choice_already_made_in_this_app_is_not_replaced_by_the_old_apps_value()
    {
        var settings = new FakeSettingsStore(new AppSettings { Theme = ThemeChoice.Light });
        var prefs = new NativeSyncedPreferences(settings, _temp.File("p.json"), Legacy(new() { ["theme_mode"] = "DARK", ["accent"] = "ROSE" }));
        Assert.Equal(ThemeChoice.Light, settings.Current.Theme);
        Assert.Equal("LIGHT", prefs.Read()["theme_mode"]);
        Assert.Equal("ROSE", prefs.Read()["accent"]);
    }

    [Theory]
    [InlineData("/P/U/R/P/L/E", "PURPLE")]
    [InlineData("a/u001fb", "a\u001Fb")]
    [InlineData("x\\y//z", "x/y\\z")]
    [InlineData("caf/u00e9", "café")]
    [InlineData("plain", "plain")]
    public void Windows_registry_values_are_decoded_like_java_does(string stored, string expected) =>
        Assert.Equal(expected, LegacyJavaPreferences.DecodeWindowsValue(stored));

    [Fact]
    public void The_generic_java_preference_reader_reads_any_key_on_linux()
    {
        var home = _temp.File("home");
        var node = Path.Combine(home, ".java", ".userPrefs", "com", "crazyman28", "musicapp");
        Directory.CreateDirectory(node);
        File.WriteAllText(Path.Combine(node, "prefs.xml"), """
            <?xml version="1.0" encoding="UTF-8" standalone="no"?>
            <!DOCTYPE map SYSTEM "http://java.sun.com/dtd/preferences.dtd">
            <map MAP_XML_VERSION="1.0">
              <entry key="sync_host_enabled" value="true"/>
              <entry key="recent_searches" value="a&#31;b"/>
            </map>
            """);
        Assert.Equal("true", LegacyJavaPreferences.ReadString(MusicApp.Core.Platform.OsKind.Linux, home, "sync_host_enabled"));
        Assert.Equal("a\u001Fb", LegacyJavaPreferences.ReadString(MusicApp.Core.Platform.OsKind.Linux, home, "recent_searches"));
        Assert.Null(LegacyJavaPreferences.ReadString(MusicApp.Core.Platform.OsKind.Linux, home, "nope"));
    }
}
