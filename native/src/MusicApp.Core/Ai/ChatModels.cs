using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MusicApp.Core.Ai;

/// <summary>One OpenAI-style chat message (MistralModels.kt <c>ChatMessage</c>). Null fields are left out of requests.</summary>
public sealed record ChatMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string? Content = null,
    [property: JsonPropertyName("tool_calls")] IReadOnlyList<ToolCall>? ToolCalls = null,
    [property: JsonPropertyName("tool_call_id")] string? ToolCallId = null,
    [property: JsonPropertyName("name")] string? Name = null);

public sealed record ToolCall(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("function")] ToolFunctionCall Function);

/// <param name="Arguments">The arguments as a JSON text, as the API sends them.</param>
public sealed record ToolFunctionCall(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("arguments")] string Arguments);

public sealed record ChatTool(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("function")] ChatToolFunction Function);

public sealed record ChatToolFunction(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("parameters")] JsonObject Parameters);

/// <summary>What a successful connection test found.</summary>
/// <param name="Models">Usable model ids, in the order the picker should show them.</param>
/// <param name="FreeModelCount">How many of <paramref name="Models"/> cost nothing (OpenRouter only; they come first).</param>
public sealed record AiConnectionInfo(IReadOnlyList<string> Models, int? FreeModelCount = null);

/// <summary>A local OpenAI-compatible server found on this computer.</summary>
public sealed record LocalServerDetection(string BaseUrl, LocalServerKind Kind, IReadOnlyList<string> Models);
