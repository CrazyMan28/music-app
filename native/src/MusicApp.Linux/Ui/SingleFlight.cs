namespace MusicApp.Linux.Ui;

/// <summary>Runs one piece of async work at a time: a start while the last one is still running is skipped.</summary>
public sealed class SingleFlight
{
    private int _running;

    /// <summary>The started work, or null when the previous one has not finished.</summary>
    public Task? TryStart(Func<Task> work)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return null;
        return Run(work);
    }

    private async Task Run(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
