namespace MusicApp.Core.Playback;

/// <summary>
/// The operating system's media controls: SMTC on Windows (keyboard and headset media keys, the volume
/// flyout, the lock screen), MPRIS on Linux. Shows what is playing and forwards button presses.
/// </summary>
public interface ISystemMediaControls : IDisposable
{
    event EventHandler<MediaButton>? ButtonPressed;
    void Update(NowPlaying? nowPlaying);
}

public enum MediaButton { Play, Pause, PlayPause, Next, Previous, Stop }
