using System.Diagnostics;

namespace MusicApp.Core.Tests.Support;

/// <summary>
/// A UI thread whose main loop is blocked: its <see cref="SynchronizationContext"/> accepts posts and never
/// runs them, like GLib's main loop while a shutdown handler waits on it.
/// </summary>
public static class BlockedUiThread
{
    private sealed class NeverPumpedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { /* the loop is blocked */ }
    }

    /// <summary>Runs <paramref name="start"/> on such a thread and waits for its task like a blocking shutdown would.</summary>
    /// <returns>Whether it completed within <paramref name="wait"/>, and how long that took.</returns>
    public static (bool Completed, TimeSpan Elapsed) Wait(Func<Task> start, TimeSpan wait)
    {
        var completed = false;
        var elapsed = TimeSpan.Zero;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new NeverPumpedContext());
            var clock = Stopwatch.StartNew();
            try
            {
                completed = start().Wait(wait);
            }
            catch (Exception e)
            {
                error = e;
            }
            elapsed = clock.Elapsed;
        });
        thread.Start();
        thread.Join();
        if (error is not null) throw new InvalidOperationException("The blocked-thread call failed.", error);
        return (completed, elapsed);
    }
}
