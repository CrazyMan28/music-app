using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class SingleFlightTests
{
    [Fact]
    public async Task A_second_start_while_the_first_runs_is_skipped()
    {
        var flight = new SingleFlight();
        var gate = new TaskCompletionSource();
        var runs = 0;

        var first = flight.TryStart(async () => { runs++; await gate.Task; });
        var second = flight.TryStart(() => { runs++; return Task.CompletedTask; });

        Assert.NotNull(first);
        Assert.Null(second);
        gate.SetResult();
        await first!;
        Assert.NotNull(flight.TryStart(() => { runs++; return Task.CompletedTask; }));
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task A_failed_run_frees_it_too()
    {
        var flight = new SingleFlight();
        await Assert.ThrowsAsync<InvalidOperationException>(() => flight.TryStart(() => throw new InvalidOperationException())!);
        Assert.NotNull(flight.TryStart(() => Task.CompletedTask));
    }
}
