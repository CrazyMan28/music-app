using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync.Engine;

/// <summary>
/// A computer hosting the hub: its music folder is the hub's audio store, so whatever the hub does to a
/// file it does to the computer's library. A phone's delete or upload must not undo the computer's newer edits.
/// </summary>
public sealed class PcHostSyncTests : IAsyncDisposable
{
    private const string Id = "dQw4w9WgXcQ";
    private readonly TempDir _dir = new();
    private readonly Device _pc = new("PC");
    private readonly Device _phone = new("Phone");
    private HubHost? _hub;
    private SyncHostController? _host;

    public async ValueTask DisposeAsync()
    {
        if (_host != null) await _host.DisposeAsync();
        _hub?.Dispose();
        _pc.Dispose();
        _phone.Dispose();
        _dir.Dispose();
    }

    private async Task StartAsync()
    {
        _host = new SyncHostController(_pc.Engine, () => { }, () => false, _ => { }, _dir.File("hub"), _pc.MusicDir, () => "PC",
            new SyncHostOptions
            {
                DefaultPort = 0,
                HubFactory = c => _hub = new HubHost(c with { BindHost = "127.0.0.1", DetectAddresses = _ => [] }),
                DetectAddresses = _ => [],
            });
        await _host.SetEnabledAsync(true);
        Assert.True(_host.State.Running, _host.State.Error);
        Assert.IsType<PairResult.Success>(await _phone.Engine.PairAsync(_hub!.CreatePairingLink(), "Phone", "android"));
    }

    private string PcFile => Path.Combine(_pc.MusicDir, Id + ".m4a");

    [Fact]
    public async Task A_phones_older_delete_does_not_take_the_file_of_a_song_the_computer_edited_since()
    {
        await StartAsync();
        await _pc.AddSongAsync(Id, SyncWorld.Audio(1), "Song");
        await _pc.SyncAsync();
        await _phone.SyncAsync();
        await _phone.Store.DeleteSongAsync((await _phone.Store.GetSongsAsync()).Single().Id, deleteFile: true);

        // The computer edits the song later, and the phone's delete reaches the hub between the
        // computer noticing that edit and sending it.
        _pc.Clock = _phone.Clock + 60_000;
        _pc.Exec("UPDATE songs SET title = 'Edited on the PC'");
        _pc.Engine.BeforePush = async () => await _phone.SyncAsync();
        await _pc.SyncAsync();
        _pc.Engine.BeforePush = null;

        Assert.True(File.Exists(PcFile), "the hub must not delete a file of the computer's library");
        Assert.Equal(["Edited on the PC"], _pc.Rows("SELECT title FROM songs"));
        Assert.Equal(["0"], _pc.Rows($"SELECT dirty FROM sync_state WHERE recordType = 'song' AND recordKey = '{Id}'"));
        // The newer edit wins everywhere: the phone gets the song back, with its audio.
        await _phone.SyncAsync();
        Assert.Equal(["Edited on the PC"], _phone.Rows("SELECT title FROM songs"));
        Assert.True(File.Exists(Path.Combine(_phone.MusicDir, Id + ".m4a")));
    }

    [Fact]
    public async Task A_delete_that_wins_still_removes_the_file_from_the_computer()
    {
        await StartAsync();
        await _pc.AddSongAsync(Id, SyncWorld.Audio(1), "Song");
        await _pc.SyncAsync();
        await _phone.SyncAsync();
        _phone.Tick(5_000);
        await _phone.Store.DeleteSongAsync((await _phone.Store.GetSongsAsync()).Single().Id, deleteFile: true);
        await _phone.SyncAsync();
        await _pc.SyncAsync();
        Assert.Empty(_pc.Rows("SELECT title FROM songs"));
        Assert.False(File.Exists(PcFile));
    }

    [Fact]
    public async Task A_phones_upload_into_the_computers_music_folder_is_not_mistaken_for_an_edit_on_the_computer()
    {
        await StartAsync();
        await _pc.AddSongAsync(Id, SyncWorld.Audio(1), "Song");
        await _pc.SyncAsync();
        await _phone.SyncAsync();

        // The phone re-downloads the song (other audio) and renames it; its upload replaces the computer's file.
        _phone.Tick(5_000);
        await File.WriteAllBytesAsync(Path.Combine(_phone.MusicDir, Id + ".m4a"), SyncWorld.Audio(2, 55_000));
        _phone.Exec("UPDATE songs SET title = 'Renamed on the phone'");
        var sent = await _phone.SyncAsync();
        Assert.Equal(1, sent.AudioUploaded);
        Assert.Equal(55_000, new FileInfo(PcFile).Length);

        // The computer syncs a minute later: the phone's newer rename must win, not the computer's old title.
        _pc.Clock = _phone.Clock + 60_000;
        await _pc.SyncAsync();
        Assert.Equal(["Renamed on the phone"], _pc.Rows("SELECT title FROM songs"));
        await _phone.SyncAsync();
        Assert.Equal(["Renamed on the phone"], _phone.Rows("SELECT title FROM songs"));
    }
}
