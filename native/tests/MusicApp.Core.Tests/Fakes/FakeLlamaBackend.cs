using MusicApp.Core.Ai;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>A llama.cpp stand-in: records loads and prompts, answers with fixed tokens, can block until cancelled or fail.</summary>
public sealed class FakeLlamaBackend : ILlamaBackend
{
    private int _closed;
    public List<(string Path, int Context)> Loads { get; } = [];
    public List<LlamaRequest> Calls { get; } = [];
    public int Closed => Volatile.Read(ref _closed);
    public Exception? LoadError { get; set; }
    public Exception? GenerateError { get; set; }
    public IReadOnlyList<string> Tokens { get; set; } = ["{\"title\"", ":\"x\"}"];

    /// <summary>When true, generation waits until it is cancelled.</summary>
    public volatile bool Block;
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public volatile bool SawCancel;

    /// <summary>When set, Load waits for it (a slow load); <see cref="LoadStarted"/> completes as Load begins.</summary>
    public ManualResetEventSlim? LoadGate { get; set; }
    public TaskCompletionSource LoadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ILlamaSession Load(string path, int contextTokens)
    {
        LoadStarted.TrySetResult();
        LoadGate?.Wait();
        if (LoadError is { } e) throw e;
        lock (Loads) Loads.Add((path, contextTokens));
        return new Session(this);
    }

    private sealed class Session(FakeLlamaBackend owner) : ILlamaSession
    {
        public async Task GenerateAsync(LlamaRequest request, Action<string> onToken, CancellationToken ct)
        {
            if (owner.GenerateError is { } e) throw e;
            lock (owner.Calls) owner.Calls.Add(request);
            if (owner.Block)
            {
                owner.Started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    owner.SawCancel = true;
                    throw;
                }
            }
            foreach (var token in owner.Tokens) onToken(token);
        }

        public void Dispose() => Interlocked.Increment(ref owner._closed);
    }
}
