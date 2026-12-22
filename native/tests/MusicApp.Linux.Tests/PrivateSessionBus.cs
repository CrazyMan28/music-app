using System.Diagnostics;

namespace MusicApp.Linux.Tests;

/// <summary>A throwaway D-Bus session bus (dbus-daemon), so tests never touch the desktop's real bus.</summary>
public sealed class PrivateSessionBus : IDisposable
{
    private readonly Process? _daemon;

    public PrivateSessionBus()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/dbus-daemon")) return;
        var psi = new ProcessStartInfo("/usr/bin/dbus-daemon", "--session --nofork --nopidfile --print-address=1")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _daemon = Process.Start(psi);
        Address = _daemon?.StandardOutput.ReadLine()?.Trim();
    }

    /// <summary>The bus address, or null when dbus-daemon is not installed (tests then skip).</summary>
    public string? Address { get; }

    public void Dispose()
    {
        if (_daemon is { HasExited: false }) _daemon.Kill();
        _daemon?.Dispose();
    }
}
