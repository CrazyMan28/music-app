namespace MusicApp.Presentation.Shell;

/// <summary>Red-phase stub.</summary>
public sealed class OrderedWorkQueue(Action<Exception> onError) : IDisposable
{
    public void Post(Action work) => ThreadPool.QueueUserWorkItem(_ =>
    {
        try { work(); } catch (Exception e) { onError(e); }
    });

    public void Dispose() { }
}
