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

    public SleepTimerViewModel SleepTimer { get; private set; } = null!;

    /// <summary>The crossfade slider's way back (it shows a double, the setting is whole seconds).</summary>
    public void SetCrossfade(double seconds) => ViewModel.CrossfadeSeconds = (int)Math.Round(seconds);

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ViewModels viewModels && !ReferenceEquals(ViewModel, viewModels.Settings))
        {
            ViewModel = viewModels.Settings;
            SleepTimer = viewModels.SleepTimer;
            SleepTimerChoice.Items.Clear();
            foreach (var option in SleepTimer.Options) SleepTimerChoice.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Minutes });
            SleepTimerChoice.Items.Add(new ComboBoxItem { Content = "End of song", Tag = 0 });
            Bindings.Update();
        }
        else if (ViewModel is not null)
        {
            // The music folder may have grown since the last visit.
            _ = ViewModel.RefreshMusicSizeAsync();
        }
        SleepTimer?.Tick();
        base.OnNavigatedTo(e);
    }

    private void OnOpenAiSettings(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => ShellNavigation.Go(ShellNavigation.AiSettings);

    /// <summary>Starts the timer from the menu, then clears the choice so the same one can be picked again.</summary>
    private void OnSleepTimerChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SleepTimerChoice.SelectedItem is not ComboBoxItem { Tag: int minutes } || SleepTimer is null) return;
        if (minutes > 0) SleepTimer.StartCommand.Execute(minutes);
        else SleepTimer.EndOfSongCommand.Execute(null);
        SleepTimerChoice.SelectedIndex = -1;
    }
}
