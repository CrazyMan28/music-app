using System.Diagnostics;

namespace MusicApp.Linux.Tests;

/// <summary>A throwaway PulseAudio server with no sound card (null sinks only), so tests never touch the desktop's sound.</summary>
public sealed class PrivatePulseServer : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-pulse-").FullName;
    private readonly Process? _daemon;

    public PrivatePulseServer()
    {
        if (!File.Exists("/usr/bin/pulseaudio") || !File.Exists("/usr/bin/pactl")) return;
        var psi = new ProcessStartInfo("/usr/bin/pulseaudio",
            "-n --daemonize=no --exit-idle-time=-1 --use-pid-file=no --disallow-exit -L module-native-protocol-unix")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.Environment["PULSE_RUNTIME_PATH"] = _dir;
        psi.Environment["XDG_RUNTIME_DIR"] = _dir;
        psi.Environment["HOME"] = _dir;
        psi.Environment.Remove("DBUS_SESSION_BUS_ADDRESS");
        _daemon = Process.Start(psi);
        if (_daemon is null) return;
        _daemon.BeginOutputReadLine();
        _daemon.BeginErrorReadLine();
        Server = $"unix:{Path.Combine(_dir, "native")}";
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && Pactl("info").Code != 0) Thread.Sleep(100);
    }

    /// <summary>PULSE_SERVER for this server, or null when PulseAudio is not installed (tests then fail with a hint).</summary>
    public string? Server { get; }

    public IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string> { ["PULSE_SERVER"] = Server!, ["HOME"] = _dir };

    public (int Code, string Output) Pactl(params string[] args)
    {
        var psi = new ProcessStartInfo("/usr/bin/pactl") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PULSE_SERVER"] = Server ?? "";
        psi.Environment["HOME"] = _dir;
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output.Trim());
    }

    /// <summary>Adds a null sink; returns its module number (to unload it, like unplugging).</summary>
    public string AddSink(string name, string formFactor) =>
        Pactl("load-module", "module-null-sink", $"sink_name={name}", $"sink_properties=device.form_factor={formFactor}").Output;

    public void Dispose()
    {
        if (_daemon is { HasExited: false }) _daemon.Kill();
        _daemon?.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
