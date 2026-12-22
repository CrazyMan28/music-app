using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Controls;

/// <summary>
/// The buttons for one result. <see cref="Item"/> may change (a suggestion's match arrives later) and its state
/// changes while it downloads, so the control mirrors the item's properties into its own and refreshes them.
/// </summary>
public sealed partial class ResultActions : UserControl, INotifyPropertyChanged
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(SearchResultItem), typeof(ResultActions), new PropertyMetadata(null, OnItemChanged));

    public ResultActions()
    {
        InitializeComponent();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler<SearchResultItem>? PlayRequested;
    public event EventHandler<SearchResultItem>? DownloadRequested;
    public event EventHandler<SearchResultItem>? CancelRequested;

    public SearchResultItem? Item
    {
        get => (SearchResultItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public bool HasItem => Item is not null;
    public bool CanDownload => Item?.CanDownload == true;
    public bool Downloaded => Item?.IsDownloaded == true;
    public bool Busy => Item?.IsBusy == true;
    public double Percent => Item?.ProgressPercent ?? 0;
    public bool Indeterminate => Item?.IsProgressIndeterminate ?? true;
    public string Status => Item?.StatusText ?? "";

    private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ResultActions)d;
        if (e.OldValue is SearchResultItem old) old.PropertyChanged -= control.OnItemPropertyChanged;
        if (e.NewValue is SearchResultItem now) now.PropertyChanged += control.OnItemPropertyChanged;
        control.RaiseAll();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) => RaiseAll();

    private void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item) PlayRequested?.Invoke(this, item);
    }

    private void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item) DownloadRequested?.Invoke(this, item);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item) CancelRequested?.Invoke(this, item);
    }
}
