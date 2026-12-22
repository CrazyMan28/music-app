using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MusicApp.Presentation;
using MusicApp.WinUI.Services;

namespace MusicApp.WinUI.Pages;

/// <summary>Appearance, Playback, Discord, Storage and About, in the Windows 11 Settings style.</summary>
public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        CrashLog.Info("SettingsPage created");
    }

    public SettingsViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(ViewModel, viewModels.Settings))
        {
            ViewModel = viewModels.Settings;
            Bindings.Update();
        }
        else if (ViewModel is not null)
        {
            // The music folder may have grown since the last visit.
            _ = ViewModel.RefreshMusicSizeAsync();
        }
        base.OnNavigatedTo(e);
    }
}
