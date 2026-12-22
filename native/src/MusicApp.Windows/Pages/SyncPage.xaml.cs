using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Presentation.Sync;
using MusicApp.WinUI.Services;
using Windows.ApplicationModel.DataTransfer;

namespace MusicApp.WinUI.Pages;

/// <summary>
/// Phone sync. While the page is on screen a UI timer ticks the view model once a second (relative times, the
/// code's countdown, and the host's devices every two seconds); it stops when the page or the window is hidden.
/// </summary>
public sealed partial class SyncPage : Page
{
    /// <summary>The QR code's width with its quiet zone, in DIPs: big enough for a phone to read off a monitor.</summary>
    private const double QrSize = 300;

    private readonly DispatcherQueueTimer _timer;
    private XamlRoot? _xamlRoot;

    public SyncPage()
    {
        InitializeComponent();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => Tick();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public SyncViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(ViewModel, viewModels.Sync))
        {
            if (ViewModel is not null) ViewModel.PropertyChanged -= OnViewModelChanged;
            ViewModel = viewModels.Sync;
            ViewModel.PropertyChanged += OnViewModelChanged;
            Bindings.Update();
            RenderQr();
        }
        base.OnNavigatedTo(e);
        if (ViewModel is not null)
        {
            Tick();
            _timer.Start();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _timer.Stop();
        base.OnNavigatedFrom(e);
    }

    private void Tick()
    {
        // Another screen is showing, or the window is hidden in the tray: nothing to keep fresh.
        if (ViewModel is null || Frame is { } frame && !ReferenceEquals(frame.Content, this) || XamlRoot is { IsHostVisible: false }) return;
        _ = ViewModel.TickAsync();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_xamlRoot is not null) _xamlRoot.Changed -= OnXamlRootChanged;
        _xamlRoot = XamlRoot;
        if (_xamlRoot is not null) _xamlRoot.Changed += OnXamlRootChanged;
        RenderQr();
    }

    // The timer is started and stopped by navigation only: Unloaded can arrive after a quick way back here,
    // after the new Loaded, and must not undo it.
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) return;
        if (_xamlRoot is not null) _xamlRoot.Changed -= OnXamlRootChanged;
        _xamlRoot = null;
    }

    // The display scale changed (moved to another monitor): redraw so modules stay whole pixels.
    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => RenderQr();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SyncViewModel.PairingQr)) RenderQr();
    }

    /// <summary>
    /// Draws the pairing code into a bitmap at the screen's own pixel size, every module a whole number of pixels,
    /// shown at exactly that size: sharp, never resampled. Black on white with its quiet zone, in any theme.
    /// </summary>
    private void RenderQr()
    {
        try
        {
            if (ViewModel?.PairingQr is not { } qr)
            {
                QrImage.Source = null;
                return;
            }
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            if (scale <= 0) scale = 1.0;
            var pixels = QrPixels.Render(qr, QrPixels.ModulePixels(qr.Size, QrSize, scale));
            var bitmap = new WriteableBitmap(pixels.Size, pixels.Size);
            using (var stream = bitmap.PixelBuffer.AsStream())
            {
                stream.Write(pixels.Bgra, 0, pixels.Bgra.Length);
            }
            bitmap.Invalidate();
            QrImage.Source = bitmap;
            QrImage.Width = pixels.Size / scale;
            QrImage.Height = pixels.Size / scale;
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not draw the pairing QR code", ex);
        }
    }

    private void OnActionErrorClosed(InfoBar sender, object args) => ViewModel.DismissActionError();

    private async void OnPair(object sender, RoutedEventArgs e) => await PairAsync();

    private async void OnPairLinkKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        // The typed text reaches the view model on each change, so the link is already there.
        await PairAsync();
    }

    private async Task PairAsync()
    {
        try
        {
            await ViewModel.PairAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Error("Pairing failed", ex);
        }
    }

    private async void OnUnpair(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = ViewModel.UnpairTitle,
            Content = SyncViewModel.UnpairMessage,
            PrimaryButtonText = "Unpair",
            CloseButtonText = "Keep syncing",
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await ViewModel.UnpairAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not unpair", ex);
        }
    }

    private async void OnShowPairingCode(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.ShowPairingCodeAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not show a pairing code", ex);
        }
    }

    private async void OnHidePairingCode(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.HidePairingCodeAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not hide the pairing code", ex);
        }
    }

    private void OnCopyLink(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(ViewModel.PairingLinkText)) return;
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetText(ViewModel.PairingLinkText);
            // A live code is a secret: keep it out of clipboard history and off the user's other devices.
            Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
        }
        catch (Exception ex)
        {
            // The clipboard can be held by another app for a moment.
            CrashLog.Error("Could not copy the pairing link", ex);
        }
    }

    private async void OnRevokeDevice(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SyncDeviceItem device) return;
        try
        {
            await ViewModel.RevokeAsync(device);
        }
        catch (Exception ex)
        {
            CrashLog.Error($"Could not remove {device.Name}", ex);
        }
    }
}
