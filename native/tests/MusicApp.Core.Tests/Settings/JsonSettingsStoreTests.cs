using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Settings;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string SettingsFile => _dir.File("native-settings.json");

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void A_missing_file_gives_the_defaults()
    {
        var store = new JsonSettingsStore(SettingsFile);

        Assert.Equal(new AppSettings(), store.Current);
        Assert.False(File.Exists(SettingsFile));
    }

    [Fact]
    public void Updates_are_saved_and_read_back_by_the_next_start()
    {
        var store = new JsonSettingsStore(SettingsFile);

        store.Update(s => s with { Theme = ThemeChoice.Dark, ShareOnDiscord = true, Volume = 0.5, Repeat = RepeatMode.All, LikedPlaylistId = 12 });

        var expected = new AppSettings { Theme = ThemeChoice.Dark, ShareOnDiscord = true, Volume = 0.5, Repeat = RepeatMode.All, LikedPlaylistId = 12 };
        Assert.Equal(expected, store.Current);
        Assert.Equal(expected, new JsonSettingsStore(SettingsFile).Current);
    }

    [Fact]
    public void The_file_is_readable_json_with_enum_names()
    {
        var store = new JsonSettingsStore(SettingsFile);

        store.Update(s => s with { Theme = ThemeChoice.Light });

        Assert.Contains("\"Light\"", File.ReadAllText(SettingsFile), StringComparison.Ordinal);
    }

    [Fact]
    public void Saving_replaces_the_file_without_leaving_temp_files()
    {
        var store = new JsonSettingsStore(SettingsFile);

        store.Update(s => s with { Volume = 0.1 });
        store.Update(s => s with { Volume = 0.2 });

        Assert.Equal([SettingsFile], Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void The_folder_is_created_when_missing()
    {
        var file = Path.Combine(_dir.Path, "a", "b", "native-settings.json");
        new JsonSettingsStore(file).Update(s => s with { CloseToTray = true });

        Assert.True(new JsonSettingsStore(file).Current.CloseToTray);
    }

    [Fact]
    public void Changed_is_raised_with_the_new_settings_only_when_something_changed()
    {
        var store = new JsonSettingsStore(SettingsFile);
        var seen = new List<AppSettings>();
        store.Changed += (_, s) => seen.Add(s);

        store.Update(s => s with { Shuffle = true });
        store.Update(s => s with { Shuffle = true });

        Assert.Equal([store.Current], seen);
        Assert.True(seen[0].Shuffle);
    }

    [Fact]
    public void A_corrupt_file_gives_defaults_and_is_kept_as_bad()
    {
        File.WriteAllText(SettingsFile, "{ not json");

        var store = new JsonSettingsStore(SettingsFile);

        Assert.Equal(new AppSettings(), store.Current);
        Assert.Equal("{ not json", File.ReadAllText(SettingsFile + ".bad"));

        store.Update(s => s with { Volume = 0.3 });
        Assert.Equal(0.3, new JsonSettingsStore(SettingsFile).Current.Volume);
    }

    [Fact]
    public void Unknown_and_missing_properties_are_tolerated()
    {
        File.WriteAllText(SettingsFile, """{ "Theme": "Dark", "SomethingFromTheFuture": 42 }""");

        var settings = new JsonSettingsStore(SettingsFile).Current;

        Assert.Equal(ThemeChoice.Dark, settings.Theme);
        Assert.Equal(new AppSettings().Volume, settings.Volume);
        Assert.True(settings.PauseWhenOtherAppPlays);
    }

    [Fact]
    public void A_failing_change_leaves_the_settings_untouched()
    {
        var store = new JsonSettingsStore(SettingsFile);
        store.Update(s => s with { Volume = 0.4 });

        Assert.Throws<InvalidOperationException>(() => store.Update(_ => throw new InvalidOperationException()));

        Assert.Equal(0.4, store.Current.Volume);
    }

    [Fact]
    public async Task Concurrent_updates_are_never_lost()
    {
        var store = new JsonSettingsStore(SettingsFile);
        store.Update(s => s with { LikedPlaylistId = 0 });

        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => store.Update(s => s with { LikedPlaylistId = s.LikedPlaylistId + 1 }))));

        Assert.Equal(100, store.Current.LikedPlaylistId);
        Assert.Equal(100, new JsonSettingsStore(SettingsFile).Current.LikedPlaylistId);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void A_file_that_cannot_be_read_gives_defaults_and_is_left_alone(Type error)
    {
        File.WriteAllText(SettingsFile, """{ "Theme": "Dark" }""");

        var store = new JsonSettingsStore(SettingsFile, _ => throw (Exception)Activator.CreateInstance(error, "locked")!);

        Assert.Equal(new AppSettings(), store.Current);
        Assert.NotNull(store.Problem);
        Assert.False(File.Exists(SettingsFile + ".bad"));

        // Changes still work for this session, but never overwrite the file that could not be read.
        store.Update(s => s with { Volume = 0.3 });
        Assert.Equal(0.3, store.Current.Volume);
        Assert.Equal(ThemeChoice.Dark, new JsonSettingsStore(SettingsFile).Current.Theme);
    }

    [Fact]
    public void A_save_that_fails_keeps_the_change_for_this_session_and_reports_it()
    {
        var store = new JsonSettingsStore(SettingsFile);
        Directory.CreateDirectory(SettingsFile + ".tmp"); // the temp file cannot be written
        var seen = new List<AppSettings>();
        store.Changed += (_, s) => seen.Add(s);

        store.Update(s => s with { Volume = 0.3 });

        Assert.Equal(0.3, store.Current.Volume);
        Assert.Single(seen);
        Assert.NotNull(store.Problem);
        Assert.False(File.Exists(SettingsFile));
    }
}
