namespace MusicApp.Core.Ai;

/// <summary>A download that can't succeed as asked. <see cref="Retryable"/> is false when trying again won't help.</summary>
public sealed class ModelDownloadException : Exception
{
    public ModelDownloadException() { }
    public ModelDownloadException(string message) : base(message) { }
    public ModelDownloadException(string message, Exception inner) : base(message, inner) { }
    public ModelDownloadException(string message, bool retryable) : base(message) => Retryable = retryable;
    public bool Retryable { get; }
}

public class ModelFileDownloader(HttpClient http)
{
    public const string PartSuffix = ".part";

    public virtual Task DownloadAsync(string url, string target, long expectedBytes, string? sha256,
        Action<long, long>? onProgress = null, CancellationToken ct = default) => throw new NotImplementedException();

    public static string Describe(Exception e) => throw new NotImplementedException();

    internal HttpClient Http => http;
}
