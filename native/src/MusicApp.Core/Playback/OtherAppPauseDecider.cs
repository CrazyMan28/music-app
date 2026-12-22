namespace MusicApp.Core.Playback;

/// <summary>One audio session of the default output device, as the OS reports it (WASAPI on Windows).</summary>
public sealed record AudioSessionSnapshot(string Id, int ProcessId, string ProcessName, bool IsAudible);

public sealed class OtherAppPauseDecider
{
    public OtherAppPauseDecider(int ownProcessId) : this(ownProcessId, TimeProvider.System) { }

    public OtherAppPauseDecider(int ownProcessId, TimeProvider time, TimeSpan? sustain = null, TimeSpan? quietGap = null) =>
        _ = (ownProcessId, time, sustain, quietGap);

    public bool ShouldPause(IReadOnlyCollection<AudioSessionSnapshot> sessions, bool weArePlaying, bool enabled) => throw new NotImplementedException();

    public void OutputDeviceChanged() => throw new NotImplementedException();
}
