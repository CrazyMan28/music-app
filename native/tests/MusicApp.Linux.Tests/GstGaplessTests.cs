using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>
/// Gapless changes of song through playbin's about-to-finish, into a fakesink, driven the way
/// <see cref="PlaybackController"/> drives an <see cref="IPreloadingAudioOutput"/>.
/// </summary>
public sealed class GstGaplessTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-gapless-").FullName;
    private readonly GLib.MainLoop _loop;
    private readonly Thread _loopThread;

    public GstGaplessTests()
    {
        GstAudioOutput.InitializeGStreamer();
        _loop = GLib.MainLoop.New(null, false);
        _loopThread = new Thread(() => _loop.Run()) { IsBackground = true };
        _loopThread.Start();
    }

    public void Dispose()
    {
        _loop.Quit();
        _loopThread.Join(TimeSpan.FromSeconds(5));
        Directory.Delete(_dir, recursive: true);
    }

    private string Tone(string name, double seconds) => TestAudio.WriteTone(Path.Combine(_dir, name), seconds);

    [Fact]
    public void It_is_a_preloading_output() => Assert.IsAssignableFrom<IPreloadingAudioOutput>(new GstAudioOutput(audioSink: "fakesink"));

    [Fact]
    public async Task The_preloaded_song_follows_without_reopening()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        string a = Tone("a.wav", 0.5), b = Tone("b.wav", 1.2);
        var firstEnded = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEnded = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        long second = -1;
        output.Ended += (_, e) =>
        {
            if (!firstEnded.Task.IsCompleted)
            {
                second = output.Open(b); // what the controller does on Ended
                output.Play();
                firstEnded.TrySetResult(e.Source);
            }
            else if (e.Source == second) secondEnded.TrySetResult(e.Source);
        };
        var first = output.Open(a);
        output.Preload(b);
        output.Play();

        Assert.Equal(first, await firstEnded.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, output.GaplessChanges);
        await WaitUntil(() => output.Duration > TimeSpan.FromSeconds(1));
        Assert.InRange(output.Duration.TotalSeconds, 1.1, 1.3); // b's, without opening it again
        Assert.Equal(second, await secondEnded.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Dropping_the_preload_ends_normally()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => ended.TrySetResult();
        output.Open(Tone("a.wav", 0.4));
        output.Preload(Tone("b.wav", 0.4));
        output.Preload(null);
        output.Play();

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, output.GaplessChanges);
    }

    [Fact]
    public async Task Opening_another_song_after_the_change_plays_that_song()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        string a = Tone("a.wav", 0.4), b = Tone("b.wav", 3), c = Tone("c.wav", 2);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => ended.TrySetResult();
        output.Open(a);
        output.Preload(b);
        output.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        output.Open(c); // the user picked another song instead of b
        output.Play();

        await WaitUntil(() => output.Duration > TimeSpan.Zero && output.Duration < TimeSpan.FromSeconds(2.5));
        Assert.InRange(output.Duration.TotalSeconds, 1.9, 2.1);
    }

    [Fact]
    public async Task Repeating_one_song_does_not_jump_back()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        var a = Tone("a.wav", 0.6);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) =>
        {
            // Repeat One: the controller rewinds and plays the same source.
            output.Seek(TimeSpan.Zero);
            output.Play();
            ended.TrySetResult();
        };
        output.Open(a);
        output.Preload(a);
        output.Play();

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, output.GaplessChanges);
        await WaitUntil(() => output.Position > TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task Rewinding_a_while_after_a_gapless_change_goes_back_to_the_top()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        string a = Tone("a.wav", 0.4), b = Tone("b.wav", 6);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) =>
        {
            if (ended.Task.IsCompleted) return;
            output.Open(b);
            output.Play();
            ended.TrySetResult();
        };
        output.Open(a);
        output.Preload(b);
        output.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(2000);

        output.Seek(TimeSpan.Zero); // Previous after 3 s, scrubbing to 0, MPRIS SetPosition 0
        await Task.Delay(200);

        Assert.True(output.Position < TimeSpan.FromSeconds(1), $"at {output.Position}");
    }

    [Fact]
    public async Task Taking_over_while_paused_starts_the_next_song_from_its_beginning()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        string a = Tone("a.wav", 0.4), b = Tone("b.wav", 2);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) =>
        {
            // The sleep timer's "end of song": pause, then load the next song paused.
            output.Pause();
            output.Open(b);
            ended.TrySetResult();
        };
        output.Open(a);
        output.Preload(b);
        output.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);

        Assert.True(output.Position < TimeSpan.FromMilliseconds(50), $"at {output.Position}");
    }

    private sealed class NoMediaControls : ISystemMediaControls
    {
        public event EventHandler<MediaButton>? ButtonPressed { add { } remove { } }
        public void Update(NowPlaying? nowPlaying) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task The_engines_player_plays_a_queue_gaplessly()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        var settings = new MusicApp.Core.Settings.JsonSettingsStore(Path.Combine(_dir, "settings.json"));
        using var player = new PlaybackController(output, new NoMediaControls(), settings);
        MusicApp.Core.Library.Song Song(long id, string file) => new(id, file, "Artist", $"v{id}", file, 0, DateTimeOffset.UnixEpoch, null);
        var a = Song(1, Tone("a.wav", 0.5));
        var b = Song(2, Tone("b.wav", 0.8));

        player.PlayQueue([a, b], 0);

        await WaitUntil(() => player.Current?.Song.Id == 2);
        Assert.Equal(1, output.GaplessChanges);
        Assert.True(player.Current!.IsPlaying);
        await WaitUntil(() => player.Current is { IsPlaying: false }); // the end of the queue
        Assert.Equal(2, player.Current!.Song.Id);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(20);
        }
    }
}
