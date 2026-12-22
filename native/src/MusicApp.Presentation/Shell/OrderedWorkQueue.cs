namespace MusicApp.Presentation.Shell;

/// <summary>
/// Runs posted work on the thread pool one item at a time, in the order it was posted: OS notifications
/// (audio devices) must not be handled out of order, and the OS thread that posts must not wait for them.
/// A failing item goes to <paramref name="onError"/> and the rest still run. Nothing runs after <see cref="Dispose"/>.
/// </summary>
public sealed class OrderedWorkQueue(Action<Exception> onError) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Queue<Action> _items = new();
    private bool _draining;
    private bool _disposed;

    public void Post(Action work)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _items.Enqueue(work);
            if (_draining) return;
            _draining = true;
        }
        ThreadPool.QueueUserWorkItem(_ => Drain());
    }

    private void Drain()
    {
        while (true)
        {
            Action work;
            lock (_gate)
            {
                if (_disposed || _items.Count == 0)
                {
                    _items.Clear();
                    _draining = false;
                    return;
                }
                work = _items.Dequeue();
            }
            try
            {
                work();
            }
#pragma warning disable CA1031 // one bad notification must not stop the ones after it
            catch (Exception e)
            {
                onError(e);
            }
#pragma warning restore CA1031
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _items.Clear();
        }
    }
}
