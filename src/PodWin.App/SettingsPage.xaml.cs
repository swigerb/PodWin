using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class SettingsPage : Page
{
    private const int aboutRevealMinimumFrames = 24;
    private const int aboutRevealMaximumFrames = 180;
    private EventHandler<object>? aboutRevealRendering;
    private long? aboutExpansionPropertyToken;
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
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ready = false;
        CancelAboutExpansionReveal();
    }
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
            CancelAboutExpansionReveal();
            if (!ready || !SettingsAboutDetails.IsLoaded)
                return;
            if (!SettingsAboutDetails.IsExpanded)
            {
                aboutExpansionPropertyToken = SettingsAboutDetails.RegisterPropertyChangedCallback(
                    Expander.IsExpandedProperty, (_, _) =>
                    {
                        var token = aboutExpansionPropertyToken;
                        aboutExpansionPropertyToken = null;
                        if (token is not null)
                            SettingsAboutDetails.UnregisterPropertyChangedCallback(
                                Expander.IsExpandedProperty, token.Value);
                        if (!SettingsAboutDetails.IsExpanded)
                            return;
                        QueueAboutExpansionTargetIntoView(remainingAttempts);
                    });
                return;
            }

            var checkedFrames = 0;

            void RevealAfterLayout(object? sender, object args)
            {
                if (!ready || !SettingsAboutDetails.IsLoaded ||
                    AboutContent.Content is not AboutSection about)
                {
                    CancelAboutExpansionReveal();
                    return;
                }
                if (!SettingsAboutDetails.IsExpanded)
                {
                    CancelAboutExpansionReveal();
                    return;
                }

                checkedFrames++;
                if (checkedFrames < aboutRevealMinimumFrames)
                    return;

                var revealed = about.BringExpansionTargetIntoView(SettingsScrollViewer);
                if (checkedFrames < aboutRevealMaximumFrames)
                    return;

                CancelAboutExpansionReveal();
                if (revealed)
                    return;

                if (remainingAttempts > 0)
                    QueueAboutExpansionTargetIntoView(remainingAttempts - 1);
            }

            aboutRevealRendering = RevealAfterLayout;
            CompositionTarget.Rendering += aboutRevealRendering;
        });
    }

    private void CancelAboutExpansionReveal()
    {
        if (aboutExpansionPropertyToken is { } token)
        {
            aboutExpansionPropertyToken = null;
            SettingsAboutDetails.UnregisterPropertyChangedCallback(
                Expander.IsExpandedProperty, token);
        }

        if (aboutRevealRendering is null)
            return;

        CompositionTarget.Rendering -= aboutRevealRendering;
        aboutRevealRendering = null;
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
