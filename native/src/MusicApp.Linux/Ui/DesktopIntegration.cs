using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Ui;

/// <summary>What the Linux desktop offers beyond the window, for the pages that offer settings for it.</summary>
public sealed class DesktopIntegration(ArtworkCache art, WindowStateStore sizes, StatusNotifierTray? tray, bool canCrossfade, bool watchesHeadphones)
{
    public ArtworkCache Art { get; } = art;
    public WindowStateStore Sizes { get; } = sizes;
    public StatusNotifierTray? Tray { get; } = tray;

    /// <summary>The audio output can play two songs at once.</summary>
    public bool CanCrossfade { get; } = canCrossfade;

    /// <summary>PulseAudio/PipeWire tells when headphones are unplugged.</summary>
    public bool WatchesHeadphones { get; } = watchesHeadphones;

    /// <summary>A tray on the desktop shows the icon (KDE, XFCE, Cinnamon; GNOME only with the AppIndicator extension).</summary>
    public bool TrayAvailable => Tray?.Available == true;
}
