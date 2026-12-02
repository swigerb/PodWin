using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Navigation;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class SettingsPage : Page
{
    private ShellPages pages = null!;
    private bool ready;
    public SettingsViewModel ViewModel { get; private set; } = null!;
    public SettingsPage() { InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Required; }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ready = false;
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Settings;
        if (!pages.ChannelCapabilities.ShowsAgentSandboxSettings)
            SettingsSandboxDetails.Visibility = Visibility.Collapsed;
        AboutContent.Content ??= new AboutSection(pages.Strings, pages.AppLifetimeToken);
#if PODWIN_DIRECT
        DistributionContent.Content ??= new DirectUpdates.UpdatesSection(pages.Updates);
#else
        DistributionContent.Content ??= new StoreUpdates.StoreUpdatesCard();
#endif
#if PODWIN_STORE
        StartupContent.Content ??= new StoreStartup.LaunchAtSignInSection(pages.Strings);
#else
        StartupContent.Content ??= new DirectStartup.Views.StartupSection(pages.CreateStartupViewModel, pages.Strings);
#endif
        Bindings.Update();
        ready = true;
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e) => ready = false;
    private async void OpenLogsFolder_Click(object sender, RoutedEventArgs e) => await pages.OpenLogsFolderAsync();
    private async void Theme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || !ViewModel.CanEditAppearance || ThemePicker.SelectedIndex < 0 ||
            ThemePicker.SelectedIndex == (int)ViewModel.Appearance)
            return;
        await ViewModel.SetAppearanceAsync((Appearance)ThemePicker.SelectedIndex, CancellationToken.None);
    }
    private async void SandboxResources_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!ready)
            return;
        // Take the other value from the view model, not its box: when committed values are
        // re-published one property at a time, the other box can still hold a stale value.
        var cpu = sender == SandboxCpuBox ? args.NewValue : ViewModel.AgentSandboxCpuValue;
        var memory = sender == SandboxMemoryBox ? args.NewValue : ViewModel.AgentSandboxMemoryValue;
        await ViewModel.SetAgentSandboxResourcesAsync(cpu, memory, CancellationToken.None);
    }
    private async void SandboxOutputBudget_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!ready)
            return;
        await ViewModel.SetAgentSandboxOutputBudgetAsync(args.NewValue, CancellationToken.None);
    }
    private void SettingsSection_Expanding(object sender, object args)
    {
        if (sender is not Expander section)
            return;
        if (ReferenceEquals(section, SettingsAboutDetails))
        {
            QueueAboutExpansionTargetIntoView(4);
            return;
        }
        QueueExpandedSectionIntoView(section, 4);
    }

    private void QueueAboutExpansionTargetIntoView(int remainingAttempts)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!ready || !SettingsAboutDetails.IsLoaded)
                return;
            if (!SettingsAboutDetails.IsExpanded)
            {
                var token = 0L;
                token = SettingsAboutDetails.RegisterPropertyChangedCallback(
                    Expander.IsExpandedProperty, (_, _) =>
                    {
                        if (!SettingsAboutDetails.IsExpanded)
                            return;
                        SettingsAboutDetails.UnregisterPropertyChangedCallback(
                            Expander.IsExpandedProperty, token);
                        QueueAboutExpansionTargetIntoView(remainingAttempts);
                    });
                return;
            }

            void RevealAfterLayout(object? sender, object args)
            {
                SettingsScrollViewer.LayoutUpdated -= RevealAfterLayout;
                if (!ready || !SettingsAboutDetails.IsLoaded)
                    return;
                if (!SettingsAboutDetails.IsExpanded)
                {
                    return;
                }

                SettingsScrollViewer.UpdateLayout();
                if (AboutContent.Content is AboutSection about &&
                    about.BringExpansionTargetIntoView(SettingsScrollViewer))
                    return;

                RetryAfterLayout();
            }

            void RetryAfterLayout()
            {
                if (remainingAttempts-- > 0)
                    SettingsScrollViewer.LayoutUpdated += RevealAfterLayout;
            }

            RevealAfterLayout(null, EventArgs.Empty);
        });
    }

    private void QueueExpandedSectionIntoView(Expander section, int remainingAttempts)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!section.IsLoaded)
                return;
            if (!section.IsExpanded)
            {
                if (remainingAttempts > 0)
                    QueueExpandedSectionIntoView(section, remainingAttempts - 1);
                return;
            }
            section.UpdateLayout();
            section.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = true,
                VerticalAlignmentRatio = 0
            });
        });
    }
}
