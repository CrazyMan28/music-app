using System.Text;

namespace MusicApp.Core.Ai;

/// <summary>A failure of the on-device AI, with a message meant for the user.</summary>
public sealed class LocalLlmException : Exception
{
    public LocalLlmException() { }
    public LocalLlmException(string message) : base(message) { }
    public LocalLlmException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>llama.cpp's native library (or one it needs) couldn't be loaded.</summary>
public sealed class LlamaNativeLibraryException : Exception
{
    public LlamaNativeLibraryException() { }
    public LlamaNativeLibraryException(string message) : base(message) { }
    public LlamaNativeLibraryException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>One answer to generate. <see cref="Prompt"/> is already in the model's chat format.</summary>
public sealed record LlamaRequest(string Prompt, int MaxTokens, float Temperature, int TopK, IReadOnlyList<string> Stop);

/// <summary>Loads GGUF models into a native inference engine; swappable so the engine logic is testable without one.</summary>
public interface ILlamaBackend
{
    /// <summary>Loads <paramref name="path"/> with room for <paramref name="contextTokens"/> (prompt + answer). Slow and memory hungry.</summary>
    ILlamaSession Load(string path, int contextTokens);
}

/// <summary>One loaded model. Not thread-safe: one generation at a time.</summary>
public interface ILlamaSession : IDisposable
{
    /// <summary>Writes an answer, passing each piece of text to <paramref name="onToken"/>, until a limit, a stop string, the end of the turn or cancellation.</summary>
    Task GenerateAsync(LlamaRequest request, Action<string> onToken, CancellationToken ct);
}

/// <summary>Runs a downloaded model on this computer.</summary>
public interface IOnDeviceAi
{
    Task<string> GenerateAsync(InstalledModel model, string system, string user, CancellationToken ct = default);

    /// <summary>
    /// Frees the model in <paramref name="filePath"/> before its file is deleted: an answer it is writing stops, and once
    /// it is unloaded the returned hold keeps any question from loading it again until the hold is disposed (after the
    /// delete). <paramref name="ct"/> stops waiting for a busy engine.
    /// </summary>
    Task<IDisposable> ReleaseAsync(string filePath, CancellationToken ct = default);

    /// <summary>Frees the loaded model soon (another one was picked).</summary>
    void Unload();
}

public sealed record OnDeviceAiOptions
{
    /// <summary>How long a model stays loaded after an answer. Default two minutes.</summary>
    public TimeSpan? IdleUnload { get; init; }

    /// <summary>Which help to give when the native engine can't start. Default: the current OS.</summary>
    public bool? IsWindows { get; init; }
}

/// <summary>
/// Runs GGUF models with llama.cpp (DesktopOnDeviceAiEngine.kt). The model is loaded on the first question (a few
/// seconds), kept warm for <see cref="OnDeviceAiOptions.IdleUnload"/> so follow-ups are quick, then freed so its RAM
/// isn't held while music plays. One answer at a time; cancelling the question stops the native loop within a token
/// and keeps the model loaded. <see cref="Dispose"/> never waits long on a running answer: it tells it to stop, frees
/// the model in the background and waits for that at most half a second.
/// </summary>
public sealed class OnDeviceAiEngine : IOnDeviceAi, IDisposable
{
    public const float Temperature = 0.7f;
    public const int TopK = 40;
    public const int MaxAnswerTokens = 1024;
    private static readonly TimeSpan DefaultIdleUnload = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CloseWait = TimeSpan.FromMilliseconds(500);

    private readonly ILlamaBackend _backend;
    private readonly TimeSpan _idleUnload;
    private readonly bool _isWindows;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _idle;
    private ILlamaSession? _session;
    private string? _loadedPath;
    private readonly Lock _holdsLock = new();
    private readonly Dictionary<string, int> _deleting = new(StringComparer.Ordinal);
    private (string Path, CancellationTokenSource Removed)? _running;

    public OnDeviceAiEngine(ILlamaBackend backend, OnDeviceAiOptions? options = null)
    {
        _backend = backend;
        _idleUnload = options?.IdleUnload ?? DefaultIdleUnload;
        _isWindows = options?.IsWindows ?? OperatingSystem.IsWindows();
    }

    /// <summary>The answer to <paramref name="user"/>, trimmed. Failures throw <see cref="LocalLlmException"/>.</summary>
    public async Task<string> GenerateAsync(InstalledModel model, string system, string user, CancellationToken ct = default)
    {
        ThrowIfClosing();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        using var removed = new CancellationTokenSource();
        try
        {
            ThrowIfClosing();
            CancelIdle();
            lock (_holdsLock)
            {
                if (_deleting.ContainsKey(model.FilePath)) throw new LocalLlmException($"{model.Name} is being deleted.");
                _running = (model.FilePath, removed);
            }
            try
            {
                var session = await LoadAsync(model).ConfigureAwait(false);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _closing.Token, removed.Token);
                var answer = new StringBuilder();
                var stops = model.Format.StopStrings();
                var request = new LlamaRequest(model.Format.Format(system, user), AnswerTokens(model), Temperature, TopK, stops);
                await session.GenerateAsync(request, token => answer.Append(token), linked.Token).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                ThrowIfClosing();
                ThrowIfRemoved(model, removed);
                return CutAtStop(answer.ToString(), stops).Trim();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && removed.IsCancellationRequested && !_closing.IsCancellationRequested)
            {
                ThrowIfRemoved(model, removed);
                throw;
            }
            catch (Exception e) when (e is OperationCanceledException or LocalLlmException)
            {
                throw;
            }
            catch (Exception e)
            {
                UnloadLocked();
                throw new LocalLlmException(DescribeGenerationFailure(model, e), e);
            }
            finally
            {
                ScheduleUnload();
            }
        }
        finally
        {
            lock (_holdsLock)
            {
                if (_running?.Removed == removed) _running = null;
            }
            _gate.Release();
        }
    }

