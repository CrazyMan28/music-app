using System.Diagnostics;
using FlaUI.Core;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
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

    /// <summary>
    /// How often WaitFor looks again. Every look is a cross-process UI Automation search, so polling much
    /// faster only loads the app it is measuring.
    /// </summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(25);

    private int _diagnostics;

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

    /// <summary>The app's own log (CrashLog), which also records how long each screen switch took.</summary>
    public string? AppLogFile => Library is null ? null : Path.Combine(Library.DataDirectory, "logs", "musicapp.log");

    public AutomationElement? Find(string automationId) => Find(Window, automationId);

    private static AutomationElement? Find(AutomationElement root, string automationId) =>
        root.FindFirstDescendant(cf => cf.ByAutomationId(automationId));

    /// <summary>
    /// The navigation view (pane and the screen it shows). Searching under it rather than the whole window
    /// keeps each look small; falls back to the window if the app's tree has no such element.
    /// </summary>
    public AutomationElement ContentRoot => _contentRoot ??= Find(Window, "NavView") ?? Window;

    private AutomationElement? _contentRoot;

    /// <summary>Polls (every 25 ms) until the element is on screen. On timeout, saves what is on screen.</summary>
    public AutomationElement WaitFor(string automationId, TimeSpan timeout) => WaitFor(Window, automationId, timeout);

    /// <summary>Like <see cref="WaitFor(string, TimeSpan)"/>, searching only under <paramref name="root"/>.</summary>
    public AutomationElement WaitFor(AutomationElement root, string automationId, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var element = Find(root, automationId);
            if (element is not null && !IsOffscreen(element)) return element;
            // Pages keep their scroll position: an element scrolled out of view by an earlier test is brought back.
            if (element is not null && TryScrollIntoView(element) && !IsOffscreen(element)) return element;
            if (clock.Elapsed > timeout)
            {
                var found = element is null ? "not in the UI Automation tree" : "in the tree but off screen";
                throw new TimeoutException(
                    $"'{automationId}' did not appear within {timeout.TotalMilliseconds:0} ms ({found}).{Environment.NewLine}" +
                    SaveDiagnostics($"waitfor-{automationId}"));
            }
            Thread.Sleep(PollInterval);
        }
    }

    private static bool TryScrollIntoView(AutomationElement element)
    {
        try
        {
            if (element.Patterns.ScrollItem.IsSupported)
            {
                element.Patterns.ScrollItem.Pattern.ScrollIntoView();
                return true;
            }
            // Plain text has no ScrollItem: scroll the nearest scrollable ancestor back to the top.
            for (var parent = element.Parent; parent is not null; parent = parent.Parent)
            {
                if (!parent.Patterns.Scroll.IsSupported) continue;
                var scroll = parent.Patterns.Scroll.Pattern;
                if (!scroll.VerticallyScrollable.Value || scroll.VerticalScrollPercent.Value <= 0) return false;
                scroll.SetScrollPercent(-1, 0); // -1: leave the horizontal position as it is
                return true;
            }
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes a screenshot of the window and a dump of its UI Automation tree to MUSICAPP_UI_TEST_LOG_DIR
    /// (CI uploads that folder when a test fails), and returns a summary with the end of the app's log.
    /// Never throws.
    /// </summary>
    public string SaveDiagnostics(string label)
    {
        var report = new StringBuilder();
        try
        {
            report.AppendLine($"App process: {(_app is null ? "none" : _app.HasExited ? $"EXITED (code {_app.ExitCode})" : $"running, pid {_app.ProcessId}")}");
        }
        catch (Exception ex)
        {
            report.AppendLine($"App process: unknown ({ex.Message})");
        }

        var dir = Environment.GetEnvironmentVariable("MUSICAPP_UI_TEST_LOG_DIR");
        if (string.IsNullOrWhiteSpace(dir)) dir = Path.Combine(Path.GetTempPath(), "musicapp-ui-logs");
        var prefix = Path.Combine(dir, $"{Interlocked.Increment(ref _diagnostics):00}-{Sanitize(label)}");
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex)
        {
            report.AppendLine($"Could not create {dir}: {ex.Message}");
        }

        try
        {
            Capture.Element(Window).ToFile(prefix + ".png");
            report.AppendLine($"Screenshot: {prefix}.png");
        }
        catch (Exception ex)
        {
            report.AppendLine($"Screenshot failed: {ex.Message}");
            try
            {
                Capture.Screen().ToFile(prefix + "-screen.png");
                report.AppendLine($"Whole-screen screenshot: {prefix}-screen.png");
            }
            catch (Exception screen)
            {
                report.AppendLine($"Whole-screen screenshot failed: {screen.Message}");
            }
        }

        try
        {
            var tree = new StringBuilder();
            var count = 0;
            DumpTree(Window, 0, tree, ref count);
            // The app's other windows (the mini player) too.
            if (_app is not null && _automation is not null)
            {
                foreach (var other in _app.GetAllTopLevelWindows(_automation))
                {
                    if (other.Properties.NativeWindowHandle.ValueOrDefault == Window.Properties.NativeWindowHandle.ValueOrDefault) continue;
                    DumpTree(other, 0, tree, ref count);
                }
            }
            File.WriteAllText(prefix + "-uia-tree.txt", tree.ToString());
            report.AppendLine($"UI Automation tree ({count} elements): {prefix}-uia-tree.txt");
            // Also in the test output, so the CI log alone shows it.
            report.AppendLine(tree.Length > 12_000 ? tree.ToString(0, 12_000) + "... (truncated)" : tree.ToString());
        }
        catch (Exception ex)
        {
            report.AppendLine($"UI Automation tree dump failed: {ex.Message}");
        }

        report.AppendLine("End of the app's log:");
        report.AppendLine(string.Join(Environment.NewLine, ReadAppLog().TakeLast(40)));
        return report.ToString();
    }

    /// <summary>The app's log lines so far (empty if there is no log yet). Reads while the app writes.</summary>
    public IReadOnlyList<string> ReadAppLog()
    {
        var file = AppLogFile;
        if (file is null || !File.Exists(file)) return [];
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        }
        catch (IOException ex)
        {
            return [$"(could not read {file}: {ex.Message})"];
        }
    }

    private const int MaxDumpDepth = 8;
    private const int MaxDumpElements = 2000;

    private static void DumpTree(AutomationElement element, int depth, StringBuilder into, ref int count)
    {
        if (count >= MaxDumpElements) return;
        count++;
        string line;
        try
        {
            var p = element.Properties;
            line = $"{p.ControlType.ValueOrDefault} name=\"{p.Name.ValueOrDefault}\" id=\"{p.AutomationId.ValueOrDefault}\" " +
                   $"class=\"{p.ClassName.ValueOrDefault}\" offscreen={p.IsOffscreen.ValueOrDefault} rect={p.BoundingRectangle.ValueOrDefault}";
        }
        catch (Exception ex)
        {
            line = $"(unreadable: {ex.Message})";
        }
        into.Append(' ', depth * 2).AppendLine(line);
        if (depth >= MaxDumpDepth) return;
        AutomationElement[] children;
        try
        {
            children = element.FindAllChildren();
        }
        catch (Exception ex)
        {
            into.Append(' ', (depth + 1) * 2).AppendLine($"(children unreadable: {ex.Message})");
            return;
        }
        foreach (var child in children) DumpTree(child, depth + 1, into, ref count);
    }

    private static string Sanitize(string label) =>
        string.Concat(label.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    /// <summary>Polls until the element is in the UI Automation tree, on screen or scrolled out of view.</summary>
    public AutomationElement WaitForInTree(string automationId, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (Find(Window, automationId) is { } element) return element;
            if (clock.Elapsed > timeout)
            {
                throw new TimeoutException($"'{automationId}' is not in the UI Automation tree after {timeout.TotalMilliseconds:0} ms.{Environment.NewLine}" +
                    SaveDiagnostics($"tree-{automationId}"));
            }
            Thread.Sleep(PollInterval);
        }
    }

    /// <summary>
    /// Opens a collapsed SettingsExpander: WinUI only creates an expander's rows once it is opened, so they are
    /// not in the UI Automation tree before that.
    /// </summary>
    public void Expand(string expanderAutomationId, TimeSpan timeout)
    {
        var expander = WaitForInTree(expanderAutomationId, timeout);
        // Below the fold the expander is clipped (empty bounds) and ignores Expand: bring it on screen first.
        if (expander.Patterns.ScrollItem.IsSupported) expander.Patterns.ScrollItem.Pattern.ScrollIntoView();
        var inner = expander.FindFirstDescendant(cf => cf.ByClassName("Microsoft.UI.Xaml.Controls.Expander"));
        var clock = Stopwatch.StartNew();
        foreach (var target in new[] { inner, expander })
        {
            if (target is null) continue;
            if (target.Patterns.ScrollItem.IsSupported) target.Patterns.ScrollItem.Pattern.ScrollIntoView();
            if (!target.Patterns.ExpandCollapse.IsSupported) continue;
            var pattern = target.Patterns.ExpandCollapse.Pattern;
            if (pattern.ExpandCollapseState.Value != ExpandCollapseState.Expanded) pattern.Expand();
            while (clock.Elapsed < timeout && pattern.ExpandCollapseState.Value != ExpandCollapseState.Expanded) Thread.Sleep(PollInterval);
            if (pattern.ExpandCollapseState.Value == ExpandCollapseState.Expanded) return;
        }
        throw new InvalidOperationException($"'{expanderAutomationId}' did not open.{Environment.NewLine}{SaveDiagnostics($"expand-{expanderAutomationId}")}");
    }

    /// <summary>
    /// Polls every top-level window of the app for an element: a WinUI window's content sits in a child
    /// window that UI Automation does not always list under the top-level window found by title.
    /// </summary>
    public AutomationElement? WaitForInAnyWindow(string automationId, TimeSpan timeout)
    {
        if (_app is null || _automation is null) return null;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                foreach (var window in _app.GetAllTopLevelWindows(_automation))
                {
                    if (window.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is { } found) return found;
                }
                var desktop = _automation.GetDesktop();
                if (desktop.FindFirstChild(cf => cf.ByProcessId(_app.ProcessId).And(cf.ByName("MusicApp mini player"))) is { } mini &&
                    mini.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is { } inMini)
                {
                    return inMini;
                }
            }
            catch (Exception)
            {
                // The window list changed while it was read: look again.
            }
            if (clock.Elapsed > timeout) return null;
            Thread.Sleep(100);
        }
    }

    /// <summary>
    /// Presses a button-like element. A clickable SettingsCard reports the Invoke pattern but its peer can throw
    /// when asked (InvalidCastException in CI), so fall back to scrolling it into view and clicking it.
    /// </summary>
    public static void Press(AutomationElement element)
    {
        try
        {
            if (element.Patterns.Invoke.IsSupported)
            {
                element.Patterns.Invoke.Pattern.Invoke();
                return;
            }
        }
        catch (Exception e) when (e is InvalidCastException or System.Runtime.InteropServices.COMException)
        {
            // Fall through to a real click.
        }
        if (element.Patterns.ScrollItem.IsSupported) element.Patterns.ScrollItem.Pattern.ScrollIntoView();
        element.Click();
    }

    /// <summary>Polls for a descendant of <paramref name="root"/> (a just-opened window fills in its content a moment later).</summary>
    public static AutomationElement? WaitForDescendant(AutomationElement root, string automationId, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is { } found) return found;
            }
            catch (Exception)
            {
                // The tree changed while it was read: look again.
            }
            if (clock.Elapsed > timeout) return null;
            Thread.Sleep(100);
        }
    }

    /// <summary>Another top-level window of the app (the mini player), or null if none with that title shows within the timeout.</summary>
    public Window? WaitForTopLevelWindow(string title, TimeSpan timeout)
    {
        if (_app is null || _automation is null) return null;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            try
            {
                var window = _app.GetAllTopLevelWindows(_automation).FirstOrDefault(w => w.Title == title && !IsOffscreen(w));
                if (window is not null) return window;
            }
            catch (Exception)
            {
                // The window list changed while it was read: look again.
            }
            Thread.Sleep(100);
        }
        return null;
    }

    /// <summary>True once no visible top-level window has <paramref name="title"/>.</summary>
    public bool WaitForTopLevelWindowGone(string title, TimeSpan timeout)
    {
        if (_app is null || _automation is null) return true;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            try
            {
                if (!_app.GetAllTopLevelWindows(_automation).Any(w => w.Title == title && !IsOffscreen(w))) return true;
            }
            catch (Exception)
            {
            }
            Thread.Sleep(100);
        }
        return false;
    }

    /// <summary>Waits for a line of the app's log containing <paramref name="text"/>, written after <paramref name="skipLines"/>.</summary>
    public bool WaitForLog(string text, int skipLines, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            if (ReadAppLog().Skip(skipLines).Any(l => l.Contains(text, StringComparison.Ordinal))) return true;
            Thread.Sleep(50);
        }
        return false;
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
