using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Playback;

/// <summary>"Resume where you left off": the queue, place and position survive a restart, restored paused.</summary>
public sealed class ResumeTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly FakeAudioOutput _audio = new();
    private readonly FakeSettingsStore _settings = new();
    private readonly PlaybackController _player;

    private static Song S(int i) => new(i, $"Song {i}", "Artist", $"vid{i}", $"/music/vid{i}.m4a", 180_000, DateTimeOffset.UnixEpoch, null);
    private static readonly Song[] Songs = [S(1), S(2), S(3), S(4), S(5)];

    public ResumeTests() => _player = new PlaybackController(_audio, new FakeMediaControls(), _settings, new Random(7), _time);

    public void Dispose()
    {
        _player.Dispose();
        _dir.Dispose();
    }

    private string File => Path.Combine(_dir.Path, "playback-session.json");

    private static IReadOnlyDictionary<long, Song> Lib(params Song[] songs) => songs.ToDictionary(s => s.Id);

    [Fact]
    public void ResumeIsOnByDefault() => Assert.True(new AppSettings().ResumePlaybackOnStart);

    [Fact]
    public void TheSessionFileSitsInTheDataFolder() =>
        Assert.Equal(Path.Combine("/data", "playback-session.json"), new MusicApp.Core.Platform.AppPaths("/data").PlaybackSessionFile);

    [Fact]
    public void ASnapshotHasTheQueueBothOrdersThePlaceAndThePosition()
    {
        Assert.Null(_player.Snapshot());
        _player.PlayQueue(Songs, 1);
        _player.Shuffle = true;
        _audio.Position = TimeSpan.FromSeconds(42);
        var snap = _player.Snapshot()!;
        Assert.Equal(_player.Queue.Select(s => s.Id), snap.QueueSongIds);
        Assert.Equal(Songs.Select(s => s.Id), snap.OriginalOrder.Select(i => snap.QueueSongIds[i]));
        Assert.True(snap.Shuffle);
        Assert.Equal(0, snap.Index);
        Assert.Equal(2, snap.QueueSongIds[snap.Index]);
        Assert.Equal(42_000, snap.PositionMs);
    }

    [Fact]
    public void TheStoreRoundTripsAndWritesAtomically()
    {
        var store = new PlaybackSessionStore(File);
        Assert.Null(store.Load());
        var snap = new PlaybackSnapshot([3, 1, 2], [1, 2, 0], true, 2, 61_500);
        store.Save(snap);
        Assert.False(System.IO.File.Exists(File + ".tmp"));
        var back = store.Load()!;
        Assert.Equal(snap.QueueSongIds, back.QueueSongIds);
        Assert.Equal(snap.OriginalOrder, back.OriginalOrder);
        Assert.Equal(snap with { QueueSongIds = back.QueueSongIds, OriginalOrder = back.OriginalOrder }, back);
        store.Clear();
        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public void ABrokenFileIsNoSession()
    {
        System.IO.File.WriteAllText(File, "{ not json");
        Assert.Null(new PlaybackSessionStore(File).Load());
        System.IO.File.WriteAllText(File, """{"QueueSongIds":[1],"OriginalOrder":[5],"Shuffle":false,"Index":9,"PositionMs":0}""");
        Assert.Null(new PlaybackSessionStore(File).Load()); // indexes out of range
    }

    [Fact]
    public void RestoreLoadsPausedAtTheSavedPlace()
    {
        var snap = new PlaybackSnapshot([3, 1, 2, 4, 5], [1, 2, 0, 3, 4], true, 0, 42_000);
        Assert.True(_player.Restore(snap, Lib(Songs)));
        Assert.Equal(["open:/music/vid3.m4a", "seek:42"], _audio.Calls);
        Assert.False(_player.Current!.IsPlaying);
        Assert.Equal(S(3), _player.Current.Song);
        Assert.Equal([3L, 1, 2, 4, 5], _player.Queue.Select(s => s.Id));
        Assert.True(_player.Shuffle);
        _player.Shuffle = false; // back to the order the user picked
        Assert.Equal([1L, 2, 3, 4, 5], _player.Queue.Select(s => s.Id));
        Assert.Equal(2, _player.QueueIndex);
        _player.Play();
        Assert.True(_player.Current!.IsPlaying);
    }

    [Fact]
    public void DeletedSongsAreDroppedAndADeletedCurrentSongMovesOnToTheNext()
    {
        var snap = new PlaybackSnapshot([1, 2, 3, 4, 5], [0, 1, 2, 3, 4], false, 2, 42_000);
        Assert.True(_player.Restore(snap, Lib(S(1), S(4), S(5))));
        Assert.Equal([1L, 4, 5], _player.Queue.Select(s => s.Id));
        Assert.Equal(S(4), _player.Current!.Song);
        Assert.Equal(["open:/music/vid4.m4a"], _audio.Calls); // a different song: from its start
    }

    [Fact]
    public void WhenTheLastSongsAreDeletedTheCurrentBecomesTheLastLeft()
    {
        var snap = new PlaybackSnapshot([1, 2, 3], [0, 1, 2], false, 2, 0);
        Assert.True(_player.Restore(snap, Lib(S(1))));
        Assert.Equal(S(1), _player.Current!.Song);
    }

    [Fact]
    public void WhenEverySongIsGoneNothingIsRestored()
    {
        Assert.False(_player.Restore(new PlaybackSnapshot([1, 2], [0, 1], false, 0, 0), Lib()));
        Assert.Null(_player.Current);
        Assert.Empty(_audio.Calls);
    }

    [Fact]
    public async Task OnStartTheSavedSessionIsRestoredWhenTheSettingIsOn()
    {
        var library = new FakeLibraryStore();
        var a = library.Seed("a");
        var b = library.Seed("b");
        var store = new PlaybackSessionStore(File);
        store.Save(new PlaybackSnapshot([a.Id, b.Id], [0, 1], false, 1, 5_000));
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        Assert.True(await keeper.RestoreAsync(library));
        Assert.Equal(b, _player.Current!.Song);
        Assert.False(_player.Current.IsPlaying);
    }

    [Fact]
    public async Task WithTheSettingOffNothingIsRestored()
    {
        var library = new FakeLibraryStore();
        var a = library.Seed("a");
        var store = new PlaybackSessionStore(File);
        store.Save(new PlaybackSnapshot([a.Id], [0], false, 0, 0));
        _settings.Update(s => s with { ResumePlaybackOnStart = false });
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        Assert.False(await keeper.RestoreAsync(library));
        Assert.Null(_player.Current);
    }

    [Fact]
    public async Task ChangesOfQueueAndPauseAreSavedAtOnceThePositionEveryFiveSeconds()
    {
        var store = new PlaybackSessionStore(File);
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        keeper.Start();
        _player.PlayQueue(Songs, 1);
        await keeper.WhenSavedAsync();
        Assert.Equal(1, store.Load()!.Index);
        Assert.Equal(0, store.Load()!.PositionMs);

        _audio.Position = TimeSpan.FromSeconds(3);
        _time.Advance(TimeSpan.FromSeconds(4));
        await keeper.WhenSavedAsync();
        Assert.Equal(0, store.Load()!.PositionMs); // not yet
        _time.Advance(TimeSpan.FromSeconds(1));
        await keeper.WhenSavedAsync();
        Assert.Equal(3_000, store.Load()!.PositionMs);

        _audio.Position = TimeSpan.FromSeconds(4);
        _player.Pause();
        await keeper.WhenSavedAsync();
        Assert.Equal(4_000, store.Load()!.PositionMs);

        _player.Next();
        await keeper.WhenSavedAsync();
        Assert.Equal(2, store.Load()!.Index);
    }

    [Fact]
    public async Task WhilePlayingTheTickWritesOnlyThePositionNotTheWholeQueue()
    {
        var store = new PlaybackSessionStore(File);
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        keeper.Start();
        _player.PlayQueue(Songs, 1);
        await keeper.WhenSavedAsync();
        var queueFile = System.IO.File.ReadAllText(File);

        _audio.Position = TimeSpan.FromSeconds(3);
        _time.Advance(PlaybackResume.SaveInterval);
        await keeper.WhenSavedAsync();

        Assert.Equal(queueFile, System.IO.File.ReadAllText(File));
        var loaded = store.Load()!;
        Assert.Equal(3_000, loaded.PositionMs);
        Assert.Equal(1, loaded.Index);
        Assert.Equal(Songs.Select(s => s.Id), loaded.QueueSongIds);
    }

    [Fact]
    public async Task ATickWithNothingNewWritesNothing()
    {
        var store = new PlaybackSessionStore(File);
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        keeper.Start();
        _player.PlayQueue(Songs, 0);
        _audio.Position = TimeSpan.FromSeconds(3);
        _time.Advance(PlaybackResume.SaveInterval);
        await keeper.WhenSavedAsync();
        foreach (var f in Directory.GetFiles(_dir.Path)) System.IO.File.Delete(f);

        _time.Advance(PlaybackResume.SaveInterval); // still at 0:03 (buffering)
        await keeper.WhenSavedAsync();

        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void APositionSavedForAnotherQueueIsIgnored()
    {
        var store = new PlaybackSessionStore(File);
        store.Save(new PlaybackSnapshot([1, 2], [0, 1], false, 0, 1_000));
        store.SavePosition(new PlaybackSnapshot([1, 2], [0, 1], false, 0, 7_000));
        Assert.Equal(7_000, store.Load()!.PositionMs);

        store.SavePosition(new PlaybackSnapshot([3, 4], [0, 1], false, 1, 50_000)); // a later queue's, the file write lost
        Assert.Equal(1_000, store.Load()!.PositionMs);
        Assert.Equal([1L, 2], store.Load()!.QueueSongIds);

        store.Save(new PlaybackSnapshot([5], [0], false, 0, 2_000)); // a full save wins over any position
        Assert.Equal(2_000, store.Load()!.PositionMs);
        store.Clear();
        Assert.Null(store.Load());
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task QuickChangesAreWrittenInOrder()
    {
        var store = new PlaybackSessionStore(File);
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        keeper.Start();
        _player.PlayQueue(Songs, 0);
        for (var i = 0; i < 20; i++) _player.Next();
        _player.Pause();
        await keeper.WhenSavedAsync();
        Assert.Equal(_player.QueueIndex, store.Load()!.Index);
    }

    [Fact]
    public async Task WhilePausedNothingIsRewrittenAndExitSavesTheLastPosition()
    {
        var store = new PlaybackSessionStore(File);
        var keeper = new PlaybackResume(_player, store, _settings, _time);
        keeper.Start();
        _player.PlayQueue(Songs, 0);
        _player.Pause();
        await keeper.WhenSavedAsync();
        var written = System.IO.File.GetLastWriteTimeUtc(File);
        System.IO.File.Delete(File);
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(System.IO.File.Exists(File));

        _audio.Position = TimeSpan.FromSeconds(9);
        keeper.Dispose();
        Assert.Equal(9_000, store.Load()!.PositionMs);
        Assert.NotEqual(default, written);
    }

    [Fact]
    public async Task StoppingForgetsTheSession()
    {
        var store = new PlaybackSessionStore(File);
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        keeper.Start();
        _player.PlayQueue(Songs, 0);
        await keeper.WhenSavedAsync();
        Assert.True(System.IO.File.Exists(File));
        _player.Stop();
        await keeper.WhenSavedAsync();
        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public async Task ARestoreOnAnOutputThatCannotSeekYetKeepsTheSavedPosition()
    {
        // Windows' MediaPlayer ignores a seek until the file is open: the restored place must not become 0:00.
        _audio.SeekNeedsOpened = true;
        var library = new FakeLibraryStore();
        var a = library.Seed("a");
        var store = new PlaybackSessionStore(File);
        store.Save(new PlaybackSnapshot([a.Id], [0], false, 0, 90_000));
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        Assert.True(await keeper.RestoreAsync(library));
        keeper.Start();
        await keeper.WhenSavedAsync();

        Assert.Equal(90_000, store.Load()!.PositionMs);
        Assert.Equal(TimeSpan.FromSeconds(90), _player.Current!.Position);
        Assert.Equal(90_000, _player.Snapshot()!.PositionMs);

        _audio.FinishOpening();
        _player.Play();
        Assert.Equal(TimeSpan.FromSeconds(90), _audio.Position);
        Assert.Equal(TimeSpan.FromSeconds(90), _player.Current!.Position);
    }

    [Fact]
    public async Task StartDoesNotRewriteTheSessionItJustRestored()
    {
        var library = new FakeLibraryStore();
        var a = library.Seed("a");
        var store = new PlaybackSessionStore(File);
        store.Save(new PlaybackSnapshot([a.Id], [0], false, 0, 90_000));
        using var keeper = new PlaybackResume(_player, store, _settings, _time);
        Assert.True(await keeper.RestoreAsync(library));
        System.IO.File.Delete(File);
        keeper.Start();
        await keeper.WhenSavedAsync();
        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public void AHeldRestorePositionIsDroppedWhenTheUserSeeksOrChangesSong()
    {
        _audio.SeekNeedsOpened = true;
        Assert.True(_player.Restore(new PlaybackSnapshot([1, 2], [0, 1], false, 0, 90_000), Lib(Songs)));
        Assert.Equal(90_000, _player.Snapshot()!.PositionMs);
        _player.Next();
        Assert.Equal(0, _player.Snapshot()!.PositionMs);
    }
}
