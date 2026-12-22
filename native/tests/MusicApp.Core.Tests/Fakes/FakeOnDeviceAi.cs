using MusicApp.Core.Ai;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>An on-device engine that answers from a script and records the prompts; also the active-model source.</summary>
public sealed class FakeOnDeviceAi : IOnDeviceAi, IActiveModelSource
{
    public InstalledModel? ActiveModel { get; set; }
    public event EventHandler? Changed;
    public Func<string, string, string> Answer { get; set; } = (_, _) => "";
    public Exception? Error { get; set; }
    public List<(InstalledModel Model, string System, string User)> Calls { get; } = [];
    public List<string> Released { get; } = [];
    public int Unloads { get; private set; }

    public Task<string> GenerateAsync(InstalledModel model, string system, string user, CancellationToken ct = default)
    {
        Calls.Add((model, system, user));
        return Error is { } e ? Task.FromException<string>(e) : Task.FromResult(Answer(system, user));
    }

    public Task<IDisposable> ReleaseAsync(string filePath, CancellationToken ct = default)
    {
        Released.Add(filePath);
        return Task.FromResult<IDisposable>(new Hold());
    }

    private sealed class Hold : IDisposable
    {
        public void Dispose() { }
    }

    public void Unload() => Unloads++;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
