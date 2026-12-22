namespace MusicApp.WinUI.Services;

/// <summary>Lets a screen ask the main window to show another one ("Open AI settings"). UI thread only.</summary>
internal static class ShellNavigation
{
    public const string AskAi = "ai";
    public const string AiSettings = "aisettings";
    public const string Sync = "sync";

    public static event Action<string>? Requested;

    public static void Go(string tag) => Requested?.Invoke(tag);
}
