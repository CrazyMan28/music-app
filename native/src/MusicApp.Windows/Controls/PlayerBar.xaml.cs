using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Controls;

/// <summary>
/// The player bar. A UI timer moves the position four times a second; dragging or clicking the seek
/// bar seeks when released, and the arrow keys seek while it has keyboard focus.
/// </summary>
public sealed partial class PlayerBar : UserControl
{
    private readonly DispatcherQueueTimer _timer;
    private PlayerViewModel? _viewModel;
    private bool _dragging;

    public PlayerBar()
    {
        InitializeComponent();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => _viewModel?.Tick();

        // The slider marks pointer events handled, so listen to handled ones too.
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnSeekPointerPressed), handledEventsToo: true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);

        Loaded += (_, _) => { if (_viewModel is not null) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    public PlayerViewModel ViewModel
    {
        get => _viewModel!;
        set
        {
            _viewModel = value;
            Bindings.Update();
            if (IsLoaded) _timer.Start();
        }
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
}
