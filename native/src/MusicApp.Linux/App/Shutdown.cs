namespace MusicApp.Linux.App;

/// <summary>The app's exit sequence for the engine, kept out of the GTK code so it can be tested.</summary>
public static class Shutdown
{
    /// <summary>Closes the engine and the platform parts it was given.</summary>
    /// <returns>False when it took longer than <paramref name="wait"/>.</returns>
    public static bool Close<T>(Task<T>? starting, IReadOnlyList<IDisposable?> platformParts, TimeSpan wait) where T : class, IAsyncDisposable
    {
        var done = true;
        if (starting is { IsCompletedSuccessfully: true })
        {
            var core = starting.Result;
            done = Task.Run(() => core.DisposeAsync().AsTask()).Wait(wait);
        }
        foreach (var part in platformParts) part?.Dispose();
        return done;
    }
}
