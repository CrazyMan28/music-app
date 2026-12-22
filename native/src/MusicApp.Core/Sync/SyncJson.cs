using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MusicApp.Core.Sync;

/// <summary>
/// JSON exactly as the Kotlin side writes it (kotlinx.serialization, <c>SyncJson</c>): compact, keys in
/// insertion order, strings escaped the kotlinx way (only <c>"</c>, <c>\</c> and control characters;
/// <c>\u001f</c> in lower-case hex). Byte-identical output matters because a record's fingerprint is
/// the SHA-256 of this text, and the old PC app left those fingerprints in the database.
/// </summary>
public static class SyncJson
{
    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowTrailingCommas = false, MaxDepth = 64 };

    /// <summary>Compact JSON, as <c>JsonElement.toString()</c> / <c>SyncJson.encodeToString</c> in Kotlin.</summary>
    public static string Print(JsonNode? node)
    {
        var sb = new StringBuilder();
        Write(sb, node);
        return sb.ToString();
    }

    /// <summary>RecordMapper.fingerprintOf: the first 16 bytes of SHA-256(Print(fields)), in hex.</summary>
    public static string Fingerprint(JsonObject fields)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Print(fields)));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    /// <summary>Lower-case hex SHA-256 of the UTF-8 bytes (HubStore.sha256Hex).</summary>
    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Parses a JSON object; <see cref="FormatException"/> for anything else.</summary>
    public static JsonObject ParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text, NodeOptions, DocumentOptions) as JsonObject ?? throw new FormatException("Expected a JSON object");
        }
        catch (JsonException e)
        {
            throw new FormatException("Invalid JSON", e);
        }
    }

    private static void Write(StringBuilder sb, JsonNode? node)
    {
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject o:
                sb.Append('{');
                var first = true;
                foreach (var (key, value) in o)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Quote(sb, key);
                    sb.Append(':');
                    Write(sb, value);
                }
                sb.Append('}');
                break;
            case JsonArray a:
                sb.Append('[');
                for (var i = 0; i < a.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Write(sb, a[i]);
                }
                sb.Append(']');
                break;
            case JsonValue v:
                switch (v.GetValueKind())
                {
                    case JsonValueKind.String:
                        Quote(sb, v.GetValue<string>());
                        break;
                    case JsonValueKind.Number:
                        // A number from the wire keeps its literal text, as kotlinx's JsonLiteral does.
                        sb.Append(v.TryGetValue<JsonElement>(out var e) ? e.GetRawText() : v.ToJsonString());
                        break;
                    case JsonValueKind.True:
                        sb.Append("true");
                        break;
                    case JsonValueKind.False:
                        sb.Append("false");
                        break;
                    default:
                        sb.Append("null");
                        break;
                }
                break;
        }
    }

    /// <summary>kotlinx printQuoted: escapes <c>"</c>, <c>\</c>, and U+0000..U+001F (short forms for \b \t \n \f \r).</summary>
    private static void Quote(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\f': sb.Append("\\f"); break;
                case '\r': sb.Append("\\r"); break;
                default:
                    if (c < 0x20) sb.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    // ---- reading fields (RecordMapper's JsonObject.string / long / int helpers) ----------------------

    /// <summary>The value when it is a JSON string, else null.</summary>
    public static string? GetString(this JsonObject o, string name) =>
        o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    /// <summary>A primitive's content as a long (a number, or a string holding one), else null. Like Kotlin's content.toLongOrNull().</summary>
    public static long? GetLong(this JsonObject o, string name) =>
        Content(o[name]) is { } s && long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l) ? l : null;

    public static int? GetInt(this JsonObject o, string name) =>
        Content(o[name]) is { } s && int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i) ? i : null;

    /// <summary>A primitive's content: the text of a string, the literal of a number or boolean; null for objects, arrays and null.</summary>
    private static string? Content(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        return v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.Number => v.TryGetValue<JsonElement>(out var e) ? e.GetRawText() : v.ToJsonString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    // ---- decoding helpers for the protocol messages --------------------------------------------------

    internal static string RequireString(JsonObject o, string name) =>
        o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : throw Missing(name);

    internal static string? OptionalString(JsonObject o, string name) =>
        o[name] switch
        {
            null => null,
            JsonValue v when v.GetValueKind() == JsonValueKind.Null => null,
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            _ => throw Missing(name),
        };

    internal static long RequireLong(JsonObject o, string name) => OptionalLong(o, name) ?? throw Missing(name);

    internal static long? OptionalLong(JsonObject o, string name)
    {
        if (o[name] is null) return null;
        if (o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<long>(out var l)) return l;
        if (o[name] is JsonValue n && n.GetValueKind() == JsonValueKind.Number &&
            long.TryParse(Content(n), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        throw Missing(name);
    }

    internal static bool OptionalBool(JsonObject o, string name, bool fallback) =>
        o[name] switch
        {
            null => fallback,
            JsonValue v when v.GetValueKind() == JsonValueKind.True => true,
            JsonValue v when v.GetValueKind() == JsonValueKind.False => false,
            _ => throw Missing(name),
        };

    internal static JsonObject? OptionalObject(JsonObject o, string name) =>
        o[name] switch
        {
            null => null,
            JsonObject obj => obj,
            JsonValue v when v.GetValueKind() == JsonValueKind.Null => null,
            _ => throw Missing(name),
        };

    internal static JsonArray RequireArray(JsonObject o, string name) => o[name] as JsonArray ?? throw Missing(name);

    internal static JsonArray? OptionalArray(JsonObject o, string name) =>
        o[name] switch { null => null, JsonArray a => a, _ => throw Missing(name) };

    private static FormatException Missing(string name) => new($"Field '{name}' is missing or has the wrong type");

    /// <summary>A deep copy, so a node can be placed into another tree.</summary>
    internal static JsonObject Clone(JsonObject o) => (JsonObject)o.DeepClone();
}
