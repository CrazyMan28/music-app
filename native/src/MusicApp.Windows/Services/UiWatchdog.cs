using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Logs when the UI thread stops answering (a hang shows up in the log instead of as a silent, frozen
/// window) and when it answers again. A background thread pings the UI thread once a second.
/// </summary>
internal sealed class UiWatchdog : IDisposable
{
    private static readonly TimeSpan HangThreshold = TimeSpan.FromSeconds(3);

    private readonly DispatcherQueue _queue;
    private readonly CancellationTokenSource _stop = new();
    private long _lastAnswerTicks = Stopwatch.GetTimestamp();

    public UiWatchdog(DispatcherQueue queue)
    {
        _queue = queue;
        var thread = new Thread(Run) { IsBackground = true, Name = "MusicApp UI watchdog" };
        thread.Start();
    }

    private void Run()
    {
        var hung = false;
        try
        {
            while (!_stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(1)))
            {
                _queue.TryEnqueue(DispatcherQueuePriority.Normal, () => Interlocked.Exchange(ref _lastAnswerTicks, Stopwatch.GetTimestamp()));
                var silent = Stopwatch.GetElapsedTime(Interlocked.Read(ref _lastAnswerTicks));
                if (!hung && silent > HangThreshold)
                {
                    hung = true;
                    CrashLog.Info($"UI thread has not responded for {silent.TotalSeconds:0} s");
                }
                else if (hung && silent < TimeSpan.FromSeconds(1.5))
                {
                    hung = false;
                    CrashLog.Info("UI thread responds again");
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Error("UI watchdog stopped", ex);
        }
    }

    public void Dispose()
    {
        try
        {
            _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