    private static void ThrowIfRemoved(InstalledModel model, CancellationTokenSource removed)
    {
        if (removed.IsCancellationRequested) throw new LocalLlmException($"{model.Name} was removed, so it stopped answering.");
    }

    private async Task<ILlamaSession> LoadAsync(InstalledModel model)
    {
        if (_session is { } loaded && _loadedPath == model.FilePath) return loaded;
        UnloadLocked();
        if (!File.Exists(model.FilePath))
        {
            throw new LocalLlmException($"{model.Name} isn't downloaded any more. Download it again in On-device models.");
        }
        try
        {
            var session = await Task.Run(() => _backend.Load(model.FilePath, model.MaxTokens)).ConfigureAwait(false);
            _session = session;
            _loadedPath = model.FilePath;
            return session;
        }
        catch (Exception e)
        {
            throw new LocalLlmException(DescribeLoadFailure(model, e), e);
        }
    }

    private string DescribeLoadFailure(InstalledModel model, Exception e) => e switch
    {
        DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException or LlamaNativeLibraryException =>
            _isWindows
                ? "The on-device AI engine couldn't start on this PC. Install the Microsoft Visual C++ Redistributable (x64) from " +
                  "https://aka.ms/vs/17/release/vc_redist.x64.exe, then try again."
                : $"The on-device AI engine couldn't start: {(string.IsNullOrEmpty(e.Message) ? "native library missing" : e.Message)}. " +
                  "It needs the libgomp1 package (sudo apt install libgomp1, or dnf install libgomp).",
        OutOfMemoryException => $"Not enough free memory to load {model.Name}. Close some apps or pick a smaller model.",
        _ => $"Couldn't load {model.Name}. The file may be damaged or not a GGUF model - try deleting and downloading it again.",
    };

    private static string DescribeGenerationFailure(InstalledModel model, Exception e) => e switch
    {
        OutOfMemoryException => $"Your computer ran out of memory running {model.Name}. Try a smaller model.",
        _ => $"On-device model error: {(string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message)}",
    };

    /// <summary>Leaves the prompt (system + request, a few hundred tokens) room inside the context.</summary>
    private static int AnswerTokens(InstalledModel model) => Math.Clamp(model.MaxTokens / 2, 256, MaxAnswerTokens);

    /// <summary>The engine may hand back the stop text itself; the answer ends before it.</summary>
    private static string CutAtStop(string text, IReadOnlyList<string> stops)
    {
        var end = text.Length;
        foreach (var stop in stops)
        {
            var at = text.IndexOf(stop, StringComparison.Ordinal);
            if (at >= 0 && at < end) end = at;
        }
        return text[..end];
    }

    public void Unload() => _ = Task.Run(async () =>
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            UnloadLocked();
        }
        finally
        {
            _gate.Release();
        }
    });

    public async Task<IDisposable> ReleaseAsync(string filePath, CancellationToken ct = default)
    {
        var hold = new DeletingHold(this, filePath);
        lock (_holdsLock)
        {
            _deleting[filePath] = _deleting.GetValueOrDefault(filePath) + 1;
            if (_running is { } running && running.Path == filePath) running.Removed.Cancel();
        }
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            hold.Dispose();
            throw;
        }
        try
        {
            if (_loadedPath == filePath) UnloadLocked();
        }
        finally
        {
            _gate.Release();
        }
        return hold;
    }

    private void EndDeleting(string filePath)
    {
        lock (_holdsLock)
        {
            if (_deleting.GetValueOrDefault(filePath) <= 1) _deleting.Remove(filePath);
            else _deleting[filePath]--;
        }
    }

    private sealed class DeletingHold(OnDeviceAiEngine owner, string filePath) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.EndDeleting(filePath);
        }
    }

    private void UnloadLocked()
    {
        try
        {
            _session?.Dispose();
        }
        catch (Exception)
        {
            // Freeing native memory failed; nothing the user can do, and the process exit reclaims it.
        }
        _session = null;
        _loadedPath = null;
    }

    private void ScheduleUnload()
    {
        if (_closing.IsCancellationRequested) return;
        var idle = new CancellationTokenSource();
        Interlocked.Exchange(ref _idle, idle)?.Cancel();
        var token = idle.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_idleUnload, token).ConfigureAwait(false);
                await _gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (!token.IsCancellationRequested) UnloadLocked();
                }
                finally
                {
                    _gate.Release();
                }
            }
            catch (OperationCanceledException)
            {
                // A new question came in, or the engine closed.
            }
        }, CancellationToken.None);
    }

    private void CancelIdle() => Interlocked.Exchange(ref _idle, null)?.Cancel();

    private void ThrowIfClosing()
    {
        if (_closing.IsCancellationRequested) throw new OperationCanceledException("The on-device AI engine is shutting down.", _closing.Token);
    }

    /// <summary>Stops any answer, frees the model and stops the idle timer; returns within about half a second.</summary>
    public void Dispose()
    {
        if (_closing.IsCancellationRequested) return;
        _closing.Cancel();
        CancelIdle();
        // Wait on this thread, not a pool task: an idle engine (the usual case) frees its model before Dispose
        // returns however busy the machine is. A running answer was just told to stop; it gets half a second.
        if (_gate.Wait(CloseWait))
        {
            try
            {
                UnloadLocked();
            }
            finally
            {
                _gate.Release();
            }
            return;
        }
        // Still stopping: free the model once the answer lets go.
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                UnloadLocked();
            }
            finally
            {
                _gate.Release();
            }
        });
    }
}
