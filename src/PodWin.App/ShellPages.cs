using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.App;

internal sealed record ShellPages(MainViewModel Main, SettingsViewModel Settings,
    Func<Task> RefreshAsync, Func<Task> LogsAsync, Func<Task> OpenLogsFolderAsync, Func<Task> PullImageAsync,
    Func<ContainerSummary, CancellationToken, Task<string>> InspectAsync)
{
    internal Func<Task> LoadImageAsync { get; init; } = null!;
    internal Func<Task> ReadResourceUsageAsync { get; init; } = null!;
    internal ContainerResourceUsageViewModel ResourceUsage { get; init; } = null!;
    internal AgentSandboxesViewModel AgentSandboxes { get; init; } = null!;
    internal StorageInsightsViewModel StorageInsights { get; init; } = null!;
    internal PodWinChannelCapabilities ChannelCapabilities { get; init; } = null!;
    internal string PodWinVersion { get; init; } = "";
    internal RuntimeChannel DiagnosticsChannel { get; init; } = RuntimeChannel.Unknown;
    internal Func<Task> DiscoverAsync { get; init; } = null!;
    internal Func<Control, Task> OpenRuntimeUnavailableGuide { get; init; } = null!;
    internal Func<RuntimeSession, Task> ConnectToSession { get; init; } = null!;
    internal Action DisconnectSession { get; init; } = null!;
    internal Action ConnectOrOpenSession { get; init; } = null!;
    internal Action OpenSessionControls { get; init; } = null!;
    // Every entry point of Switch to PodWin session calls this one command; it runs the review itself.
    internal Action SwitchToPodWinSession { get; init; } = null!;
    internal SessionSwitchViewModel SessionSwitch { get; init; } = null!;
    // The entry of the log that says why the last Run failed, and the log itself, opened there or at its list.
    internal Func<LogEntryKey?> LastRunFailure { get; init; } = null!;
    internal Func<LogEntryKey?, Task> ShowLogsAsync { get; init; } = null!;
    internal Action<ContainerSummary> ShowContainer { get; init; } = null!;
    internal Func<ImageSummary, CancellationToken, Task<ImageInspect>> InspectImageAsync { get; init; } = null!;
    internal Func<ImageListItem, ImageTagViewModel> CreateImageTagViewModel { get; init; } = null!;
    // Why adding a tag is off for the connection that is open, or null when it is on. Only the running PodWin session has the route.
    internal Func<string?> ImageTagUnavailableReason { get; init; } = null!;
    internal Func<HumanSandboxTrialViewModel> CreateHumanSandboxTrial { get; init; } = null!;
    internal IHumanSandboxTrialAvailability? HumanSandboxTrialAvailability { get; init; }
    internal Func<ImageTagViewModel, Task<ImageTagRun>> TagImageAsync { get; init; } = null!;
    internal Func<ImageListItem, ContainerRunViewModel> CreateContainerRunViewModel { get; init; } = null!;
    internal Func<ContainerRunViewModel, XamlRoot?, Task<ContainerRunFlowResult>> RunContainerAsync { get; init; } = null!;
    // Pull & run: the page that shows the dialogs, the root they open on, and the lifetime of the app. The flow is the window's.
    internal Func<StarterImageItem, IStarterLaunchPage, XamlRoot?, CancellationToken, Task<StarterLaunchResult>>
        RunStarterLaunchAsync { get; init; } = null!;
    internal Func<bool> CanOfferPullAndRun { get; init; } = null!;
    internal Func<Uri, CancellationToken, Task<PortLinkLaunchResult>> LaunchPortLinkAsync { get; init; } = null!;
    internal Func<ImageListItem?, XamlRoot?, Task> MutateImagesAsync { get; init; } = null!;
    internal Func<Task> RefreshVolumesAsync { get; init; } = null!;
    // Clean up reads its own lists, so it only needs a connected session.
    internal Func<XamlRoot?, Task> CleanUpAsync { get; init; } = null!;
    // Result banners use these. They read the operation's own session once, or nothing at all.
    internal Func<RuntimeSession, Task<InventoryRefresh>> RefreshResultAsync { get; init; } = null!;
    internal Func<RuntimeSession, Task> RefreshVolumesResultAsync { get; init; } = null!;
    internal Func<RuntimeSession, bool> IsConnectedTo { get; init; } = null!;
    internal Func<ContainerSummary, ContainerMutationAction, XamlRoot?, Task<bool>>
        MutateContainerAsync { get; init; } = null!;
    internal Func<ContainerSummary, Task> CopyFromContainerAsync { get; init; } = null!;
    internal Func<ContainerSummary, Task> CopyToContainerAsync { get; init; } = null!;
    internal Func<bool> IsCopyOwnerReady { get; init; } = null!;
    internal Func<string, Task> OpenCopiedFolderAsync { get; init; } = null!;
    internal Func<ContainerSummary, XamlRoot?, Task> OpenShellAsync { get; init; } = null!;
    internal Func<VolumeSummary, CancellationToken, Task<VolumeInspect>> InspectVolumeAsync { get; init; } = null!;
    internal Func<VolumeListItem, XamlRoot?, Task> DeleteVolumeAsync { get; init; } = null!;
    internal Func<VolumeCreateRequest, XamlRoot?, Task> CreateVolumeAsync { get; init; } = null!;
    internal Func<RuntimeSession, RuntimeCapabilityContext, CancellationToken,
        Task<NetworkMutationInventory>> ReadNetworkInventoryAsync { get; init; } = null!;
    internal Func<NetworkListItem, XamlRoot?, Task> DeleteNetworkAsync { get; init; } = null!;
    internal Func<NetworkCreateRequest, XamlRoot?, Task> CreateNetworkAsync { get; init; } = null!;
    internal Func<NetworkAttachmentRequest, XamlRoot?, Task> ConnectNetworkAsync { get; init; } = null!;
    internal Func<NetworkAttachmentRequest, XamlRoot?, Task> DisconnectNetworkAsync { get; init; } = null!;
#if PODWIN_DIRECT
    internal DirectUpdates.UpdateViewModel Updates { get; init; } = null!;
    internal Func<DirectStartup.IDirectStartupConfirmation, DirectStartup.StartupViewModel> CreateStartupViewModel { get; init; } = null!;
#endif
    internal static Type PageType(NavigationDestination destination) => destination switch
    {
        NavigationDestination.Containers => typeof(ContainersPage),
        NavigationDestination.Images => typeof(ImagesPage),
        NavigationDestination.Volumes => typeof(VolumesPage),
        NavigationDestination.Networks => typeof(NetworksPage),
        NavigationDestination.Compose => typeof(ComposePage),
        NavigationDestination.Environment => typeof(EnvironmentPage),
        NavigationDestination.Settings => typeof(SettingsPage),
        NavigationDestination.AgentSandboxes => typeof(AgentSandboxesPage),
        _ => throw new ArgumentOutOfRangeException(nameof(destination))
    };
    internal Func<ContainerSummary, ContainerLogOptions, CancellationToken, Task<IContainerLogSource>>
        CreateLogSourceAsync { get; init; } = null!;
    internal Func<PublishedPortLinksViewModel> CreatePortLinks { get; init; } = null!;
    internal CancellationToken AppLifetimeToken { get; init; }
    internal IUiStrings Strings { get; init; } = null!;
    internal Func<WindowId> GetWindowId { get; init; } = null!;
}
