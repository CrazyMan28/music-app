using System.Text.RegularExpressions;
using MusicApp.Core.Ai;

namespace MusicApp.Presentation.Ai;

/// <summary>
/// What an AI page shows for an unexpected exception. A request that couldn't even be built (a header or address
/// the HTTP stack rejects) gets fixed words: the parsers' messages quote the value, and that value can be the
/// API key. Any other message is shown with keys and bearer tokens blanked out.
/// </summary>
public static partial class AiErrorText
{
    public const string RequestNotBuilt = "The request couldn't be made. Check the AI settings.";

    /// <param name="secrets">Keys the page knows of (typed or saved), blanked out wherever they appear.</param>
    public static string For(Exception ex, params string?[] secrets)
    {
        ArgumentNullException.ThrowIfNull(ex);
        if (ex is FormatException) // includes UriFormatException
        {
            return ex.Message == ApiKeyCharacters.Message || ex.Message.Contains("Bearer", StringComparison.OrdinalIgnoreCase)
                ? ApiKeyCharacters.Message
                : RequestNotBuilt;
        }
        return Scrub(ex.Message, secrets);
    }

    /// <summary><paramref name="text"/> with each of <paramref name="secrets"/> and any "Bearer …" token replaced by ***.</summary>
    public static string Scrub(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        foreach (var secret in secrets)
        {
            var trimmed = secret?.Trim();
            if (trimmed is { Length: >= 4 }) text = text.Replace(trimmed, "***", StringComparison.Ordinal);
        }
        return BearerToken().Replace(text, "Bearer ***");
    }

    [GeneratedRegex(@"Bearer\s+[^\s'""]+", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();
}
