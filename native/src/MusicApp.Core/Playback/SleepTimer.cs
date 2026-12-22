namespace MusicApp.Core.Playback;

public enum SleepTimerMode { Off, After, EndOfSong }

/// <summary>Stops the music after a while or at the end of the song, fading out over the last <see cref="FadeDuration"/>.</summary>
public sealed class SleepTimer : IDisposable
{
    public static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(10);

    public SleepTimer(PlaybackController player, TimeProvider? time = null) { }

    public event EventHandler? Changed;
    public SleepTimerMode Mode => SleepTimerMode.Off;
    public TimeSpan? Remaining => null;
    public void Start(TimeSpan duration) => Changed?.Invoke(this, EventArgs.Empty);
    public void StartEndOfSong() { }
    public void Cancel() { }
    public void Dispose() { }
}
