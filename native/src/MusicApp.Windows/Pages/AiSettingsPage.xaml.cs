using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Core.Ai;
using MusicApp.Presentation.Ai;
using MusicApp.WinUI.Services;
using Windows.Storage.Pickers;

namespace MusicApp.WinUI.Pages;

/// <summary>Settings > AI: who answers, keys, models; and the models on this PC.</summary>
public sealed partial class AiSettingsPage : Page
{
    public AiSettingsPage()
    {
        InitializeComponent();
    }

    public AiSettingsViewModel Settings { get; private set; } = null!;

    public OnDeviceModelsViewModel Models { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(Settings, viewModels.AiSettings))
        {
            Settings = viewModels.AiSettings;
            Models = viewModels.OnDeviceModels;
            Bindings.Update();
        }
        Models?.Refresh();
        base.OnNavigatedTo(e);
    }

    // Keys: read once from the box, saved, and the box cleared. They are never put back on screen.

    private void OnSaveMistralKey(object sender, RoutedEventArgs e) => SaveKey(AiProvider.Mistral, MistralKeyBox);

    private void OnSaveOpenRouterKey(object sender, RoutedEventArgs e) => SaveKey(AiProvider.OpenRouter, OpenRouterKeyBox);

    private void OnRemoveMistralKey(object sender, RoutedEventArgs e) => Settings.RemoveApiKey(AiProvider.Mistral);

    private void OnRemoveOpenRouterKey(object sender, RoutedEventArgs e) => Settings.RemoveApiKey(AiProvider.OpenRouter);

    private void SaveKey(AiProvider provider, PasswordBox box)
    {
        try
        {
            Settings.SaveApiKey(provider, box.Password);
            CrashLog.Info($"{provider} key saved");
        }
        catch (Exception ex)
        {
            CrashLog.Error($"Could not save the {provider} key", ex);
        }
        box.Password = "";
    }

    private void OnTestMistral(object sender, RoutedEventArgs e) => Test(AiProvider.Mistral, MistralKeyBox.Password);

    private void OnTestOpenRouter(object sender, RoutedEventArgs e) => Test(AiProvider.OpenRouter, OpenRouterKeyBox.Password);

    private void OnTestLocalServer(object sender, RoutedEventArgs e) => Test(AiProvider.LocalServer, null);

    private async void Test(AiProvider provider, string? typed)
    {
        try
        {
            await Settings.TestConnectionAsync(provider, typed);
        }
        catch (Exception ex)
        {
            CrashLog.Error($"Testing {provider} failed", ex);
        }
    }

    private void OnModelTextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args) => SetModel(sender.Tag as string, args.Text);

    private void OnModelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: string model } box) SetModel(box.Tag as string, model);
    }

    private void SetModel(string? provider, string model)
    {
        switch (provider)
        {
            case "Mistral": Settings.MistralModel = model; break;
            case "OpenRouter": Settings.OpenRouterModel = model; break;
            case "LocalServer": Settings.LocalServerModel = model; break;
        }
    }

    // Models on this PC

    private void OnDownloadModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CatalogModelItem item) Models.Download(item);
    }

    private void OnCancelModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CatalogModelItem item) Models.Cancel(item);
    }

    private void OnDismissModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CatalogModelItem item) Models.Dismiss(item);
    }

    private void OnUseModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is InstalledModelItem item) Models.Use(item);
    }

    private async void OnDeleteModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not InstalledModelItem item) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete {item.Name}?",
            Content = $"This frees {item.SizeText}. You can download it again later.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Models.DeleteAsync(item);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not delete the model", ex);
        }
    }

    private void OnModelMessageClosed(InfoBar sender, object args) => Models.DismissMessage();

    private async void OnImportModel(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads, ViewMode = PickerViewMode.List };
            picker.FileTypeFilter.Add(".gguf");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            await Models.ImportAsync(file.Path);
        }
        catch (Exception ex)
        {
            CrashLog.Error("Could not import the model", ex);
        }
    }
}
