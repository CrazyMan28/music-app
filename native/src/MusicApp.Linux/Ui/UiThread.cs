using MusicApp.Linux.App;

namespace MusicApp.Linux.Ui;

/// <summary>Runs code on the GTK main loop. Engine events arrive on any thread; widgets may only be touched here.</summary>
public static class UiThread
{
    public static void Post(Action action) =>
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT, () =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                AppLog.Error("Error in a UI update", e);
            }
            return false;
        });

    /// <summary>Calls <paramref name="tick"/> every <paramref name="intervalMs"/> until it returns false.</summary>
    public static uint Every(uint intervalMs, Func<bool> tick) =>
        GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, intervalMs, () =>
        {
            try
            {
                return tick();
            }
            catch (Exception e)
            {
                AppLog.Error("Error in a timer", e);
                return false;
            }
        });

    /// <summary>Runs a fire-and-forget task, logging its failure and showing <paramref name="onError"/> on the UI thread.</summary>
    public static async void Run(Func<Task> work, Action<Exception>? onError = null)
    {
        try
        {
            await work();
        }
        catch (Exception e)
        {
            AppLog.Error("Background work failed", e);
            if (onError is not null) Post(() => onError(e));
        }
    }
}
