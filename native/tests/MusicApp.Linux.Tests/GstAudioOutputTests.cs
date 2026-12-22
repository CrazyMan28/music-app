using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>
/// Plays real files through GStreamer's playbin into a fakesink (no sound card needed). The bus
/// messages are delivered by a GLib main loop, like in the app.
/// </summary>
public sealed class GstAudioOutputTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-gst-").FullName;
    private readonly GLib.MainLoop _loop;
    private readonly Thread _loopThread;

    public GstAudioOutputTests()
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

    [Fact]
    public async Task Plays_a_file_to_the_end()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        var ended = new TaskCompletionSource();
        output.Ended += (_, _) => ended.TrySetResult();
        output.Failed += (_, e) => ended.TrySetException(new Exception(e.Message));

        output.Open(TestAudio.WriteTone(Path.Combine(_dir, "tone.wav"), 0.6));
        output.Play();

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.InRange(output.Duration.TotalMilliseconds, 500, 700);
    }

    [Fact]
    public async Task After_the_end_a_rewind_stays_silent_until_Play()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        var ended = new TaskCompletionSource();
        output.Ended += (_, _) => ended.TrySetResult();
        output.Open(TestAudio.WriteTone(Path.Combine(_dir, "end.wav"), 0.6));
        output.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

        output.Seek(TimeSpan.Zero); // what the player does when the last song ends with repeat off
        await Task.Delay(400);

        Assert.True(output.Position < TimeSpan.FromMilliseconds(100), $"played on to {output.Position}");
    }

    [Fact]
    public async Task Reports_position_while_playing_and_seeks()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Open(TestAudio.WriteTone(Path.Combine(_dir, "long.wav"), 3));
        output.Play();
        await WaitUntil(() => output.Position > TimeSpan.FromMilliseconds(200));

        output.Seek(TimeSpan.FromSeconds(2));
        await WaitUntil(() => output.Position >= TimeSpan.FromSeconds(2));

        Assert.InRange(output.Duration.TotalSeconds, 2.9, 3.1);
    }

    [Fact]
    public async Task Pause_stops_the_clock()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Open(TestAudio.WriteTone(Path.Combine(_dir, "p.wav"), 3));
        output.Play();
        await WaitUntil(() => output.Position > TimeSpan.FromMilliseconds(200));

        output.Pause();
        await Task.Delay(200);
        var paused = output.Position;
        await Task.Delay(400);

        Assert.True(output.Position - paused < TimeSpan.FromMilliseconds(50), $"moved from {paused} to {output.Position}");
    }

    [Fact]
    public async Task A_seek_right_after_Open_is_kept_while_paused_and_played_from()
    {
        // "Resume where you left off" seeks straight after Open, before playbin has prerolled.
        using var output = new GstAudioOutput(audioSink: "fakesink sync=true");
        output.Open(TestAudio.WriteTone(Path.Combine(_dir, "resume.wav"), 3));
        output.Seek(TimeSpan.FromSeconds(2));
        await Task.Delay(500);
        Assert.InRange(output.Position.TotalSeconds, 1.9, 2.1);

        output.Play();
        await Task.Delay(200);
        Assert.True(output.Position >= TimeSpan.FromSeconds(2), $"played from {output.Position}");
    }

    [Fact]
    public async Task A_file_that_is_not_audio_fails_with_a_message()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink");
        var failed = new TaskCompletionSource<string>();
        output.Failed += (_, e) => failed.TrySetResult(e.Message);
        var path = Path.Combine(_dir, "broken.m4a");
        File.WriteAllText(path, "this is not audio");

        output.Open(path);
        output.Play();

        Assert.False(string.IsNullOrWhiteSpace(await failed.Task.WaitAsync(TimeSpan.FromSeconds(10))));
    }

    [Fact]
    public async Task A_missing_file_fails()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink");
        var failed = new TaskCompletionSource<string>();
        output.Failed += (_, e) => failed.TrySetResult(e.Message);

        output.Open(Path.Combine(_dir, "gone.opus"));
        output.Play();

        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Volume_is_kept_between_0_and_1()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink");
        output.Volume = 0.25;
        Assert.Equal(0.25, output.Volume, 3);
        output.Volume = 3;
        Assert.Equal(1, output.Volume, 3);
        output.Volume = -1;
        Assert.Equal(0, output.Volume, 3);
    }

    [Fact]
    public void Nothing_open_has_no_position()
    {
        using var output = new GstAudioOutput(audioSink: "fakesink");
        Assert.Equal(TimeSpan.Zero, output.Position);
        Assert.Equal(TimeSpan.Zero, output.Duration);
        output.Play();   // no file: does nothing, does not throw
        output.Pause();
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
