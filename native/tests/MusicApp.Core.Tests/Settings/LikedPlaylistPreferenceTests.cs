using MusicApp.Core.Library;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Settings;

public sealed class LikedPlaylistPreferenceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string WriteJavaPrefs(string xml)
    {
        var node = Path.Combine(_dir.Path, ".java", ".userPrefs", "com", "crazyman28", "musicapp");
        Directory.CreateDirectory(node);
        File.WriteAllText(Path.Combine(node, "prefs.xml"), xml);
        return _dir.Path;
    }

    [Fact]
    public void Reads_the_old_apps_liked_playlist_id_from_java_preferences_on_linux()
    {
        var home = WriteJavaPrefs("""
            <?xml version="1.0" encoding="UTF-8" standalone="no"?>
            <!DOCTYPE map SYSTEM "http://java.sun.com/dtd/preferences.dtd">
            <map MAP_XML_VERSION="1.0">
              <entry key="theme_mode" value="DARK"/>
              <entry key="liked_playlist_id" value="17"/>
            </map>
            """);

        Assert.Equal(17L, LegacyJavaPreferences.ReadLikedPlaylistId(OsKind.Linux, home));
    }

    [Theory]
    [InlineData("""<map MAP_XML_VERSION="1.0"><entry key="liked_playlist_id" value="-1"/></map>""")]
    [InlineData("""<map MAP_XML_VERSION="1.0"><entry key="other" value="3"/></map>""")]
    [InlineData("""<map MAP_XML_VERSION="1.0"><entry key="liked_playlist_id" value="x"/></map>""")]
    [InlineData("not xml <")]
    public void Unset_or_unreadable_preferences_give_null(string xml)
    {
        var home = WriteJavaPrefs(xml);

        Assert.Null(LegacyJavaPreferences.ReadLikedPlaylistId(OsKind.Linux, home));
    }

    [Fact]
    public void No_java_preferences_gives_null() =>
        Assert.Null(LegacyJavaPreferences.ReadLikedPlaylistId(OsKind.Linux, _dir.Path));

    [Fact]
    public void The_settings_preference_imports_the_old_id_once_and_then_owns_it()
    {
        var settings = new JsonSettingsStore(_dir.File("native-settings.json"));
        var legacyCalls = 0;

        var pref = new SettingsLikedPlaylist(settings, () => { legacyCalls++; return 17; });

        Assert.Equal(17L, pref.LikedPlaylistId);
        Assert.Equal(17L, settings.Current.LikedPlaylistId);
        pref.LikedPlaylistId = 30;
        Assert.Equal(30L, settings.Current.LikedPlaylistId);
        pref.LikedPlaylistId = null;
        Assert.Null(pref.LikedPlaylistId);
        Assert.Equal(1, legacyCalls);
    }

    [Fact]
    public void A_saved_id_is_not_replaced_by_the_old_one()
    {
        var settings = new JsonSettingsStore(_dir.File("native-settings.json"));
        settings.Update(s => s with { LikedPlaylistId = 5 });

        var pref = new SettingsLikedPlaylist(settings, () => 17);

        Assert.Equal(5L, pref.LikedPlaylistId);
    }

    private sealed class UnsavableSettings : ISettingsStore
    {
        public event EventHandler<AppSettings>? Changed { add { } remove { } }
        public AppSettings Current { get; } = new();
        public void Update(Func<AppSettings, AppSettings> change) => throw new IOException("disk full");
    }

    [Fact]
    public async Task Liking_a_song_works_even_when_the_settings_cannot_be_saved()
    {
        var pref = new SettingsLikedPlaylist(new UnsavableSettings(), () => 17);
        using var store = SqliteLibraryStore.Open(_dir.File("music-app.db"), new LibraryStoreOptions { LikedPlaylist = pref });
        var song = await store.AddSongAsync(new NewSong("T", "A", "abcdefghijk", _dir.File("abcdefghijk.m4a"), 1, null));

        Assert.True(await store.ToggleLikeAsync(song.Id));

        Assert.True(await store.IsLikedAsync(song.Id));
        var liked = Assert.Single(await store.GetPlaylistsAsync());
        Assert.Equal(liked.Id, pref.LikedPlaylistId); // kept for this session
        Assert.NotNull(pref.Problem);
    }
}
