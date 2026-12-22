using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Presentation;
using MusicApp.WinUI.Helpers;
using MusicApp.WinUI.Services;
using Windows.System;

namespace MusicApp.WinUI.Pages;

/// <summary>Every downloaded song. Double-click or Enter plays; right-click for the rest.</summary>
public sealed partial class LibraryPage : Page
{
    public LibraryPage()
    {
        InitializeComponent();
        CrashLog.Info("LibraryPage created");
    }

    public LibraryViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(ViewModel, viewModels.Library))
        {
            ViewModel = viewModels.Library;
            Bindings.Update();
        }
        base.OnNavigatedTo(e);
    }

    private static SongItem? ItemOf(object? source) => (source as FrameworkElement)?.DataContext as SongItem;

    private void OnSongDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemOf(e.OriginalSource) is { } item) ViewModel.Play(item);
    }

    private void OnSongListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (SongList.SelectedItem is not SongItem item) return;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                ViewModel.Play(item);
                e.Handled = true;
                break;
            case VirtualKey.Delete:
                _ = ConfirmDeleteAsync(item);
                e.Handled = true;
                break;
        }
    }

    private async void OnLikeClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) await Run(() => ViewModel.ToggleLikeAsync(item));
    }

    private void OnNoticeClosed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.DismissNotice();

    /// <summary>Names each row for screen readers and UI tests ("Title, Artist").</summary>
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is SongItem item)
        {
            AutomationProperties.SetName(args.ItemContainer, $"{item.Title}, {item.Artist}");
        }
    }

    private void OnSongContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var item = ItemOf(args.OriginalSource) ?? SongList.SelectedItem as SongItem;
        if (item is null) return;
        args.Handled = true;

        var menu = SongMenus.Build(
            item,
            ViewModel.Playlists,
            play: () => ViewModel.Play(item),
            playNext: () => ViewModel.PlayNext(item),
            addToQueue: () => ViewModel.AddToQueue(item),
            addToPlaylist: id => _ = Run(() => ViewModel.AddToPlaylistAsync(item, id)),
            toggleLike: () => _ = Run(() => ViewModel.ToggleLikeAsync(item)),
            showInFolder: () => ViewModel.ShowInFolder(item),
            delete: () => _ = ConfirmDeleteAsync(item),
            removeFromPlaylist: null);

        var target = args.OriginalSource as FrameworkElement ?? SongList;
        if (args.TryGetPosition(target, out var point))
        {
            menu.ShowAt(target, point);
        }
        else
        {
            menu.ShowAt(target);
        }
    }

    private async Task ConfirmDeleteAsync(SongItem item)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete “{item.Title}”?",
            Content = "The song is removed from your library and from every playlist, and its file is deleted from this PC.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await Run(() => ViewModel.DeleteAsync(item));
        }
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Services.CrashLog.Error("Library action failed", ex);
            await new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "That didn't work",
                Content = ex.Message,
                CloseButtonText = "OK",
            }.ShowAsync();
        }
    }
}
