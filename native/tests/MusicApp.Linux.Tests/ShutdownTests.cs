using MusicApp.Linux.App;

namespace MusicApp.Linux.Tests;

public sealed class ShutdownTests
{
    private sealed class Engine : IAsyncDisposable
    {
        public int Disposals;
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Part : IDisposable
    {
        public int Disposals;
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }

    [Fact]
    public void Quitting_while_the_engine_is_still_starting_waits_for_it_and_closes_it()
    {
        var engine = new Engine();
        var starting = Task.Run(async () => { await Task.Delay(200); return engine; });
        var audio = new Part();

        Assert.True(Shutdown.Close(starting, [audio], TimeSpan.FromSeconds(5)));

        Assert.Equal(1, engine.Disposals);
        Assert.Equal(0, audio.Disposals); // the engine owns it once started: disposed by it, not twice
    }

    [Fact]
    public void A_started_engine_closes_the_platform_parts_itself()
    {
        var engine = new Engine();
        var audio = new Part();
        Assert.True(Shutdown.Close(Task.FromResult(engine), [audio], TimeSpan.FromSeconds(5)));
        Assert.Equal(1, engine.Disposals);
        Assert.Equal(0, audio.Disposals);
    }

    [Fact]
    public void An_engine_that_failed_to_start_leaves_the_platform_parts_to_close_here()
    {
        var audio = new Part();
        var media = new Part();
        var failed = Task.FromException<Engine>(new IOException("disk full"));
        Assert.True(Shutdown.Close(failed, [audio, media, null], TimeSpan.FromSeconds(5)));
        Assert.Equal(1, audio.Disposals);
        Assert.Equal(1, media.Disposals);
    }

    [Fact]
    public void Nothing_started_closes_the_platform_parts()
    {
        var audio = new Part();
        Assert.True(Shutdown.Close<Engine>(null, [audio], TimeSpan.FromSeconds(5)));
        Assert.Equal(1, audio.Disposals);
    }
}
