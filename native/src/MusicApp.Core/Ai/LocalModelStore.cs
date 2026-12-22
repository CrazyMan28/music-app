using MusicApp.Core.Platform;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

public enum ModelDownloadState { Queued, Running, Failed }

public sealed record ModelDownload(string Id, ModelDownloadState State, long Bytes = 0, long Total = 0, string? Error = null)
{
    public double? Fraction => Total > 0 ? Math.Clamp((double)Bytes / Total, 0, 1) : null;
}

/// <summary>Progress of copying a picked model file into the models folder.</summary>
public sealed record ModelImport(string Name, long Bytes, long Total);

public sealed record LocalModelStoreOptions
{
    public IReadOnlyList<LocalModelSpec>? Catalog { get; init; }
    public Func<long>? FreeSpace { get; init; }
    public Func<string, Task>? ReleaseFile { get; init; }
}

public sealed class LocalModelStore(string modelsDirectory, ISettingsStore settings, ModelFileDownloader downloader, LocalModelStoreOptions? options = null) : IAsyncDisposable
{
    public static string ModelsDirectoryFor(AppPaths paths) => throw new NotImplementedException();

    public event EventHandler? Changed;
    public IReadOnlyList<LocalModelSpec> Catalog => throw new NotImplementedException();
    public IReadOnlyList<InstalledModel> Installed => throw new NotImplementedException();
    public InstalledModel? ActiveModel => throw new NotImplementedException();
    public IReadOnlyDictionary<string, ModelDownload> Downloads => throw new NotImplementedException();
    public ModelImport? Import => throw new NotImplementedException();
    public void Refresh() => throw new NotImplementedException();
    public void SetActive(string? id) => throw new NotImplementedException();
    public void Download(LocalModelSpec spec) => throw new NotImplementedException();
    public string? DownloadFromUrl(string url) => throw new NotImplementedException();
    public void Cancel(string id) => throw new NotImplementedException();
    public void DismissFailure(string id) => throw new NotImplementedException();
    public Task<bool> DeleteAsync(InstalledModel model, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<string?> ImportFileAsync(string path, CancellationToken ct = default) => throw new NotImplementedException();
    public long StorageUsed() => throw new NotImplementedException();
    public long SizeOf(InstalledModel model) => throw new NotImplementedException();
    public Task WhenIdleAsync() => throw new NotImplementedException();
    public ValueTask DisposeAsync() => throw new NotImplementedException();
    internal object Unused => (modelsDirectory, settings, downloader, options, Changed);
}
