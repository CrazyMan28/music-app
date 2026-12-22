using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Presentation;
using MusicApp.WinUI.Helpers;
using MusicApp.WinUI.Services;
using Windows.System;

namespace MusicApp.WinUI.Pages;

/// <summary>Playlists on the left (Liked Songs first), the selected one's songs on the right.</summary>
public sealed partial class PlaylistsPage : Page
{
    private ViewModels? _all;
    private bool _syncingSelection;

    public PlaylistsPage()
    {
        InitializeComponent();
        CrashLog.Info("PlaylistsPage created");
    }

    public PlaylistsViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(ViewModel, viewModels.Playlists))
        {
            if (ViewModel is not null) ViewModel.PropertyChanged -= OnViewModelChanged;
            _all = viewModels;
            ViewModel = viewModels.Playlists;
            ViewModel.PropertyChanged += OnViewModelChanged;
            Bindings.Update();
            SyncSelection();
        }
        base.OnNavigatedTo(e);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaylistsViewModel.Selected)) SyncSelection();
    }

    /// <summary>Keeps the list's highlight on the view model's playlist (reloads move rows around).</summary>
    private void SyncSelection()
    {
        _syncingSelection = true;
        try
        {
            PlaylistList.SelectedItem = ViewModel.Selected;
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnPlaylistSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection) return;
        if (PlaylistList.SelectedItem is PlaylistItem item)
        {
            if (!ReferenceEquals(item, ViewModel.Selected)) _ = Run(() => ViewModel.SelectAsync(item));
        }
        else if (ViewModel.Selected is not null)
        {
            SyncSelection();
        }
    }

    private static SongItem? ItemOf(object? source) => (source as FrameworkElement)?.DataContext as SongItem;

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => ViewModel.PlayAll();

    private void OnSongDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemOf(e.OriginalSource) is { } item) ViewModel.Play(item);
    }

    private void OnSongListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (SongList.SelectedItem is not SongItem item) return;
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel.Play(item);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Delete)
        {
            _ = Run(() => ViewModel.RemoveSongAsync(item));
            e.Handled = true;
        }
    }

    private void OnSongContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var item = ItemOf(args.OriginalSource) ?? SongList.SelectedItem as SongItem;
        if (item is null || _all is null) return;
        args.Handled = true;

        var library = _all.Library;
        var menu = SongMenus.Build(
            item,
            library.Playlists,
            play: () => ViewModel.Play(item),
            playNext: () => library.PlayNext(item),
            addToQueue: () => library.AddToQueue(item),
            addToPlaylist: id => _ = Run(() => library.AddToPlaylistAsync(item, id)),
            toggleLike: () => _ = Run(() => library.ToggleLikeAsync(item)),
            showInFolder: () => library.ShowInFolder(item),
            delete: null,
            removeFromPlaylist: () => _ = Run(() => ViewModel.RemoveSongAsync(item)));

        var target = args.OriginalSource as FrameworkElement ?? SongList;
        if (args.TryGetPosition(target, out var point)) menu.ShowAt(target, point);
        else menu.ShowAt(target);
    }

    private async void OnNewPlaylistClick(object sender, RoutedEventArgs e)
    {
        var name = await AskNameAsync("New playlist", "", "Create");
        if (name is not null) await Run(() => ViewModel.CreateAsync(name));
    }

    private async void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is not { } selected) return;
        var name = await AskNameAsync("Rename playlist", selected.Name, "Rename");
        if (name is not null) await Run(() => ViewModel.RenameSelectedAsync(name));
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is not { } selected) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete “{selected.Name}”?",
            Content = "Only the playlist is deleted. Its songs stay in your library.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Run(ViewModel.DeleteSelectedAsync);
    }

    private async Task<string?> AskNameAsync(string title, string current, string action)
    {
        var box = new TextBox { Text = current, PlaceholderText = "Playlist name", MaxLength = 100, SelectionStart = current.Length };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = box,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = current.Trim().Length > 0,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Services.CrashLog.Error("Playlist action failed", ex);
            await new ContentDialog { XamlRoot = XamlRoot, Title = "That didn't work", Content = ex.Message, CloseButtonText = "OK" }.ShowAsync();
        }
    }
}
