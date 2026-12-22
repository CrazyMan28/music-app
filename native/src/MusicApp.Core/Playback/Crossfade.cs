namespace MusicApp.Core.Playback;

/// <summary>
/// An output that can play two files at once. With <see cref="Crossfade"/> &gt; 0 it starts the file given to
/// <see cref="IPreloadingAudioOutput.Preload"/> that long before the current one ends, mixing them with
/// <see cref="Playback.Crossfade.Gains"/>, and raises <see cref="IAudioOutput.Ended"/> for the old source when
/// the overlap starts; the <see cref="IAudioOutput.Open"/> of the preloaded file that follows takes over the
/// stream already playing instead of starting it again. Zero means a plain gapless change.
/// </summary>
public interface ICrossfadeAudioOutput : IPreloadingAudioOutput
{
    TimeSpan Crossfade { get; set; }
}

/// <summary>The crossfade setting and curve.</summary>
public static class Crossfade
{
    public const int MaxSeconds = 12;

    public static TimeSpan Length(int seconds) => TimeSpan.Zero;

    public static (double Outgoing, double Incoming) Gains(TimeSpan remaining, TimeSpan length) => (0, 0);
}
