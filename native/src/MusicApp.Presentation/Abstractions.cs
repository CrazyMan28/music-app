namespace MusicApp.Presentation;

/// <summary>
/// Runs work on the UI thread. View models raise property and collection changes only through this,
/// because engine events arrive on any thread.
/// </summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>What the view models need from the desktop shell (Explorer, the default browser).</summary>
public interface IPlatformShell
{
    void OpenFolder(string path);

    /// <summary>Opens the folder that holds <paramref name="filePath"/> with the file selected.</summary>
    void ShowInFolder(string filePath);

    void OpenUri(string uri);
}

public enum NoticeSeverity { Informational, Success, Warning, Error }

/// <summary>A one-time message shown above a list (an InfoBar on Windows).</summary>
public sealed record Notice(string Title, string Message, NoticeSeverity Severity);
