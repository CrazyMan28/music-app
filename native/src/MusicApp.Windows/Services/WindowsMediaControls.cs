using MusicApp.Core.Playback;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace MusicApp.WinUI.Services;

/// <summary>
/// The Windows system media controls (SMTC) of the app's <see cref="MediaPlayer"/>: keyboard and headset
/// media keys, the media flyout next to the volume, and the lock screen. Shows the song and its artwork
/// and forwards button presses; the automatic command manager is off, so every press goes through here.
/// </summary>
internal sealed class WindowsMediaControls : ISystemMediaControls
{
    private readonly SystemMediaTransportControls _smtc;
    private readonly object _gate = new();
    private long? _shownSongId;
    private DateTime _lastTimelineUpdate = DateTime.MinValue;
    private TimeSpan _lastTimelinePosition;
    private bool _lastTimelinePlaying;
    private int _disposed;

    public WindowsMediaControls(MediaPlayer player)
    {
        _smtc = player.SystemMediaTransportControls;
        _smtc.IsEnabled = true;
        _smtc.IsPlayEnabled = true;
        _smtc.IsPauseEnabled = true;
        _smtc.IsNextEnabled = true;
        _smtc.IsPreviousEnabled = true;
        _smtc.IsStopEnabled = true;
        _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
        _smtc.ButtonPressed += OnButtonPressed;
    }

    public event EventHandler<MediaButton>? ButtonPressed;

    public void Update(NowPlaying? nowPlaying)
    {
        try
        {
            lock (_gate)
            {
                if (nowPlaying is null)
                {
                    _shownSongId = null;
                    _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                    _smtc.DisplayUpdater.ClearAll();
                    _smtc.DisplayUpdater.Update();
                    return;
                }

                _smtc.PlaybackStatus = nowPlaying.IsPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;

                if (_shownSongId != nowPlaying.Song.Id)
                {
                    _shownSongId = nowPlaying.Song.Id;
                    var display = _smtc.DisplayUpdater;
                    display.ClearAll();
                    display.Type = MediaPlaybackType.Music;
                    display.AppMediaId = "MusicApp";
                    display.MusicProperties.Title = nowPlaying.Song.Title;
                    display.MusicProperties.Artist = nowPlaying.Song.Artist;
                    if (Uri.TryCreate(nowPlaying.ArtworkUrl, UriKind.Absolute, out var artwork)
                        && (artwork.Scheme == Uri.UriSchemeHttps || artwork.Scheme == Uri.UriSchemeHttp))
                    {
                        display.Thumbnail = RandomAccessStreamReference.CreateFromUri(artwork);
                    }
                    display.Update();
                    _lastTimelineUpdate = DateTime.MinValue;
                }

                // The flyout's progress bar: Windows moves it along by itself, so it needs an update every few
                // seconds, and at once after a seek or a play/pause (the position is then not where it expects).
                var now = DateTime.UtcNow;
                var expected = _lastTimelinePosition + (_lastTimelinePlaying ? now - _lastTimelineUpdate : TimeSpan.Zero);
                var jumped = (nowPlaying.Position - expected).Duration() > TimeSpan.FromSeconds(2);
                if (now - _lastTimelineUpdate > TimeSpan.FromSeconds(5) || jumped || nowPlaying.IsPlaying != _lastTimelinePlaying)
                {
                    _lastTimelineUpdate = now;
                    _lastTimelinePosition = nowPlaying.Position;
                    _lastTimelinePlaying = nowPlaying.IsPlaying;
                    var timeline = new SystemMediaTransportControlsTimelineProperties
                    {
                        StartTime = TimeSpan.Zero,
                        MinSeekTime = TimeSpan.Zero,
                        Position = nowPlaying.Position,
                        MaxSeekTime = nowPlaying.Duration,
                        EndTime = nowPlaying.Duration,
                    };
                    _smtc.UpdateTimelineProperties(timeline);
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not update the Windows media controls", ex);
        }
    }

    private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        MediaButton? button = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => MediaButton.Play,
            SystemMediaTransportControlsButton.Pause => MediaButton.Pause,
            SystemMediaTransportControlsButton.Next => MediaButton.Next,
            SystemMediaTransportControlsButton.Previous => MediaButton.Previous,
            SystemMediaTransportControlsButton.Stop => MediaButton.Stop,
            _ => null,
        };
        if (button is { } pressed) ButtonPressed?.Invoke(this, pressed);
    }

    /// <summary>Never throws: CoreServices disposes this before the downloads and the library.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try
        {
            _smtc.ButtonPressed -= OnButtonPressed;
            _smtc.DisplayUpdater.ClearAll();
            _smtc.DisplayUpdater.Update();
            _smtc.IsEnabled = false;
        }
        catch (Exception ex)
        {
            // The player (and with it the SMTC) may already be gone at shutdown.
            CrashLog.Info($"Media controls already gone at shutdown: {ex.Message}");
        }
    }
}
