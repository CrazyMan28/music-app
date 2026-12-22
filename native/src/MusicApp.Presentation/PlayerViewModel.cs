using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;

namespace MusicApp.Presentation;

/// <summary>
/// The player bar at the bottom of every screen. Follows <see cref="IPlaybackController.Changed"/>;
/// the view calls <see cref="Tick"/> a few times a second to move the position.
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject
{
    private readonly IPlaybackController _player;
    private readonly ILibraryStore _library;
    private readonly IUiDispatcher _ui;
    private long? _songId;
    private bool _syncing;

    public PlayerViewModel(IPlaybackController player, ILibraryStore library, IUiDispatcher ui)
    {
        _player = player;
        _library = library;
        _ui = ui;
        _player.Changed += (_, _) => _ui.Post(Refresh);
        _player.Error += (_, message) => _ui.Post(() => ErrorMessage = message);
        // A heart toggled on the Library screen must show here too.
        _library.Changed += (_, _) => _ui.Post(() => { if (_songId is { } id) PendingLikeLookup = LookUpLikeAsync(id); });
        Refresh();
    }

    /// <summary>Windows cuts notification-area tooltips at 127 characters.</summary>
    public const int MaxTrayToolTip = 127;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleLikeCommand))]
    [NotifyPropertyChangedFor(nameof(TrayToolTip))]
    public partial bool HasSong { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrayToolTip))]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrayToolTip))]
    public partial string Artist { get; private set; } = "";

    /// <summary>The notification-area icon's tooltip: "Title — Artist", or the app's name when nothing is loaded.</summary>
    public string TrayToolTip
    {
        get
        {
            if (!HasSong) return "MusicApp";
            var text = string.IsNullOrWhiteSpace(Artist) ? Title.Trim() : $"{Title.Trim()} — {Artist.Trim()}";
            if (text.Length == 0) return "MusicApp";
            return text.Length <= MaxTrayToolTip ? text : text[..(MaxTrayToolTip - 1)].TrimEnd() + "…";
        }
    }

    [ObservableProperty]
    public partial string? ArtworkUrl { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseLabel))]
    public partial bool IsPlaying { get; private set; }

    public string PlayPauseLabel => IsPlaying ? "Pause" : "Play";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    public partial double PositionSeconds { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText))]
    public partial double DurationSeconds { get; private set; }

    public string PositionText => Format.Duration(TimeSpan.FromSeconds(PositionSeconds));
    public string DurationText => Format.Duration(TimeSpan.FromSeconds(DurationSeconds));

    /// <summary>True while the user drags the seek slider, so playback doesn't fight the thumb.</summary>
    public bool IsSeeking { get; private set; }

    [ObservableProperty]
    public partial bool Shuffle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatLabel))]
    public partial RepeatMode Repeat { get; private set; }

    public string RepeatLabel => Repeat switch
    {
        RepeatMode.All => "Repeat: all",
        RepeatMode.One => "Repeat: one song",
        _ => "Repeat: off",
    };

    /// <summary>0..100.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMuted), nameof(MuteLabel))]
    public partial double Volume { get; set; }

    public bool IsMuted => Volume <= 0;

    public string MuteLabel => IsMuted ? "Unmute" : "Mute";

    [ObservableProperty]
    public partial bool IsLiked { get; private set; }

    /// <summary>Why the current song couldn't play (missing file, unsupported format); cleared by the next song.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    public Task PendingLikeLookup { get; private set; } = Task.CompletedTask;

    /// <summary>Re-reads everything from the player.</summary>
    public void Refresh()
    {
        _syncing = true;
        try
        {
            var now = _player.Current;
            HasSong = now is not null;
            Title = now?.Song.Title ?? "";
            Artist = now?.Song.Artist ?? "";
            ArtworkUrl = now?.ArtworkUrl;
            IsPlaying = now?.IsPlaying ?? false;
            // Position before duration: a seek slider whose maximum shrinks first would clamp (and seek) the new song.
            var duration = Math.Max(0, (now?.Duration ?? TimeSpan.Zero).TotalSeconds);
            if (!IsSeeking) PositionSeconds = Clamp((now?.Position ?? TimeSpan.Zero).TotalSeconds, duration);
            DurationSeconds = duration;
            Shuffle = _player.Shuffle;
            Repeat = _player.Repeat;
            Volume = Math.Round(Math.Clamp(_player.Volume, 0, 1) * 100);

            var songId = now?.Song.Id;
            if (songId != _songId)
            {
                _songId = songId;
                IsLiked = false;
                ErrorMessage = null;
                if (songId is { } id) PendingLikeLookup = LookUpLikeAsync(id);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Moves the position (called by a UI timer).</summary>
    public void Tick()
    {
        var now = _player.Current;
        if (now is null) return;
        IsPlaying = now.IsPlaying;
        var duration = now.Duration.TotalSeconds > 0 ? now.Duration.TotalSeconds : DurationSeconds;
        if (!IsSeeking) PositionSeconds = Clamp(now.Position.TotalSeconds, duration);
        DurationSeconds = duration;
    }

    public void BeginSeek() => IsSeeking = true;

    public void EndSeek(double seconds)
    {
        IsSeeking = false;
        SeekTo(seconds);
    }

    /// <summary>A click on the slider track or an arrow key: seek at once.</summary>
    public void SeekTo(double seconds)
    {
        if (!HasSong) return;
        seconds = Clamp(seconds, DurationSeconds);
        _player.Seek(TimeSpan.FromSeconds(seconds));
        PositionSeconds = seconds;
    }

    [RelayCommand]
    private void PlayPause() => _player.TogglePlayPause();

    [RelayCommand]
    private void Next() => _player.Next();

    [RelayCommand]
    private void Previous() => _player.Previous();

    [RelayCommand]
    private void CycleRepeat()
    {
        _player.Repeat = Repeat switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off,
        };
        Repeat = _player.Repeat;
    }

    /// <summary>Mutes, remembering the volume; unmuting brings it back (or half, if it was dragged to zero).
    /// The player keeps the memory, shared with the mute key and the tray.</summary>
    [RelayCommand]
    private void ToggleMute()
    {
        _player.ToggleMute();
        _syncing = true;
        try
        {
            Volume = _player.Volume * 100;
        }
        finally
        {
            _syncing = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSong))]
    public async Task ToggleLikeAsync()
    {
        if (_songId is not { } id) return;
        var liked = await Task.Run(() => _library.ToggleLikeAsync(id)).ConfigureAwait(false);
        await _ui.InvokeAsync(() => { if (_songId == id) IsLiked = liked; }).ConfigureAwait(false);
    }

    partial void OnShuffleChanged(bool value)
    {
        if (!_syncing) _player.Shuffle = value;
    }

    partial void OnVolumeChanged(double value)
    {
        if (!_syncing) _player.Volume = Math.Clamp(value, 0, 100) / 100;
    }

    private async Task LookUpLikeAsync(long id)
    {
        var liked = await Task.Run(() => _library.IsLikedAsync(id)).ConfigureAwait(false);
        await _ui.InvokeAsync(() => { if (_songId == id) IsLiked = liked; }).ConfigureAwait(false);
    }

    private static double Clamp(double seconds, double duration) =>
        duration > 0 ? Math.Clamp(seconds, 0, duration) : Math.Max(0, seconds);
}
