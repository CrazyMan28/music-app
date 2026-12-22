namespace MusicApp.Core.Ai;

/// <summary>Parses the "Name that song" JSON answer (MistralQueryParser.kt).</summary>
public static class SongQueryParser
{
    public static SongQuery? Parse(string raw) => throw new NotImplementedException();
}

/// <summary>Parses the Discover JSON answer (MistralRecommendationParser.kt).</summary>
public static class RecommendationParser
{
    public const int MaxSongs = 10;
    public static AiRecommendations? Parse(string raw) => throw new NotImplementedException();
}

public sealed record OpenRouterModel(string Id, bool Free, bool SupportsTools, bool SupportsJson);

/// <summary>Parses each provider's <c>GET /models</c> answer into the ids Settings offers (AiModelLists.kt).</summary>
public static class AiModelLists
{
    public static IReadOnlyList<string> ParseMistral(string body) => throw new NotImplementedException();
    public static IReadOnlyList<OpenRouterModel> ParseOpenRouter(string body) => throw new NotImplementedException();
    public static IReadOnlyList<string> ParseLocalServer(string body) => throw new NotImplementedException();
}
