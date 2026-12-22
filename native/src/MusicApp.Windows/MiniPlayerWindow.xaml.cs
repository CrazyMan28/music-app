using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MusicApp.Core.Playback;
using MusicApp.Presentation;
using MusicApp.Presentation.Shell;
using MusicApp.WinUI.Services;
using Windows.Graphics;

namespace MusicApp.WinUI;

/// <summary>
/// The mini player: a small always-on-top window with the cover, the song, previous/play/next, like, mute
/// and the seek bar. Opened from the player bar, Ctrl+M or the tray menu; closing it only hides it. It
/// opens where the user last left it (kept on a screen that still exists), and follows the app theme and Mica.
/// </summary>
public sealed partial class MiniPlayerWindow : Window
{
    /// <summary>The client size at 100% scaling.</summary>
    private const int LogicalWidth = 380;
    private const int LogicalHeight = 136;
    private const int CornerMargin = 24;

    private readonly PlayerViewModel _viewModel;
    private readonly WindowPositionStore _positions;
    private readonly DispatcherQueueTimer _timer;
    private bool _dragging;
    private bool _shownOnce;
    /// <summary>Where it was when last hidden (also saved to the file); null until then.</summary>
    private ScreenPoint? _lastPosition;

    public MiniPlayerWindow(PlayerViewModel viewModel, PlayerShortcuts shortcuts, string positionFile)
    {
        _viewModel = viewModel;
        _positions = new WindowPositionStore(positionFile);
        InitializeComponent();

        // No title bar of its own: the song's title area drags the window, and it has its own close button.
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "MusicApp.ico"));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
        UseBackdrop();

        // Alt+F4 or the taskbar's Close: hide, never destroy (it opens again with Ctrl+M).
        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
        };

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => _viewModel.Tick();

        SeekSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnSeekPointerPressed), handledEventsToo: true);
        SeekSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);
        SeekSlider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);

        WindowKeys.Attach(RootGrid, shortcuts);
        Bindings.Update();
    }

    public PlayerViewModel ViewModel => _viewModel;

    /// <summary>"Open MusicApp": show the main window.</summary>
    public event EventHandler? OpenFullRequested;

    public bool IsOpen => AppWindow.IsVisible;

    public void Toggle()
    {
        if (IsOpen) Hide();
        else Show();
    }

    public void Show()
    {
        // Every time, not only the first: a screen may have been unplugged or rearranged while it was hidden,
        // and the last place must be brought back onto one that exists.
        if (!AppWindow.IsVisible) Place(); // already open: leave it where the user has it
        _shownOnce = true;
        AppWindow.Show();
        Activate();
        _viewModel.Tick();
        _timer.Start();
        CrashLog.Info("Mini player shown");
    }

    public void Hide()
    {
        if (!AppWindow.IsVisible) return;
        SavePosition();
        _timer.Stop();
        AppWindow.Hide();
        CrashLog.Info("Mini player hidden");
    }

    /// <summary>Remembers where it is (on hide and at exit).</summary>
    public void SavePosition()
    {
        if (!_shownOnce || !AppWindow.IsVisible) return;
        var position = AppWindow.Position;
        _lastPosition = new ScreenPoint(position.X, position.Y);
        _positions.Save(_lastPosition.Value);
    }

    private void Place()
    {
        try
        {
            var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
            if (scale <= 0) scale = 1;
            var rect = WindowPlacement.Place(
                _lastPosition ?? _positions.Load(),
                (int)Math.Round(LogicalWidth * scale),
                (int)Math.Round(LogicalHeight * scale),
                WorkAreas(),
                (int)Math.Round(CornerMargin * scale));
            AppWindow.MoveAndResize(new RectInt32(rect.X, rect.Y, rect.Width, rect.Height));
            AppWindow.ResizeClient(new SizeInt32(rect.Width, rect.Height));
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not place the mini player", ex);
        }
    }

    /// <summary>Every screen's work area, the main screen first.</summary>
    private static List<ScreenRect> WorkAreas()
    {
        var areas = new List<ScreenRect>();
        var primary = DisplayArea.Primary;
        if (primary is not null) areas.Add(ToRect(primary.WorkArea));
        var all = DisplayArea.FindAll();
        // Indexed on purpose: enumerating this list with foreach fails in some Windows App SDK versions.
        for (var i = 0; i < all.Count; i++)
        {
            var area = all[i];
            if (primary is not null && area.DisplayId.Value == primary.DisplayId.Value) continue;
            areas.Add(ToRect(area.WorkArea));
        }
        return areas;
    }

    private static ScreenRect ToRect(RectInt32 r) => new(r.X, r.Y, r.Width, r.Height);

    private void UseBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        else
        {
            RootGrid.Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
        }
    }

    private void OnOpenFullClick(object sender, RoutedEventArgs e) => OpenFullRequested?.Invoke(this, EventArgs.Empty);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Hide();

    private void OnSeekPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _dragging = true;
        _viewModel.BeginSeek();
    }

    private void OnSeekPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _viewModel.EndSeek(SeekSlider.Value);
    }

    private void OnSeekValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_dragging || SeekSlider.FocusState != FocusState.Keyboard) return;
        if (Math.Abs(e.NewValue - _viewModel.PositionSeconds) > 0.5) _viewModel.SeekTo(e.NewValue);
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
