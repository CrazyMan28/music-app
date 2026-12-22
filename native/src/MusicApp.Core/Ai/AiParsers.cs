using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MusicApp.Core.Ai;

/// <summary>Lenient JSON reading shared by the parsers (kotlinx <c>isLenient</c>, <c>contentOrNull</c>).</summary>
internal static class LenientJson
{
    private static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static JsonNode? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text, documentOptions: Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static JsonObject? ParseObject(string text) => Parse(text) as JsonObject;

    /// <summary>The text of a primitive (strings as they are, numbers and booleans as written); null for anything else.</summary>
    public static string? String(this JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue value) return null;
        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.ToJsonString(),
            _ => null,
        };
    }

    /// <summary>The outermost <c>{...}</c> of <paramref name="text"/>, for answers wrapped in prose.</summary>
    public static string? SliceOuterBraces(string text)
    {
        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    /// <summary>Strict parse first, then the outermost-braces slice.</summary>
    public static JsonObject? ParseObjectLeniently(string raw)
    {
        var text = raw.Trim();
        return ParseObject(text) ?? (SliceOuterBraces(text) is { } sliced ? ParseObject(sliced) : null);
    }
}

/// <summary>
/// Parses the "Name that song" JSON answer into a <see cref="SongQuery"/> (MistralQueryParser.kt): strict JSON
/// first, then the outermost {...} block if the model wrapped it in prose; a blank title is rejected.
/// </summary>
public static class SongQueryParser
{
    public static SongQuery? Parse(string raw)
    {
        var obj = LenientJson.ParseObjectLeniently(raw);
        if (obj is null) return null;

        var title = obj.String("title")?.Trim() ?? "";
        if (title.Length == 0) return null;
        var artist = obj.String("artist")?.Trim() ?? "";
        var searchQuery = obj.String("search_query")?.Trim() is { Length: > 0 } q ? q : SongQuery.JoinNonBlank(title, artist);
        var alternates = obj["alternates"] is { } node ? ParseAlternates(node).Take(3).ToList() : [];
        return new SongQuery(title, artist, alternates, searchQuery);
    }

    private static IEnumerable<SongAlternate> ParseAlternates(JsonNode node)
    {
        if (node is JsonValue value)
        {
            // The model returned a bare string instead of an array: one alternate.
            var text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>().Trim() : "";
            return text.Length == 0 ? [] : [new SongAlternate(text, "")];
        }
        if (node is not JsonArray array) return [];
        return array.OfType<JsonObject>()
            .Select(e => (Title: e.String("title")?.Trim() ?? "", Artist: e.String("artist")?.Trim() ?? ""))
            .Where(e => e.Title.Length > 0)
            .Select(e => new SongAlternate(e.Title, e.Artist));
    }
}

/// <summary>
/// Parses the Discover JSON (<c>{"summary": ..., "songs": [{title, artist, reason}]}</c>) with the same leniency
/// as <see cref="SongQueryParser"/> (MistralRecommendationParser.kt). Entries without a title are dropped,
/// duplicates collapsed, at most <see cref="MaxSongs"/> kept. An answer cut off mid-JSON (small on-device models
/// hit their token limit) keeps every complete song object that made it out.
/// </summary>
public static partial class RecommendationParser
{
    public const int MaxSongs = 10;

    public static AiRecommendations? Parse(string raw)
    {
        var text = raw.Trim();
        var obj = LenientJson.ParseObjectLeniently(text);
        if (obj is null) return Salvage(text);
        var songs = obj["songs"] ?? obj["recommendations"] ?? obj["tracks"];
        return Build(obj.String("summary"), (songs as JsonArray)?.Select(n => n as JsonObject) ?? []);
    }

    private static AiRecommendations? Salvage(string text)
    {
        var entries = SongObject().Matches(text).Select(m => LenientJson.ParseObject(m.Value)).ToList();
        string? summary = null;
        if (SummaryField().Match(text) is { Success: true } match)
        {
            var escaped = match.Groups[1].Value;
            summary = LenientJson.Parse($"\"{escaped}\"") is JsonValue v ? v.GetValue<string>() : escaped;
        }
        return Build(summary, entries);
    }

