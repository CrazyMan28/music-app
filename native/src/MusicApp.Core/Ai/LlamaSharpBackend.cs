using System.Diagnostics;
using LLama;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;

namespace MusicApp.Core.Ai;

/// <summary>
/// llama.cpp through LLamaSharp and LLamaSharp.Backend.Cpu, whose native libraries cover Windows x64 and Linux x64
/// (picked by CPU feature level at load time). CPU only, as in the old app: the bundled build has no GPU support,
/// so no GPU layers are promised.
/// </summary>
public sealed class LlamaSharpBackend(int? threads = null) : ILlamaBackend
{
    private static readonly Lock PrepareGate = new();
    private static bool _prepared;

    private readonly int _threads = threads ?? Math.Clamp(Environment.ProcessorCount - 1, 1, 8);

    public ILlamaSession Load(string path, int contextTokens)
    {
        Prepare();
        var parameters = new ModelParams(path)
        {
            ContextSize = (uint)contextTokens,
            GpuLayerCount = 0,
            Threads = _threads,
        };
        try
        {
            return new Session(LLamaWeights.LoadFromFile(parameters), parameters);
        }
        catch (Exception e) when (IsNativeLibraryFailure(e))
        {
            throw new LlamaNativeLibraryException(Innermost(e).Message, e);
        }
    }

    /// <summary>Keeps llama.cpp's own chatter out of the console; real failures still throw.</summary>
    private static void Prepare()
    {
        lock (PrepareGate)
        {
            if (_prepared) return;
            _prepared = true;
            try
            {
                NativeLibraryConfig.All.WithLogCallback((level, message) =>
                {
                    if (level == LLamaLogLevel.Error) Trace.WriteLine($"llama.cpp: {message.Trim()}");
                });
            }
            catch (InvalidOperationException)
            {
                // The native library was already loaded by someone else; its default logging stays.
            }
        }
    }

    private static bool IsNativeLibraryFailure(Exception e) =>
        Innermost(e) is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
        || e is TypeInitializationException
        || e is RuntimeError && e.Message.Contains("native library", StringComparison.OrdinalIgnoreCase);

    private static Exception Innermost(Exception e)
    {
        while (e.InnerException is { } inner) e = inner;
        return e;
    }

    private sealed class Session(LLamaWeights weights, ModelParams parameters) : ILlamaSession
    {
        // One executor per loaded model: creating one allocates (and frees) a whole context, so a new one per
        // question cost an extra context each time. It stays stateless: every InferAsync starts from an empty
        // context, so earlier answers never leak into the next. Sessions run one answer at a time.
        private StatelessExecutor? _executor;

        public async Task GenerateAsync(LlamaRequest request, Action<string> onToken, CancellationToken ct)
        {
            var executor = _executor ??= new StatelessExecutor(weights, parameters) { ApplyTemplate = false };
            using var sampling = new DefaultSamplingPipeline { Temperature = request.Temperature, TopK = request.TopK };
            var inference = new InferenceParams
            {
                MaxTokens = request.MaxTokens,
                AntiPrompts = [.. request.Stop],
                SamplingPipeline = sampling,
            };
            await foreach (var text in executor.InferAsync(request.Prompt, inference, ct).ConfigureAwait(false))
            {
                onToken(text);
            }
        }

        public void Dispose() => weights.Dispose();
    }
}
