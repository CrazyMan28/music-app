using System.Diagnostics;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Services;

/// <summary>Explorer and the default browser.</summary>
internal sealed class WindowsShell : IPlatformShell
{
    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Start("explorer.exe", Quote(path));
    }

    public void ShowInFolder(string filePath)
    {
        if (File.Exists(filePath))
        {
            Start("explorer.exe", "/select," + Quote(filePath));
        }
        else if (Path.GetDirectoryName(filePath) is { } folder && Directory.Exists(folder))
        {
            Start("explorer.exe", Quote(folder));
        }
    }

    public void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Error($"Could not open {uri}", ex);
        }
    }

    private static string Quote(string path) => "\"" + path.TrimEnd('\\') + "\"";

    private static void Start(string program, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Error($"Could not start {program} {arguments}", ex);
        }
    }
}
