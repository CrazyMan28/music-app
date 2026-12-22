using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Controls;

/// <summary>
/// The player bar. A UI timer moves the position four times a second; dragging or clicking the seek
/// bar seeks when released, and the arrow keys seek while it has keyboard focus. On the right: the sleep
/// timer (with the time left), the mini player and mute.
/// </summary>
public sealed partial class PlayerBar : UserControl
{
    private readonly DispatcherQueueTimer _timer;
    private PlayerViewModel? _viewModel;
    private SleepTimerViewModel? _sleepTimer;
    private bool _dragging;
    private int _ticks;

    public PlayerBar()
    {
        InitializeComponent();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) =>
        {
            _viewModel?.Tick();
            // The sleep timer's countdown only needs to move once a second.
            if (++_ticks % 4 == 0) _sleepTimer?.Tick();
        };

        // The slider marks pointer events handled, so listen to handled ones too.
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnSeekPointerPressed), handledEventsToo: true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);

        Loaded += (_, _) => { if (_viewModel is not null) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>The mini player button: the window opens or closes it.</summary>
    public event EventHandler? MiniPlayerRequested;

    public PlayerViewModel ViewModel => _viewModel!;

    public SleepTimerViewModel SleepTimer => _sleepTimer!;

    public void Attach(PlayerViewModel player, SleepTimerViewModel sleepTimer)
    {
        _viewModel = player;
        _sleepTimer = sleepTimer;
        Bindings.Update();
        if (IsLoaded) _timer.Start();
    }

    private void OnSeekPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel is null) return;
        _dragging = true;
        _viewModel.BeginSeek();
    }

    private void OnSeekPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || _viewModel is null) return;
        _dragging = false;
        _viewModel.EndSeek(SeekSlider.Value);
    }

    private void OnSeekValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        // Values pushed by the binding match the view model; only keyboard changes are seeks here.
        if (_viewModel is null || _dragging || SeekSlider.FocusState != FocusState.Keyboard) return;
        if (Math.Abs(e.NewValue - _viewModel.PositionSeconds) > 0.5) _viewModel.SeekTo(e.NewValue);
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null) _viewModel.Shuffle = ShuffleButton.IsChecked == true;
    }

    private void OnRepeatClick(object sender, RoutedEventArgs e) => _viewModel?.CycleRepeatCommand.Execute(null);

    private void OnMiniPlayerClick(object sender, RoutedEventArgs e) => MiniPlayerRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Built each time it opens, so the first line shows the time left now.</summary>
    private void OnSleepTimerMenuOpening(object? sender, object e)
    {
        if (_sleepTimer is not { } timer) return;
        timer.Tick();
        SleepTimerMenu.Items.Clear();
        SleepTimerMenu.Items.Add(new MenuFlyoutItem { Text = timer.StatusText, IsEnabled = false });
        SleepTimerMenu.Items.Add(new MenuFlyoutSeparator());
        foreach (var option in timer.Options)
        {
            SleepTimerMenu.Items.Add(new MenuFlyoutItem
            {
                Text = option.Label,
                Command = timer.StartCommand,
                CommandParameter = option.Minutes,
            });
        }
        SleepTimerMenu.Items.Add(new MenuFlyoutItem { Text = "End of song", Command = timer.EndOfSongCommand });
        if (timer.IsActive)
        {
            SleepTimerMenu.Items.Add(new MenuFlyoutSeparator());
            SleepTimerMenu.Items.Add(new MenuFlyoutItem { Text = "Turn off sleep timer", Command = timer.CancelCommand });
        }
    }
}
