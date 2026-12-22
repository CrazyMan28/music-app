using MusicApp.Core;

namespace MusicApp.Linux.Ui;

/// <summary>What every page gets: the engine, the window (for dialogs) and a way to show a toast or switch page.</summary>
public sealed class UiContext(CoreServices core, Adw.ApplicationWindow window, Action<string> toast, Action<string> navigate)
{
    public CoreServices Core { get; } = core;
    public Adw.ApplicationWindow Window { get; } = window;

    public void Toast(string message) => toast(message);

    /// <summary>Shows the page with this name (<c>library</c>, <c>search</c>, <c>ask</c>, <c>playlists</c>, <c>settings</c>, <c>ai-settings</c>).</summary>
    public void Navigate(string page) => navigate(page);

    /// <summary>Runs engine work off the UI thread; failures become a toast and a log line.</summary>
    public void Run(Func<Task> work, string failure) =>
        UiThread.Run(work, e => Toast($"{failure}: {e.Message}"));
}
