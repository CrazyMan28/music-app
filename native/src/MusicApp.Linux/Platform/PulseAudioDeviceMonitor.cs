using System.Diagnostics;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>
/// The sound outputs through <c>pactl</c>, which talks to PulseAudio and to PipeWire (pipewire-pulse) alike:
/// <c>pactl subscribe</c> says when a sink, card or the server changed, then <c>pactl -f json</c> reads the
/// sinks and the default one, off the UI thread. A change of the output in use (another sink, or the same
/// sink on another kind of port, like a laptop's headphone jack) raises <see cref="DefaultOutputChanged"/>;
/// the output in use disappearing raises <see cref="OutputRemoved"/> first. Events come on a worker thread.
/// </summary>
public sealed class PulseAudioDeviceMonitor : IAudioDeviceMonitor
{
    /// <summary>Changes come in bursts (a card's sink and ports): read once they settle.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(2);

    private readonly string _pactl;
    private readonly IReadOnlyDictionary<string, string>? _environment;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _refresh = new(0);
    private AudioSnapshot _snapshot;
    private Process? _subscribe;

    private PulseAudioDeviceMonitor(string pactl, IReadOnlyDictionary<string, string>? environment, AudioSnapshot first)
    {
        _pactl = pactl;
        _environment = environment;
        _snapshot = first;
        _ = Task.Run(SubscribeLoopAsync);
        _ = Task.Run(RefreshLoopAsync);
    }

    public event EventHandler<AudioOutputKind>? DefaultOutputChanged;
    public event EventHandler<AudioOutputKind>? OutputRemoved;

    public AudioOutputKind CurrentKind { get { lock (_gate) return _snapshot.CurrentKind; } }

    /// <summary>The sinks as last read (for the log).</summary>
    public AudioSnapshot Snapshot { get { lock (_gate) return _snapshot; } }

    /// <summary>Starts watching; null when <c>pactl</c> is not installed or no sound server answers.</summary>
    /// <param name="pactl">The pactl to run.</param>
    /// <param name="environment">Extra environment for pactl (PULSE_SERVER in tests).</param>
    public static PulseAudioDeviceMonitor? TryStart(string pactl = "pactl", IReadOnlyDictionary<string, string>? environment = null)
    {
        var first = ReadSnapshot(pactl, environment, CancellationToken.None).GetAwaiter().GetResult();
        return first is null ? null : new PulseAudioDeviceMonitor(pactl, environment, first);
    }

    private static async Task<AudioSnapshot?> ReadSnapshot(string pactl, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
    {
        var info = await RunAsync(pactl, environment, ct, "-f", "json", "info").ConfigureAwait(false);
        if (info is null) return null;
        var sinks = await RunAsync(pactl, environment, ct, "-f", "json", "list", "sinks").ConfigureAwait(false);
        if (sinks is null) return null;
        return new AudioSnapshot(PulseAudioDevices.ParseDefaultSink(info), PulseAudioDevices.ParseSinks(sinks));
    }

    /// <summary>pactl's output, or null when it could not run or failed.</summary>
    private static async Task<string?> RunAsync(string pactl, IReadOnlyDictionary<string, string>? environment, CancellationToken ct, params string[] args)
    {
        using var process = Start(pactl, environment, args);
        if (process is null) return null;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var text = await output.ConfigureAwait(false);
            return process.ExitCode == 0 ? text : null;
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            return null;
        }
    }

    private static Process? Start(string pactl, IReadOnlyDictionary<string, string>? environment, params string[] args)
    {
        var psi = new ProcessStartInfo(pactl)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["LC_ALL"] = "C";
        if (environment is not null) foreach (var (k, v) in environment) psi.Environment[k] = v;
        try
        {
            var p = Process.Start(psi);
            if (p is not null) p.ErrorDataReceived += (_, _) => { };
            p?.BeginErrorReadLine();
            return p;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null; // not installed
        }
    }

    private async Task SubscribeLoopAsync()
    {
        var ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            var process = Start(_pactl, _environment, "subscribe");
            if (process is not null)
            {
                lock (_gate) _subscribe = process;
                _refresh.Release(); // something may have changed while it was not watching
                try
                {
                    while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                    {
                        // "Event 'change' on sink #3", "... on server #4294967295", "... on card #0"
                        if (line.Contains(" sink ", StringComparison.Ordinal) || line.Contains(" server", StringComparison.Ordinal)
                            || line.Contains(" card ", StringComparison.Ordinal))
                            _refresh.Release();
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    Kill(process);
                    process.Dispose();
                }
            }
            // The sound server restarted or went away: try again in a moment.
            try { await Task.Delay(RestartDelay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task RefreshLoopAsync()
    {
        var ct = _stop.Token;
        try
        {
            while (true)
            {
                await _refresh.WaitAsync(ct).ConfigureAwait(false);
                await Task.Delay(Settle, ct).ConfigureAwait(false);
                while (_refresh.CurrentCount > 0) await _refresh.WaitAsync(ct).ConfigureAwait(false);
                if (await ReadSnapshot(_pactl, _environment, ct).ConfigureAwait(false) is not { } next) continue;
                AudioSnapshot before;
                lock (_gate)
                {
                    before = _snapshot;
                    _snapshot = next;
                }
                foreach (var change in AudioSnapshot.Changes(before, next))
                {
                    var handler = change.Change == AudioDeviceChangeKind.Removed ? OutputRemoved : DefaultOutputChanged;
                    try
                    {
                        handler?.Invoke(this, change.Kind);
                    }
                    catch (Exception e)
                    {
                        App.AppLog.Error("Error handling an audio output change", e);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (InvalidOperationException)
        {
        }
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        Process? p;
        lock (_gate) p = _subscribe;
        if (p is not null) Kill(p);
    }
}
