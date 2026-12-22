using MusicApp.Core.Settings;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Settings kept in memory. Thread-safe; raises Changed after every update, like the real store.</summary>
public sealed class FakeSettingsStore(AppSettings? initial = null) : ISettingsStore
{
    private readonly Lock _gate = new();
    private AppSettings _current = initial ?? new AppSettings();

    public event EventHandler<AppSettings>? Changed;
    public int Updates { get; private set; }

    public AppSettings Current { get { lock (_gate) return _current; } }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings now;
        lock (_gate)
        {
            _current = change(_current);
            Updates++;
            now = _current;
        }
        Changed?.Invoke(this, now);
    }
}
