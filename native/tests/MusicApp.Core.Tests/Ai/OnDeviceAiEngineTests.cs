using MusicApp.Core.Ai;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// DesktopOnDeviceAiEngineTest.kt.
public sealed class OnDeviceAiEngineTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly FakeLlamaBackend _backend = new();
    private readonly InstalledModel _qwen;
    private readonly InstalledModel _phi;

    public OnDeviceAiEngineTests()
    {
        _qwen = Model("qwen", ChatFormat.ChatMl);
        _phi = Model("phi", ChatFormat.Phi);
    }

    public void Dispose() => _dir.Dispose();

    private InstalledModel Model(string id, ChatFormat format)
    {
        var path = Path.Combine(_dir.Path, id + ".gguf");
        File.WriteAllText(path, "gguf");
        return new InstalledModel(id, $"Model {id}", path, format, 2048, Custom: false);
    }

    private OnDeviceAiEngine Engine(TimeSpan? idle = null, bool isWindows = false) =>
        new(_backend, new OnDeviceAiOptions { IdleUnload = idle ?? TimeSpan.FromMinutes(1), IsWindows = isWindows });

    [Fact]
    public async Task Nothing_is_loaded_until_the_first_question()
    {
        using var engine = Engine();
        Assert.Empty(_backend.Loads);
        Assert.Equal("""{"title":"x"}""", await engine.GenerateAsync(_qwen, "sys", "hi"));
        Assert.Equal([(_qwen.FilePath, 2048)], _backend.Loads);
    }

    [Fact]
    public async Task The_prompt_uses_the_models_chat_format_and_stops_at_its_end_of_turn()
    {
        using var engine = Engine();
        await engine.GenerateAsync(_phi, "sys", "hi");
        var call = Assert.Single(_backend.Calls);
        Assert.Equal(ChatFormat.Phi.Format("sys", "hi"), call.Prompt);
        Assert.Equal(ChatFormat.Phi.StopStrings(), call.Stop);
        Assert.Equal(1024, call.MaxTokens); // half the context, at most 1024
        Assert.Equal(0.7f, call.Temperature);
        Assert.Equal(40, call.TopK);
    }

    [Fact]
    public async Task Answer_tokens_leave_room_for_the_prompt()
    {
        using var engine = Engine();
        await engine.GenerateAsync(_qwen with { MaxTokens = 4096 }, "s", "a");
        await engine.GenerateAsync(_qwen with { MaxTokens = 300 }, "s", "a");
        Assert.Equal([1024, 256], _backend.Calls.Select(c => c.MaxTokens));
    }

    [Fact]
    public async Task A_stop_string_echoed_by_the_engine_is_cut_off_and_the_answer_trimmed()
    {
        _backend.Tokens = ["  {\"a\":1}", "<|im_end|>", "junk"];
        using var engine = Engine();
        Assert.Equal("""{"a":1}""", await engine.GenerateAsync(_qwen, "s", "a"));
    }

    [Fact]
    public async Task The_loaded_model_is_reused_for_the_next_question()
    {
        using var engine = Engine();
        await engine.GenerateAsync(_qwen, "s", "a");
        await engine.GenerateAsync(_qwen, "s", "b");
        Assert.Single(_backend.Loads);
    }

    [Fact]
    public async Task Switching_models_frees_the_old_one()
    {
        using var engine = Engine();
        await engine.GenerateAsync(_qwen, "s", "a");
        await engine.GenerateAsync(_phi, "s", "b");
        Assert.Equal([_qwen.FilePath, _phi.FilePath], _backend.Loads.Select(l => l.Path));
        Assert.Equal(1, _backend.Closed);
    }

    [Fact]
    public async Task An_idle_model_is_freed_after_a_while_and_loaded_again_on_demand()
    {
        using var engine = Engine(idle: TimeSpan.FromMilliseconds(50));
        await engine.GenerateAsync(_qwen, "s", "a");
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_backend.Closed == 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.Equal(1, _backend.Closed);
        await engine.GenerateAsync(_qwen, "s", "b");
        Assert.Equal(2, _backend.Loads.Count);
    }

    [Fact]
    public async Task Disposing_the_engine_frees_the_model_and_refuses_new_questions()
    {
        var engine = Engine();
        await engine.GenerateAsync(_qwen, "s", "a");
        engine.Dispose();
        Assert.Equal(1, _backend.Closed);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.GenerateAsync(_qwen, "s", "a"));
    }

    [Fact]
    public async Task A_deleted_model_file_says_so()
    {
        File.Delete(_qwen.FilePath);
        using var engine = Engine();
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
        Assert.Equal("Model qwen isn't downloaded any more. Download it again in On-device models.", e.Message);
    }

    [Fact]
    public async Task A_missing_native_runtime_on_windows_points_at_the_visual_cpp_redistributable()
    {
        _backend.LoadError = new DllNotFoundException("llama.dll: The specified module could not be found.");
        using var engine = Engine(isWindows: true);
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
        Assert.Equal("The on-device AI engine couldn't start on this PC. Install the Microsoft Visual C++ Redistributable (x64) from " +
            "https://aka.ms/vs/17/release/vc_redist.x64.exe, then try again.", e.Message);
    }

    [Fact]
    public async Task A_missing_native_runtime_on_linux_names_the_library()
    {
        _backend.LoadError = new LlamaNativeLibraryException("libgomp.so.1: cannot open shared object file");
        using var engine = Engine(isWindows: false);
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
        Assert.Equal("The on-device AI engine couldn't start: libgomp.so.1: cannot open shared object file. " +
            "It needs the libgomp1 package (sudo apt install libgomp1, or dnf install libgomp).", e.Message);
    }

    [Fact]
    public async Task A_file_the_engine_cant_read_is_called_damaged()
    {
        _backend.LoadError = new InvalidOperationException("could not load model from given file path");
        using var engine = Engine();
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
        Assert.Equal("Couldn't load Model qwen. The file may be damaged or not a GGUF model - try deleting and downloading it again.", e.Message);
    }

    [Fact]
    public async Task Running_out_of_memory_suggests_a_smaller_model()
    {
        _backend.LoadError = new OutOfMemoryException();
        using (var engine = Engine())
        {
            var load = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
            Assert.Equal("Not enough free memory to load Model qwen. Close some apps or pick a smaller model.", load.Message);
        }
        _backend.LoadError = null;
        _backend.GenerateError = new OutOfMemoryException();
        using (var engine = Engine())
        {
            var run = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
            Assert.Equal("Your computer ran out of memory running Model qwen. Try a smaller model.", run.Message);
        }
        _backend.GenerateError = new InvalidOperationException("decode failed");
        using (var engine = Engine())
        {
            var other = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
            Assert.Equal("On-device model error: decode failed", other.Message);
        }
    }

    [Fact]
    public async Task Cancelling_the_question_stops_generating_and_the_model_stays_usable()
    {
        using var engine = Engine();
        _backend.Block = true;
        using var cts = new CancellationTokenSource();
        var answer = engine.GenerateAsync(_qwen, "s", "long answer", cts.Token);
        await _backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
        Assert.True(_backend.SawCancel);

        _backend.Block = false;
        Assert.Equal("""{"title":"x"}""", await engine.GenerateAsync(_qwen, "s", "next"));
        Assert.Single(_backend.Loads);
    }

    [Fact]
    public async Task Disposing_during_an_answer_returns_quickly_and_still_frees_the_model()
    {
        var engine = Engine();
        _backend.Block = true;
        var answer = engine.GenerateAsync(_qwen, "s", "long answer");
        await _backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        engine.Dispose();
        Assert.True(watch.ElapsedMilliseconds < 1000, "Dispose was blocked by the running generation");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
        Assert.True(_backend.SawCancel);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_backend.Closed == 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.Equal(1, _backend.Closed);
    }

    [Fact]
    public async Task Releasing_the_loaded_models_file_frees_it_before_returning()
    {
        using var engine = Engine();
        await engine.GenerateAsync(_qwen, "s", "a");
        await engine.ReleaseAsync(_phi.FilePath);
        Assert.Equal(0, _backend.Closed); // another model's file leaves the loaded one alone
        await engine.ReleaseAsync(_qwen.FilePath);
        Assert.Equal(1, _backend.Closed);
    }

    /// <summary>RealLlamaGenerationTest.kt: a real GGUF file through LLamaSharp, only with MUSICAPP_GGUF_MODEL set.</summary>
    [RealModelFact]
    public async Task A_real_model_answers_both_prompts_with_json_the_app_can_read()
    {
        var path = Environment.GetEnvironmentVariable(RealModelFactAttribute.Variable)!;
        var model = new InstalledModel("real", Path.GetFileNameWithoutExtension(path), Path.GetFullPath(path),
            ChatFormats.GuessFromFileName(path), 4096, Custom: true);
        using var engine = new OnDeviceAiEngine(new LlamaSharpBackend());

        var identify = await engine.GenerateAsync(model, AiPrompts.SongQuery.Trim(), "that 80s synth song by the weeknd, blinding something");
        var query = SongQueryParser.Parse(identify);
        Assert.NotNull(query);
        Assert.False(string.IsNullOrWhiteSpace(query.Title));

        var discover = await engine.GenerateAsync(model, AiPrompts.LocalDiscovery, "energetic songs for the gym");
        var recs = RecommendationParser.Parse(discover);
        Assert.NotNull(recs);
        Assert.NotEmpty(recs.Songs);
    }
}

/// <summary>Runs only when MUSICAPP_GGUF_MODEL names a .gguf file (e.g. the smallest catalog model); skipped otherwise.</summary>
public sealed class RealModelFactAttribute : FactAttribute
{
    public const string Variable = "MUSICAPP_GGUF_MODEL";

    public RealModelFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"Set {Variable} to a .gguf file to run a real generation.";
        }
    }
}
