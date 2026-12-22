namespace MusicApp.Linux.Ui;

/// <summary>
/// The seek slider's rule, kept free of GTK so it can be tested: moving the slider seeks.
/// </summary>
public sealed class SeekScrubber(Action<TimeSpan> seek, TimeProvider? time = null)
{
    /// <summary>The user is moving the slider: the position ticker must not move it under them.</summary>
    /// <summary>How long the slider must be still before it seeks.</summary>
    public static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public bool IsScrubbing => _time is null;

    /// <summary>The user moved the slider to <paramref name="seconds"/>.</summary>
    public void Moved(double seconds) => seek(TimeSpan.FromSeconds(Math.Max(0, seconds)));
}
