using System.Text.RegularExpressions;

namespace MusicApp.Core.Online;

/// <summary>
/// Picks the audio stream to download, like the old app's <c>NewPipeStreamResolver</c>
/// (shared/src/jvmCommonMain/.../data/newpipe/NewPipeStreamResolver.kt): M4A/AAC first for codec
/// compatibility, else the highest bitrate; and when YouTube will not serve an upload (label/VEVO videos
/// often come back "This video is not available"), up to <see cref="MaxAlternates"/> other uploads of the
/// same song from a search.
/// </summary>
public sealed partial class YouTubeAudioResolver(IYouTubeClient youTube) : IAudioStreamResolver
{
    public const int MaxAlternates = 4;

    public async Task<ResolvedAudioStream> ResolveAsync(string videoId, string? fallbackTitle = null, string? fallbackArtist = null, CancellationToken ct = default)
    {
        AudioStreamUnavailableException primaryProblem;
        try
        {
            return await ResolveSingleAsync(videoId, ct).ConfigureAwait(false);
        }
        catch (AudioStreamUnavailableException e) when (!string.IsNullOrWhiteSpace(fallbackTitle))
        {
            primaryProblem = e;
        }

        var query = string.Join(" ", new[] { fallbackArtist, fallbackTitle }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var alternates = new List<string>();
        try
        {
            await foreach (var page in youTube.SearchVideoPagesAsync(query, ct).ConfigureAwait(false))
            {
                alternates.AddRange(page.Where(v => v.Id != videoId && IsSameSong(fallbackTitle!, v.Title)).Select(v => v.Id));
                break; // the first page is enough
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The fallback search failing leaves the original problem to report.
        }

        foreach (var alternate in alternates.Distinct().Take(MaxAlternates))
        {
            try
            {
                return await ResolveSingleAsync(alternate, ct).ConfigureAwait(false);
            }
            catch (AudioStreamUnavailableException)
            {
                // try the next upload
            }
        }
        throw primaryProblem;
    }

    private async Task<ResolvedAudioStream> ResolveSingleAsync(string videoId, CancellationToken ct)
    {
        IReadOnlyList<YouTubeAudioStream> streams;
        try
        {
            streams = await youTube.GetAudioStreamsAsync(videoId, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Usually YouTube-side: bot checks, age/region restrictions or cipher changes.
            throw new AudioStreamUnavailableException($"Couldn't resolve an audio stream: {e.Message}", e);
        }
        return PickBest(streams) ?? throw new AudioStreamUnavailableException("No audio stream available for this video.");
    }

    /// <summary>Prefer M4A/AAC for broad codec compatibility; fall back to the highest bitrate of anything else.</summary>
    public static ResolvedAudioStream? PickBest(IReadOnlyList<YouTubeAudioStream> streams)
    {
        if (streams.Count == 0) return null;
        var m4a = streams.Where(s => IsM4a(s.Container)).ToList();
        var best = (m4a.Count > 0 ? m4a : streams).MaxBy(s => s.BitsPerSecond)!;
        return new ResolvedAudioStream(best.Url, ExtensionFor(best.Container), best.BitsPerSecond, best.Size);
    }

    private static bool IsM4a(string container) => container.ToLowerInvariant() is "mp4" or "m4a";

    /// <summary>The old app's file extensions: m4a, webm, mp3, ogg, or "audio" for anything else.</summary>
    public static string ExtensionFor(string container) => container.ToLowerInvariant() switch
    {
        "mp4" or "m4a" => "m4a",
        "webm" => "webm",
        "mp3" => "mp3",
        "ogg" or "opus" => "ogg",
        _ => "audio",
    };

    /// <summary>True when <paramref name="candidateTitle"/> contains the core of <paramref name="wantedTitle"/> ("(Official Video)" etc. ignored).</summary>
    public static bool IsSameSong(string wantedTitle, string candidateTitle)
    {
        var wanted = NormalizeTitle(wantedTitle);
        return wanted.Length > 0 && NormalizeTitle(candidateTitle).Contains(wanted, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"[(\[][^)\]]*[)\]]")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NonWord();

    private static string NormalizeTitle(string title) =>
        NonWord().Replace(Bracketed().Replace(title.ToLowerInvariant(), " "), " ").Trim();
}
