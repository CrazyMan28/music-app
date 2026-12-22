using MusicApp.Core.Ai;
using MusicApp.Core.Online;
using MusicApp.Core.Settings;

namespace MusicApp.Presentation.Tests.Fakes;

internal sealed class FakeAi : IAiAssistant
{
    public AiReadiness Ready { get; set; } = AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral);
    public AiReadiness ChatReady { get; set; } = AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral);
    public List<string> Calls { get; } = [];
    public Func<string, Task<AiResult<NameThatSongResult>>> NameThatSong { get; set; } =
        _ => Task.FromResult(AiResult<NameThatSongResult>.Failure("not set"));
    public Func<string, Task<AiResult<AiRecommendations>>> Recommend { get; set; } =
        _ => Task.FromResult(AiResult<AiRecommendations>.Failure("not set"));
    public Dictionary<string, SearchResult?> Matches { get; } = [];

    public event EventHandler? ReadinessChanged;
    public void RaiseReadinessChanged() => ReadinessChanged?.Invoke(this, EventArgs.Empty);

    public AiReadiness Readiness() => Ready;
    public AiReadiness ChatReadiness() => ChatReady;
    public void SelectCloud(AiProvider provider) => Calls.Add($"SelectCloud({provider})");
    public void SelectOnDevice() => Calls.Add("SelectOnDevice");
    public void UseOnDeviceModel(string modelId) => Calls.Add($"Use({modelId})");
    public void SetApiKey(AiProvider provider, string? key) => Calls.Add($"SetApiKey({provider},{key ?? "null"})");
    public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) => Recommend(userText);
    public Task<AiResult<IReadOnlyList<SearchResult>>> FindCandidatesAsync(SongQuery query, int maxResults = AiAssistant.MaxCandidates, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AiResult<NameThatSongResult>> NameThatSongAsync(string description, CancellationToken ct = default) => NameThatSong(description);
    public Task<SearchResult?> FindMatchAsync(SongRecommendation recommendation, CancellationToken ct = default) =>
        Task.FromResult(Matches.GetValueOrDefault(recommendation.Key));
    public Task<IReadOnlyDictionary<string, SearchResult?>> FindMatchesAsync(IReadOnlyList<SongRecommendation> recommendations, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<string, SearchResult?>>(recommendations.ToDictionary(r => r.Key, r => Matches.GetValueOrDefault(r.Key)));
}

internal sealed class FakeCloudAi : ICloudAi
{
    public Queue<AiResult<ChatMessage>> ChatReplies { get; } = new();
    public List<(AiProvider Provider, string KeyOrUrl)> Tests { get; } = [];
    public AiResult<AiConnectionInfo> TestResult { get; set; } = AiResult<AiConnectionInfo>.Success(new AiConnectionInfo(["m1", "m2"]));
    public LocalServerDetection? Detection { get; set; }
    public TaskCompletionSource? ChatGate { get; set; }
    /// <summary>When set, ChatAsync and TestConnectionAsync throw this (e.g. a request that couldn't be built).</summary>
    public Func<Exception>? Throws { get; set; }

    public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) => throw new NotSupportedException();

    public async Task<AiResult<ChatMessage>> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool>? tools, CancellationToken ct = default)
    {
        if (ChatGate is { } gate) await gate.Task.WaitAsync(ct);
        if (Throws is { } chatThrows) throw chatThrows();
        return ChatReplies.Count > 0 ? ChatReplies.Dequeue() : AiResult<ChatMessage>.Success(new ChatMessage("assistant", "ok"));
    }

    public Task<AiResult<AiConnectionInfo>> TestConnectionAsync(AiProvider provider, string keyOrUrl, CancellationToken ct = default)
    {
        Tests.Add((provider, keyOrUrl));
        if (Throws is { } testThrows) throw testThrows();
        return Task.FromResult(TestResult);
    }

    public Task<LocalServerDetection?> DetectLocalServerAsync(CancellationToken ct = default) => Task.FromResult(Detection);
}

internal sealed class FakeSecrets : ISecretStore
{
    public Dictionary<string, string> Values { get; } = [];
    public string? Get(string name) => Values.GetValueOrDefault(name);
    public void Set(string name, string? value)
    {
        if (value is null) Values.Remove(name);
        else Values[name] = value;
    }
}

/// <summary>A UI thread you run by hand: posted work waits until <see cref="RunAll"/>.</summary>
internal sealed class QueueDispatcher : IUiDispatcher
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();
    public void Post(Action action) => _queue.Enqueue(action);

    public void RunAll()
    {
        while (_queue.TryDequeue(out var action)) action();
    }
}

internal static class UiDraining
{
    /// <summary>Runs the posted UI work until the task finishes (as the real UI thread would), then returns its result.</summary>
    public static async Task DrainingUi(this Task task, QueueDispatcher ui)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            ui.RunAll();
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("The task never finished");
            await Task.Delay(1);
        }
        ui.RunAll();
        await task;
    }

    /// <summary>Runs posted UI work until the condition holds.</summary>
    public static async Task Until(this QueueDispatcher ui, Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            ui.RunAll();
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("The condition never held");
            await Task.Delay(1);
        }
    }

    public static async Task<T> DrainingUi<T>(this Task<T> task, QueueDispatcher ui)
    {
        await ((Task)task).DrainingUi(ui);
        return await task;
    }
}
