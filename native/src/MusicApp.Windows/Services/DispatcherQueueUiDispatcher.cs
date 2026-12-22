using Microsoft.UI.Dispatching;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Services;

/// <summary>Runs view-model updates on the window's UI thread.</summary>
internal sealed class DispatcherQueueUiDispatcher(DispatcherQueue queue) : IUiDispatcher
{
    public void Post(Action action)
    {
        if (queue.HasThreadAccess)
        {
            Run(action);
            return;
        }
        if (!queue.TryEnqueue(() => Run(action)))
        {
            CrashLog.Info("UI update dropped: the window is closing");
        }
    }

    private static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            CrashLog.Error("UI update failed", ex);
        }
    }
}
