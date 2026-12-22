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

    /// <summary>The setting as a length, clamped to 0..<see cref="MaxSeconds"/>.</summary>
    public static TimeSpan Length(int seconds) => TimeSpan.FromSeconds(Math.Clamp(seconds, 0, MaxSeconds));

    /// <summary>
    /// Equal-power gains while the outgoing song has <paramref name="remaining"/> left of a
    /// <paramref name="length"/>-long overlap: (1, 0) before it, (0, 1) at its end, and
    /// outgoing² + incoming² = 1 throughout, so the loudness holds steady.
    /// </summary>
    public static (double Outgoing, double Incoming) Gains(TimeSpan remaining, TimeSpan length)
    {
        if (length <= TimeSpan.Zero || remaining >= length) return (1, 0);
        if (remaining <= TimeSpan.Zero) return (0, 1);
        var progress = 1 - remaining / length; // 0 → 1 through the overlap
        var angle = progress * Math.PI / 2;
        return (Math.Cos(angle), Math.Sin(angle));
    }
}
