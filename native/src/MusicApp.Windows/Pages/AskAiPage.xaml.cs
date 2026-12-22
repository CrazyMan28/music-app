using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Presentation;
using MusicApp.Presentation.Ai;
using MusicApp.WinUI.Services;
using Windows.System;

namespace MusicApp.WinUI.Pages;

/// <summary>Ask AI: Name that song, Recommendations and Library chat, one at a time under a selector bar.</summary>
public sealed partial class AskAiPage : Page
{
    public AskAiPage()
    {
        InitializeComponent();
    }

    public AskAiViewModel Ask { get; private set; } = null!;

    public LibraryChatViewModel Chat { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(Ask, viewModels.AskAi))
        {
            Ask = viewModels.AskAi;
            Chat = viewModels.LibraryChat;
            Ask.PropertyChanged += OnStatusMaybeChanged;
            Chat.PropertyChanged += OnStatusMaybeChanged;
            Chat.Messages.CollectionChanged += (_, _) => ScrollToLatest();
            Bindings.Update();
            UpdateStatus();
        }
        base.OnNavigatedTo(e);
    }

    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (NamePanel is null || RecommendPanel is null || ChatPanel is null) return; // while the page is still being built
        var selected = sender.SelectedItem;
        NamePanel.Visibility = selected == NameTab ? Visibility.Visible : Visibility.Collapsed;
        RecommendPanel.Visibility = selected == RecommendTab ? Visibility.Visible : Visibility.Collapsed;
        ChatPanel.Visibility = selected == ChatTab ? Visibility.Visible : Visibility.Collapsed;
        UpdateStatus();
    }

    private void OnStatusMaybeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AskAiViewModel.HasProblem) or nameof(AskAiViewModel.StatusText)) UpdateStatus();
    }

    /// <summary>The notice is about the tab in view: chat needs the cloud provider, the others whatever answers.</summary>
    private void UpdateStatus()
    {
        if (Ask is null || StatusBar is null) return;
        var chat = Tabs.SelectedItem == ChatTab;
        StatusBar.IsOpen = chat ? Chat.HasProblem : Ask.HasProblem;
        StatusBar.Message = chat ? Chat.StatusText : Ask.StatusText;
    }

    private void OnOpenAiSettings(object sender, RoutedEventArgs e) => ShellNavigation.Go(ShellNavigation.AiSettings);

    /// <summary>Enter in the description or prompt box runs it.</summary>
    private void OnSubmitKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        var command = ReferenceEquals(sender, SongDescriptionBox) ? Ask.IdentifyCommand : Ask.RecommendCommand;
        if (command.CanExecute(null)) command.Execute(null);
    }

    private void OnChatKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (Chat.SendCommand.CanExecute(null)) Chat.SendCommand.Execute(null);
    }

    private void ScrollToLatest()
    {
        if (Chat.Messages.Count > 0) MessageList.ScrollIntoView(Chat.Messages[^1]);
    }

    private async void OnPlayRequested(object? sender, SearchResultItem item)
    {
        try
        {
            await Ask.PlayAsync(item);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Ask AI: play failed", ex);
        }
    }

    private async void OnDownloadRequested(object? sender, SearchResultItem item)
    {
        try
        {
            await Ask.DownloadAsync(item);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Ask AI: download failed", ex);
        }
    }

    private void OnCancelRequested(object? sender, SearchResultItem item) => Ask.Cancel(item);

    private void OnResultContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is SearchResultItem item) AutomationProperties.SetName(args.ItemContainer, $"{item.Title}, {item.Artist}");
    }

    private void OnRecommendationContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is RecommendationItem item) AutomationProperties.SetName(args.ItemContainer, $"{item.Title}, {item.Artist}: {item.Reason}");
    }

    private async void OnSessionClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ChatSessionItem session) return;
        try
        {
            await Chat.SelectAsync(session);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not open the chat", ex);
        }
    }

    private async void OnRenameSession(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChatSessionItem session) return;
        var box = new TextBox { Text = session.Title, MaxLength = 80, SelectionStart = 0, SelectionLength = session.Title.Length };
        AutomationProperties.SetName(box, "Chat name");
        AutomationProperties.SetAutomationId(box, "RenameChatBox");
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Rename chat",
            Content = box,
            PrimaryButtonText = "Rename",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Chat.RenameAsync(session, box.Text);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not rename the chat", ex);
        }
    }

    private async void OnDeleteSession(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChatSessionItem session) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete this chat?",
            Content = $"“{session.Title}” and its messages will be removed. Your songs stay as they are.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Chat.DeleteAsync(session);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not delete the chat", ex);
        }
    }
}
