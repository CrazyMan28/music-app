using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using MusicApp.WinUI.Services;

namespace MusicApp.WinUI;

/// <summary>
/// Entry point (the XAML-generated Main is off: DISABLE_XAML_GENERATED_MAIN). Starts the crash log,
/// hands over to an already running MusicApp if there is one, then starts the WinUI app.
/// </summary>
public static class Program
{
    [STAThread]
    private static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var paths = AppEnvironment.Paths;
        CrashLog.Install(paths.LogFile);

        if (SingleInstance.RedirectIfAlreadyRunning(paths.DataDirectory)) return 0;

        Application.Start(callback =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        CrashLog.Info("MusicApp closed");
        return 0;
    }
}
