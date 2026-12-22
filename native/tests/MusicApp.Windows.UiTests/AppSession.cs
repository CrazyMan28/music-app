using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace MusicApp.Windows.UiTests;

/// <summary>
/// The published MusicApp.exe, started once for all tests with MUSICAPP_DATA_DIR pointing at a
/// <see cref="SeededLibrary"/>, so it never touches the real library of the machine it runs on.
/// </summary>
public sealed class AppSession : IDisposable
{
    public static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

    private readonly Application? _app;
    private readonly UIA3Automation? _automation;

    public AppSession()
    {
        if (!OperatingSystem.IsWindows()) return;

        Library = new SeededLibrary();
        var exe = FindExe();
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        start.Environment["MUSICAPP_DATA_DIR"] = Library.DataDirectory;

        _automation = new UIA3Automation();
        _app = Application.Launch(start);
        Window = _app.GetMainWindow(_automation, StartupTimeout)
                 ?? throw new InvalidOperationException("MusicApp's window did not appear");
        Window.SetForeground();
    }

    public SeededLibrary? Library { get; }
    public Window Window { get; } = null!;

    public AutomationElement? Find(string automationId) =>
        Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));

    /// <summary>Polls (every 5 ms) until the element is on screen.</summary>
    public AutomationElement WaitFor(string automationId, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var element = Find(automationId);
            if (element is not null && !IsOffscreen(element)) return element;
            if (clock.Elapsed > timeout) throw new TimeoutException($"'{automationId}' did not appear within {timeout.TotalMilliseconds:0} ms");
            Thread.Sleep(5);
        }
    }

    /// <summary>Selects a navigation pane entry the way a click would, without moving the mouse.</summary>
    public void Navigate(string navItemAutomationId)
    {
        var item = WaitFor(navItemAutomationId, TimeSpan.FromSeconds(10));
        if (item.Patterns.SelectionItem.TryGetPattern(out var selection)) selection.Select();
        else if (item.Patterns.Invoke.TryGetPattern(out var invoke)) invoke.Invoke();
        else item.Click();
    }

    private static bool IsOffscreen(AutomationElement element)
    {
        try
        {
            return element.Properties.IsOffscreen.ValueOrDefault;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string FindExe()
    {
        var overridden = Environment.GetEnvironmentVariable("MUSICAPP_UI_TEST_EXE");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return File.Exists(overridden) ? overridden : throw new FileNotFoundException("MUSICAPP_UI_TEST_EXE does not exist", overridden);
        }
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "artifacts", "publish", "MusicApp.Windows", "MusicApp.exe");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(
            "Published MusicApp.exe not found. Run native/packaging/windows/build.ps1 -SkipInstaller first, or set MUSICAPP_UI_TEST_EXE.");
    }

    public void Dispose()
    {
        try
        {
            if (_app is { HasExited: false })
            {
                // The window's X: MusicApp shuts its engine down and exits by itself.
                _app.Close();
                using var process = Process.GetProcessById(_app.ProcessId);
                if (!process.WaitForExit(10_000)) process.Kill(entireProcessTree: true);
            }
        }
        catch (ArgumentException)
        {
            // Already exited.
        }
        finally
        {
            _app?.Dispose();
            _automation?.Dispose();
            Library?.Dispose();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class AppCollection : ICollectionFixture<AppSession>
{
    public const string Name = "MusicApp";
}
