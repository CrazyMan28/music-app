namespace MusicApp.Linux.App;

/// <summary>The app's exit sequence for the engine, kept out of the GTK code so it can be tested.</summary>
public static class Shutdown
{
    /// <summary>
    /// Waits for an engine that is still starting, then disposes it, which also disposes the audio output and
    /// media controls it was given. When it never started (or failed to), disposes <paramref name="platformParts"/>
    /// here instead. Runs on the thread pool: the caller (the GLib main thread) is blocked meanwhile.
    /// </summary>
    /// <returns>False when it took longer than <paramref name="wait"/> (the app quits anyway).</returns>
    public static bool Close<T>(Task<T>? starting, IReadOnlyList<IDisposable?> platformParts, TimeSpan wait) where T : class, IAsyncDisposable
    {
        var closing = Task.Run(async () =>
        {
            T? core = null;
            if (starting is not null)
            {
                try
                {
                    core = await starting.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // It failed to start; the window has shown that.
                }
            }
            if (core is not null)
            {
                await core.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                foreach (var part in platformParts) part?.Dispose();
            }
        });
        return closing.Wait(wait);
    }
}