    private static AiRecommendations? Build(string? summary, IEnumerable<JsonObject?> entries)
    {
        var songs = entries.OfType<JsonObject>()
            .Select(e => new SongRecommendation(
                e.String("title")?.Trim() ?? "",
                e.String("artist")?.Trim() ?? "",
                (e.String("reason") ?? e.String("why"))?.Trim() ?? ""))
            .Where(s => s.Title.Length > 0)
            .DistinctBy(s => s.Key)
            .Take(MaxSongs)
            .ToList();
        return songs.Count == 0 ? null : new AiRecommendations(summary?.Trim() ?? "", songs);
    }

    [GeneratedRegex("""\{[^{}]*"title"[^{}]*\}""")]
    private static partial Regex SongObject();

    [GeneratedRegex(""""summary"\s*:\s*"((?:[^"\\]|\\.)*)"""")]
    private static partial Regex SummaryField();
}

/// <summary>An OpenRouter model: free ones are offered first, ranked by what the app uses (tools, then JSON mode).</summary>
public sealed record OpenRouterModel(string Id, bool Free, bool SupportsTools, bool SupportsJson);

/// <summary>Parses each provider's <c>GET /models</c> answer into the ids Settings offers (AiModelLists.kt).</summary>
public static class AiModelLists
{
    /// <summary>Mistral: chat-capable models only (no embeddings, moderation or OCR), sorted.</summary>
    public static IReadOnlyList<string> ParseMistral(string body) => Entries(body)
        .Select(obj => (Id: obj.String("id"), Chat: (obj["capabilities"] as JsonObject)?.String("completion_chat")))
        .Where(e => e.Id is not null && (e.Chat is null || e.Chat == "true"))
        .Select(e => e.Id!)
        .Where(id => !id.Contains("embed", StringComparison.Ordinal) && !id.Contains("moderation", StringComparison.Ordinal) && !id.Contains("ocr", StringComparison.Ordinal))
        .Distinct()
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// OpenRouter: text-output models with the free ones first. Free models are ranked by tool calling (library
    /// chat), then JSON mode, keeping OpenRouter's own order otherwise (newest first); paid models follow by id.
    /// </summary>
    public static IReadOnlyList<OpenRouterModel> ParseOpenRouter(string body)
    {
        var models = new List<OpenRouterModel>();
        foreach (var obj in Entries(body))
        {
            var id = obj.String("id");
            if (id is null) continue;
            var outputs = ((obj["architecture"] as JsonObject)?["output_modalities"] as JsonArray)?.Select(Text).ToList();
            if (outputs is not null && !outputs.Contains("text")) continue;
            var parameters = (obj["supported_parameters"] as JsonArray)?.Select(Text).ToList() ?? [];
            models.Add(new OpenRouterModel(id, IsFree(id, obj["pricing"] as JsonObject),
                parameters.Contains("tools"), parameters.Contains("response_format") || parameters.Contains("structured_outputs")));
        }
        models = models.DistinctBy(m => m.Id).ToList();
        var free = models.Where(m => m.Free).OrderByDescending(m => m.SupportsTools).ThenByDescending(m => m.SupportsJson); // stable
        var paid = models.Where(m => !m.Free).OrderBy(m => m.Id, StringComparer.Ordinal);
        return free.Concat(paid).ToList();
    }

    /// <summary>Ollama / LM Studio (<c>{"data":[{"id":...}]}</c>): every model except embedding models, in the server's order.</summary>
    public static IReadOnlyList<string> ParseLocalServer(string body) => Entries(body)
        .Select(o => o.String("id"))
        .OfType<string>()
        .Where(id => !id.Contains("embed", StringComparison.OrdinalIgnoreCase))
        .Distinct()
        .ToList();

    /// <summary>A ":free" variant, or one whose prompt and completion prices are both zero.</summary>
    private static bool IsFree(string id, JsonObject? pricing)
    {
        if (id.EndsWith(":free", StringComparison.Ordinal)) return true;
        if (pricing is null) return false;
        return Price(pricing, "prompt") is 0.0 && Price(pricing, "completion") is 0.0;
    }

    private static double? Price(JsonObject pricing, string key) =>
        pricing.String(key) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static IEnumerable<JsonObject> Entries(string body) =>
        (LenientJson.ParseObject(body)?["data"] as JsonArray)?.OfType<JsonObject>() ?? [];
}
