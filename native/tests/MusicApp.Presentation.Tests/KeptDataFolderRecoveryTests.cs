namespace MusicApp.Presentation.Tests;

/// <summary>
/// The installer moves the data folder aside (MusicApp.keep-&lt;stamp&gt;) while it removes the old app, whose
/// uninstaller deletes its whole install folder - which was the data folder. If setup is interrupted before
/// it moves the folder back, the app must find it and bring the library back on its next start.
/// </summary>
public sealed class KeptDataFolderRecoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "musicapp-keep-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public KeptDataFolderRecoveryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string DataDir => Path.Combine(_root, "MusicApp");

    private string? Recover() => KeptDataFolderRecovery.RestoreIfNeeded(DataDir, _log.Add);

    private string MakeKept(string stamp, string db = "library", string song = "song")
    {
        var kept = Path.Combine(_root, "MusicApp.keep-" + stamp);
        Directory.CreateDirectory(Path.Combine(kept, "music"));
        File.WriteAllText(Path.Combine(kept, "music-app.db"), db);
        File.WriteAllText(Path.Combine(kept, "music", "abcdefghijk.m4a"), song);
        return kept;
    }

    private static IEnumerable<string> FilesUnder(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    [Fact]
    public void A_missing_data_folder_is_brought_back_from_the_kept_one()
    {
        var kept = MakeKept("20261222-101500");

        var restoredFrom = Recover();

        Assert.Equal(kept, restoredFrom);
        Assert.Equal("library", File.ReadAllText(Path.Combine(DataDir, "music-app.db")));
        Assert.Equal("song", File.ReadAllText(Path.Combine(DataDir, "music", "abcdefghijk.m4a")));
        Assert.False(Directory.Exists(kept));
        Assert.NotEmpty(_log);
    }

    [Fact]
    public void Nothing_happens_when_the_data_folder_has_a_library()
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(Path.Combine(DataDir, "music-app.db"), "current");
        var kept = MakeKept("20261222-101500", db: "older");

        Assert.Null(Recover());

        Assert.Equal("current", File.ReadAllText(Path.Combine(DataDir, "music-app.db")));
        Assert.Equal("older", File.ReadAllText(Path.Combine(kept, "music-app.db")));
    }

    [Fact]
    public void Nothing_happens_without_a_kept_folder()
    {
        Directory.CreateDirectory(Path.Combine(_root, "MusicApp-backups"));
        Directory.CreateDirectory(Path.Combine(_root, "OtherApp.keep-1"));
        File.WriteAllText(Path.Combine(_root, "OtherApp.keep-1", "music-app.db"), "not ours");

        Assert.Null(Recover());
        Assert.False(File.Exists(Path.Combine(DataDir, "music-app.db")));
    }

    [Fact]
    public void A_kept_folder_without_a_library_is_left_alone()
    {
        var kept = Path.Combine(_root, "MusicApp.keep-20261222-101500");
        Directory.CreateDirectory(Path.Combine(kept, "music"));
        File.WriteAllText(Path.Combine(kept, "music", "a.m4a"), "song");

        Assert.Null(Recover());
        Assert.True(File.Exists(Path.Combine(kept, "music", "a.m4a")));
    }

    [Fact]
    public void Files_the_new_app_already_wrote_are_merged_and_the_kept_ones_win_without_losing_either()
    {
        // The app logs before it opens the library, so logs\ (and maybe settings) already exist.
        Directory.CreateDirectory(Path.Combine(DataDir, "logs"));
        File.WriteAllText(Path.Combine(DataDir, "logs", "musicapp.log"), "new log");
        File.WriteAllText(Path.Combine(DataDir, "native-settings.json"), "new settings");
        var kept = MakeKept("20261222-101500");
        Directory.CreateDirectory(Path.Combine(kept, "logs"));
        File.WriteAllText(Path.Combine(kept, "logs", "musicapp.log"), "old log");
        File.WriteAllText(Path.Combine(kept, "native-settings.json"), "kept settings");

        Assert.Equal(kept, Recover());

        Assert.Equal("library", File.ReadAllText(Path.Combine(DataDir, "music-app.db")));
        Assert.Equal("song", File.ReadAllText(Path.Combine(DataDir, "music", "abcdefghijk.m4a")));
        Assert.Equal("kept settings", File.ReadAllText(Path.Combine(DataDir, "native-settings.json")));
        Assert.Equal("old log", File.ReadAllText(Path.Combine(DataDir, "logs", "musicapp.log")));
        // The files that were replaced are kept next to the winners, not deleted.
        var replaced = FilesUnder(DataDir).Where(f => f.Contains(".replaced-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, replaced.Length);
        Assert.Contains(replaced, f => f.StartsWith("logs/musicapp.log.replaced-", StringComparison.Ordinal)
                                       && File.ReadAllText(Path.Combine(DataDir, f)) == "new log");
        Assert.Contains(replaced, f => f.StartsWith("native-settings.json.replaced-", StringComparison.Ordinal)
                                       && File.ReadAllText(Path.Combine(DataDir, f)) == "new settings");
        Assert.False(Directory.Exists(kept));
    }

    [Fact]
    public void The_newest_kept_folder_is_used_and_the_others_stay()
    {
        var older = MakeKept("20261220-080000", db: "older");
        var newer = MakeKept("20261222-101500", db: "newer");

        Assert.Equal(newer, Recover());

        Assert.Equal("newer", File.ReadAllText(Path.Combine(DataDir, "music-app.db")));
        Assert.Equal("older", File.ReadAllText(Path.Combine(older, "music-app.db")));
    }

    [Fact]
    public void An_empty_data_folder_left_by_the_uninstaller_is_merged_into()
    {
        Directory.CreateDirectory(Path.Combine(DataDir, "music"));
        var kept = MakeKept("20261222-101500");

        Assert.Equal(kept, Recover());

        Assert.Equal(["music-app.db", "music/abcdefghijk.m4a"], FilesUnder(DataDir).ToArray());
        Assert.False(Directory.Exists(kept));
    }

    [Fact]
    public void Failures_are_logged_not_thrown()
    {
        // A data "folder" that is a file can't be merged into: report, keep everything, don't crash.
        File.WriteAllText(DataDir, "not a folder");
        var kept = MakeKept("20261222-101500");

        Assert.Null(Recover());

        Assert.True(File.Exists(Path.Combine(kept, "music-app.db")));
        Assert.Contains(_log, l => l.Contains("could not", StringComparison.OrdinalIgnoreCase));
    }
}
