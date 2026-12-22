namespace MusicApp.Core.Ai;

/// <summary>Friendly, provider-specific error copy (AiProviderMessages.kt).</summary>
public static class AiProviderMessages
{
    public static string NotConfigured(AiProvider provider) => throw new NotImplementedException();
    public static string SetupHint(AiProvider provider, bool offerOnDevice) => throw new NotImplementedException();
    public static string HttpError(AiEndpoint endpoint, int code, string body = "") => throw new NotImplementedException();
    public static string NetworkError(AiEndpoint endpoint, Exception cause) => throw new NotImplementedException();
    public static string NoContent(AiProvider provider) => throw new NotImplementedException();
    public static string Unreadable(AiProvider provider) => throw new NotImplementedException();
}
