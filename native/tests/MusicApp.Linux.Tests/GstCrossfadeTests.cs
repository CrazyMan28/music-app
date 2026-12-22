using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>Crossfading with two playbins into fakesinks, per <see cref="ICrossfadeAudioOutput"/>'s contract.</summary>
public sealed class GstCrossfadeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-xfade-").FullName;
    private readonly GLib.MainLoop _loop;
    private readonly Thread _loopThread;

    public GstCrossfadeTests()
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
    public void It_is_a_crossfading_output()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink");
        Assert.IsAssignableFrom<ICrossfadeAudioOutput>(output);
        output.Crossfade = TimeSpan.FromSeconds(3);
        Assert.Equal(TimeSpan.FromSeconds(3), output.Crossfade);
    }

    [Fact]
    public async Task The_next_song_starts_before_the_end_and_the_two_are_mixed()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Crossfade = TimeSpan.FromSeconds(1);
        string a = Tone("a.wav", 3), b = Tone("b.wav", 3);
        var started = DateTime.UtcNow;
        var ended = new TaskCompletionSource<(long Source, TimeSpan At)>(TaskCreationOptions.RunContinuationsAsynchronously);
        long second = -1;
        output.Ended += (_, e) =>
        {
            if (ended.Task.IsCompleted) return;
            ended.TrySetResult((e.Source, DateTime.UtcNow - started));
            second = output.Open(b);
            output.Play();
        };
        var first = output.Open(a);
        output.Preload(b);
        output.Play();

        var (source, at) = await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(first, source);
        Assert.InRange(at.TotalSeconds, 1.5, 2.6); // a has a second left: the overlap starts
        Assert.True(output.IsCrossfading);
        await WaitUntil(() => output.FadeGains is { Outgoing: > 0.1 and < 0.95, Incoming: > 0.1 and < 0.95 });
        await WaitUntil(() => !output.IsCrossfading);
        Assert.Equal(0, output.GaplessChanges);
        Assert.InRange(output.Duration.TotalSeconds, 2.9, 3.1);
        Assert.True(output.Position < TimeSpan.FromSeconds(2), $"b at {output.Position}: it was started again");
        Assert.True(second > first);
    }

    [Fact]
    public async Task Pausing_during_the_overlap_stops_the_old_song()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Crossfade = TimeSpan.FromSeconds(1.5);
        string a = Tone("a.wav", 3.5), b = Tone("b.wav", 3);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => { output.Open(b); output.Play(); ended.TrySetResult(); };
        output.Open(a);
        output.Preload(b);
        output.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        output.Pause();

        Assert.False(output.IsCrossfading);
        var paused = output.Position;
        await Task.Delay(300);
        Assert.True(output.Position - paused < TimeSpan.FromMilliseconds(60));
    }

    [Fact]
    public async Task A_song_too_short_to_overlap_changes_gaplessly()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Crossfade = TimeSpan.FromSeconds(2);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => ended.TrySetResult();
        string a = Tone("a.wav", 0.8), b = Tone("b.wav", 1);
        output.Open(a);
        output.Preload(b);
        output.Play();

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, output.GaplessChanges);
    }

    [Fact]
    public async Task Turning_crossfade_off_before_the_end_changes_gaplessly()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Crossfade = TimeSpan.FromSeconds(1);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => ended.TrySetResult();
        string a = Tone("a.wav", 2.5), b = Tone("b.wav", 1);
        output.Open(a);
        output.Preload(b);
        output.Play();
        await Task.Delay(400); // long enough to crossfade has been decided by now

        output.Crossfade = TimeSpan.Zero;

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, output.GaplessChanges);
    }

    [Fact]
    public async Task The_overlap_raises_ended_on_the_main_loop()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Crossfade = TimeSpan.FromSeconds(1);
        // Owning the default main context means running in its dispatch (tests run several loops at once,
        // so the thread itself says nothing).
        var onMainLoop = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => onMainLoop.TrySetResult(g_main_context_is_owner(g_main_context_default()));
        output.Open(Tone("a.wav", 2.5));
        output.Preload(Tone("b.wav", 3));
        output.Play();

        Assert.True(await onMainLoop.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(output.IsCrossfading);
    }

    [System.Runtime.InteropServices.DllImport("libglib-2.0.so.0")]
    private static extern IntPtr g_main_context_default();

    [System.Runtime.InteropServices.DllImport("libglib-2.0.so.0")]
    private static extern bool g_main_context_is_owner(IntPtr context);

    [Fact]
    public async Task Volume_changes_during_the_overlap_apply_to_the_new_song()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Crossfade = TimeSpan.FromSeconds(1.5);
        string a = Tone("a.wav", 3.5), b = Tone("b.wav", 4);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Ended += (_, _) => { output.Open(b); output.Play(); ended.TrySetResult(); };
        output.Open(a);
        output.Preload(b);
        output.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        output.Volume = 0.5;

        Assert.Equal(0.5, output.Volume, 3);
        await WaitUntil(() => !output.IsCrossfading);
        Assert.Equal(0.5, output.PlaybinVolume, 2);
    }

    private sealed class NoMediaControls : ISystemMediaControls
    {
        public event EventHandler<MediaButton>? ButtonPressed { add { } remove { } }
        public void Update(NowPlaying? nowPlaying) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task The_engines_crossfade_setting_overlaps_songs()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        var settings = new MusicApp.Core.Settings.JsonSettingsStore(Path.Combine(_dir, "settings.json"));
        settings.Update(s => s with { CrossfadeSeconds = 1 });
        using var player = new PlaybackController(output, new NoMediaControls(), settings);
        MusicApp.Core.Library.Song Song(long id, string file) => new(id, file, "Artist", $"v{id}", file, 0, DateTimeOffset.UnixEpoch, null);
        var started = DateTime.UtcNow;

        player.PlayQueue([Song(1, Tone("a.wav", 3)), Song(2, Tone("b.wav", 3))], 0);

        await WaitUntil(() => player.Current?.Song.Id == 2);
        Assert.InRange((DateTime.UtcNow - started).TotalSeconds, 1.5, 2.6);
        Assert.Equal(TimeSpan.FromSeconds(1), output.Crossfade);
        Assert.True(output.IsCrossfading);
        await WaitUntil(() => !output.IsCrossfading);
        Assert.True(player.Current!.IsPlaying);
        Assert.InRange(player.Current.Position.TotalSeconds, 0.5, 2);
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
