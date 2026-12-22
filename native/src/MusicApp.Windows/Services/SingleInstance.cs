using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Windows.AppLifecycle;

namespace MusicApp.WinUI.Services;

/// <summary>
/// One MusicApp per data folder: a second launch hands its activation to the running app (which brings
/// its window to the front) and exits. Keyed by data folder so UI tests with their own folder can run
/// next to the user's app.
/// </summary>
internal static partial class SingleInstance
{
    /// <summary>Returns true when another instance owns this data folder; this process should then exit.</summary>
    public static bool RedirectIfAlreadyRunning(string dataDirectory)
    {
        var key = KeyFor(dataDirectory);
        var main = AppInstance.FindOrRegisterForKey(key);
        if (main.IsCurrent) return false;

        CrashLog.Info($"MusicApp is already running (pid {main.ProcessId}); bringing it to the front");
        AllowSetForegroundWindow(main.ProcessId);
        var args = AppInstance.GetCurrent().GetActivatedEventArgs();

        // RedirectActivationToAsync must not block this STA thread without pumping (COM would deadlock),
        // so it runs on the thread pool while this thread waits in CoWaitForMultipleObjects.
        using var done = new ManualResetEvent(false);
        _ = Task.Run(() =>
        {
            try
            {
                main.RedirectActivationToAsync(args).AsTask().Wait(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex)
            {
                CrashLog.Error("Could not hand over to the running MusicApp", ex);
            }
            finally
            {
                done.Set();
            }
        });
        _ = CoWaitForMultipleObjects(0, 15_000, 1, [done.SafeWaitHandle.DangerousGetHandle()], out _);

        try
        {
            using var process = Process.GetProcessById((int)main.ProcessId);
            if (process.MainWindowHandle != 0) SetForegroundWindow(process.MainWindowHandle);
        }
        catch (Exception)
        {
            // The other instance just exited; nothing to bring forward.
        }
        return true;
    }

    private static string KeyFor(string dataDirectory)
    {
        var normalized = Path.GetFullPath(dataDirectory).TrimEnd('\\').ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
        return $"CrazyMan28.MusicApp.{hash}";
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoWaitForMultipleObjects(uint dwFlags, uint dwMilliseconds, uint nHandles, [In] nint[] pHandles, out uint dwIndex);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint dwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);
}
