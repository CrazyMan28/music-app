using MusicApp.Core.Ai;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// Review fix 4: deleting a model stops its running answer, honours cancellation, and nothing reloads it meanwhile.
public sealed class ModelReleaseTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly FakeLlamaBackend _backend = new();
    private readonly InstalledModel _qwen;

    public ModelReleaseTests()
    {
        var path = Path.Combine(_dir.Path, "qwen.gguf");
        File.WriteAllText(path, "gguf");
        _qwen = new InstalledModel("qwen", "Model qwen", path, ChatFormat.ChatMl, 2048, Custom: false);
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Releasing_the_model_that_is_answering_stops_the_answer_and_frees_it_promptly()
    {
        using var engine = new OnDeviceAiEngine(_backend);
        _backend.Block = true;
        var answer = engine.GenerateAsync(_qwen, "s", "long");
        await _backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var hold = await engine.ReleaseAsync(_qwen.FilePath).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, _backend.Closed);
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => answer);
        Assert.Equal("Model qwen was removed, so it stopped answering.", e.Message);
    }

    [Fact]
    public async Task While_a_model_is_being_deleted_no_question_can_load_it()
    {
        using var engine = new OnDeviceAiEngine(_backend);
        var hold = await engine.ReleaseAsync(_qwen.FilePath);

        var e = await Assert.ThrowsAsync<LocalLlmException>(() => engine.GenerateAsync(_qwen, "s", "a"));
        Assert.Equal("Model qwen is being deleted.", e.Message);
        Assert.Empty(_backend.Loads);

        hold.Dispose();
        await engine.GenerateAsync(_qwen, "s", "a");
        Assert.Single(_backend.Loads);
    }

    [Fact]
    public async Task Releasing_honours_cancellation_while_the_engine_is_busy()
    {
        using var engine = new OnDeviceAiEngine(_backend);
        using var slowLoad = new ManualResetEventSlim();
        _backend.LoadGate = slowLoad;
        var answer = engine.GenerateAsync(_qwen, "s", "a");
        await _backend.LoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.ReleaseAsync(_qwen.FilePath, cts.Token).WaitAsync(TimeSpan.FromSeconds(5)));

        slowLoad.Set();
        await Assert.ThrowsAnyAsync<Exception>(() => answer);
        // The cancelled release left no hold behind.
        Assert.Equal("""{"title":"x"}""", await engine.GenerateAsync(_qwen, "s", "again"));
    }

    [Fact]
    public async Task Deleting_through_the_store_passes_cancellation_and_ends_the_hold_after_the_file_is_gone()
    {
        var models = Path.Combine(_dir.Path, "models");
        Directory.CreateDirectory(models);
        File.WriteAllText(Path.Combine(models, "a.gguf"), "gguf");
        var disposed = false;
        var holdSawFile = false;
        await using var store = new LocalModelStore(models, new FakeSettingsStore(), new ModelFileDownloader(new HttpClient(new FakeHttpHandler())),
            new LocalModelStoreOptions
            {
                ReleaseFile = async (path, ct) =>
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
                    holdSawFile = File.Exists(path);
                    return new Callback(() => disposed = !File.Exists(path));
                },
            });
        var model = store.Installed.Single();

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DeleteAsync(model, cancelled.Token));
        Assert.True(File.Exists(model.FilePath));

        Assert.True(await store.DeleteAsync(model));
        Assert.True(holdSawFile);
        Assert.True(disposed); // released only once the file was deleted
    }

    private sealed class Callback(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    [Fact]
    public async Task Disposing_an_idle_engine_frees_its_model_before_returning_even_when_the_thread_pool_is_busy()
    {
        // The flaky CoreServices test: Dispose handed the unload to a pool thread and waited only half a second for
        // it, so on a busy machine (a parallel test run) it returned with the model still loaded.
        var engine = new OnDeviceAiEngine(_backend);
        await engine.GenerateAsync(_qwen, "s", "a");
        using var release = new ManualResetEventSlim();
        var busy = Enumerable.Range(0, Environment.ProcessorCount * 8)
            .Select(_ => Task.Factory.StartNew(() => release.Wait(TimeSpan.FromSeconds(10)), CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default))
            .ToList();
        try
        {
            engine.Dispose();
            Assert.Equal(1, _backend.Closed);
        }
        finally
        {
            release.Set();
            await Task.WhenAll(busy);
        }
    }
}
