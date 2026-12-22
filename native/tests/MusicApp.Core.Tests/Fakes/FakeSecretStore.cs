using MusicApp.Core.Settings;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Secrets kept in memory. Thread-safe; records which names were read.</summary>
public sealed class FakeSecretStore : ISecretStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _values = new();

    public List<string> Reads { get; } = [];

    public string? Get(string name)
    {
        lock (_gate)
        {
            Reads.Add(name);
            return _values.GetValueOrDefault(name);
        }
    }

    public void Set(string name, string? value)
    {
        lock (_gate)
        {
            if (value is null) _values.Remove(name);
            else _values[name] = value;
        }
    }
}
