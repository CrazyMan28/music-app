using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Playback;

namespace MusicApp.Presentation;

/// <summary>A choice in the sleep timer menu.</summary>
public sealed record SleepTimerOption(int Minutes, string Label);

/// <summary>
/// The sleep timer button in the player bar and its card in Settings: 15/30/45/60 minutes, end of song,
/// or off, with the time left. Follows <see cref="SleepTimer.Changed"/>; the view calls <see cref="Tick"/>
/// about once a second to move the countdown.
/// </summary>
public sealed partial class SleepTimerViewModel : ObservableObject
{
    private readonly SleepTimer _timer;
    private readonly IUiDispatcher _ui;

    public SleepTimerViewModel(SleepTimer timer, IUiDispatcher ui)
    {
        _timer = timer;
        _ui = ui;
        _timer.Changed += (_, _) => _ui.Post(Refresh);
        Refresh();
    }

    public IReadOnlyList<SleepTimerOption> Options { get; } =
    [
        new(15, "15 minutes"),
        new(30, "30 minutes"),
        new(45, "45 minutes"),
        new(60, "1 hour"),
    ];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsActive { get; private set; }

    /// <summary>Next to the moon in the player bar: "28:45" or "End of song"; empty when off.</summary>
    [ObservableProperty]
    public partial string IndicatorText { get; private set; } = "";

    /// <summary>A sentence for Settings and the menu: "Music stops in 28:45".</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = "Off";

    /// <summary>The button's tooltip and accessible name.</summary>
    [ObservableProperty]
    public partial string ButtonLabel { get; private set; } = "Sleep timer";

    /// <summary>Moves the countdown.</summary>
    public void Tick() => Refresh();

    [RelayCommand]
    private void Start(int minutes)
    {
        if (minutes <= 0) return;
        _timer.Start(TimeSpan.FromMinutes(minutes));
        Refresh();
    }

    [RelayCommand]
    private void EndOfSong()
    {
        _timer.StartEndOfSong();
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Cancel()
    {
        _timer.Cancel();
        Refresh();
    }

    private void Refresh()
    {
        switch (_timer.Mode)
        {
            case SleepTimerMode.After:
                var left = Format.Duration(_timer.Remaining ?? TimeSpan.Zero);
                IsActive = true;
                IndicatorText = left;
                StatusText = $"Music stops in {left}";
                ButtonLabel = $"Sleep timer: {left} left";
                break;
            case SleepTimerMode.EndOfSong:
                IsActive = true;
                IndicatorText = "End of song";
                StatusText = "Music stops at the end of this song";
                ButtonLabel = "Sleep timer: end of song";
                break;
            default:
                IsActive = false;
                IndicatorText = "";
                StatusText = "Off";
                ButtonLabel = "Sleep timer";
                break;
        }
    }
}
