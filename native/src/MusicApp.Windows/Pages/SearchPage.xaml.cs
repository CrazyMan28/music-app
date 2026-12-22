using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Presentation;
using MusicApp.WinUI.Services;

namespace MusicApp.WinUI.Pages;

/// <summary>YouTube search with a Download button per result and the download queue.</summary>
public sealed partial class SearchPage : Page
{
    public SearchPage()
    {
        InitializeComponent();
        CrashLog.Info("SearchPage created");
    }

    public SearchViewModel ViewModel { get; private set; } = null!;

    /// <summary>Ctrl+F / Ctrl+K: put the cursor in the search box, its text selected.</summary>
    public void FocusSearchBox()
    {
        SearchBox.Focus(FocusState.Keyboard);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(ViewModel, viewModels.Search))
        {
            ViewModel = viewModels.Search;
            Bindings.Update();
        }
        base.OnNavigatedTo(e);
    }

    private async void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.Query = args.QueryText;
        try
        {
            await ViewModel.SearchAsync();
        }
        catch (Exception ex)
        {
            Services.CrashLog.Error("Search failed", ex);
        }
    }

    private async void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SearchResultItem item) return;
        try
        {
            await ViewModel.DownloadAsync(item);
        }
        catch (Exception ex)
        {
            Services.CrashLog.Error("Download failed", ex);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchResultItem item) ViewModel.Cancel(item);
    }

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchResultItem item) ViewModel.Play(item);
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is SearchResultItem item)
        {
            AutomationProperties.SetName(args.ItemContainer, $"{item.Title}, {item.Artist}");
        }
    }
}
