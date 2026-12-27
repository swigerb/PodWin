using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class LocalizationLiteralContractTests
{
    private static string[] MigratedXaml { get; } =
    [
        @"src\PodWin.App\AboutSection.xaml",
        @"src\PodWin.App\AgentSandboxesPage.xaml",
        @"src\PodWin.App\App.xaml",
        @"src\PodWin.App\CommandPaletteDialog.xaml",
        @"src\PodWin.App\ComposePage.xaml",
        @"src\PodWin.App\ContainerDetailsDialog.xaml",
        @"src\PodWin.App\ContainerLogsView.xaml",
        @"src\PodWin.App\ContainerRunDialog.xaml",
        @"src\PodWin.App\Controls\ContainerStatePill.xaml",
        @"src\PodWin.App\Controls\PropertyGridControl.xaml",
        @"src\PodWin.App\ContainersPage.xaml",
        @"src\PodWin.App\EnvironmentPage.xaml",
        @"src\PodWin.App\ImageDetailsDialog.xaml",
        @"src\PodWin.App\ImagePullDialog.xaml",
        @"src\PodWin.App\ImagesPage.xaml",
        @"src\PodWin.App\HumanSandboxTrialDialog.xaml",
        @"src\PodWin.App\HumanSandboxTrialProgressView.xaml",
        @"src\PodWin.App\MainWindow.xaml",
        @"src\PodWin.App\NetworksPage.xaml",
        @"src\PodWin.App\NetworkCreateDialog.xaml",
        @"src\PodWin.App\NetworkAttachDialog.xaml",
        @"src\PodWin.App\SettingsPage.xaml",
        @"src\PodWin.App\UserGuideDialog.xaml",
        @"src\PodWin.App\VolumeDetailsDialog.xaml",
        @"src\PodWin.App\VolumeCreateDialog.xaml",
        @"src\PodWin.App\VolumesPage.xaml",
        @"src\PodWin.App\DirectStartup\Views\StartupSection.xaml",
        @"src\PodWin.App\DirectUpdates\UpdatesSection.xaml",
        @"src\PodWin.App\StoreStartup\LaunchAtSignInSection.xaml",
    ];

    private static string[] MigratedCode { get; } =
    [
        @"src\PodWin.Presentation\AboutViewModel.cs",
        @"src\PodWin.Presentation\AgentMcpText.cs",
        @"src\PodWin.Presentation\AgentSandboxConsent.cs",
        @"src\PodWin.Presentation\AgentSandboxItemViewModel.cs",
        @"src\PodWin.Presentation\AgentSandboxesViewModel.cs",
        @"src\PodWin.Presentation\ClipboardCopy.cs",
        @"src\PodWin.Presentation\CommandPaletteViewModel.cs",
        @"src\PodWin.Presentation\ComposeViewModel.cs",
        @"src\PodWin.Presentation\ConnectionService.cs",
        @"src\PodWin.Presentation\ContainerDetailsViewModel.cs",
        @"src\PodWin.Presentation\ContainerRunFlow.cs",
        @"src\PodWin.Presentation\ContainerStateText.cs",
        @"src\PodWin.Presentation\ContainerInventoryState.cs",
        @"src\PodWin.Presentation\ContainerLogsViewModel.cs",
        @"src\PodWin.Presentation\ContainersViewModel.cs",
        @"src\PodWin.Presentation\DialogGate.cs",
        @"src\PodWin.Presentation\DiscoveryNotice.cs",
        @"src\PodWin.Presentation\EnvironmentViewModel.cs",
        @"src\PodWin.Presentation\ImageDetailsViewModel.cs",
        @"src\PodWin.Presentation\ImageListItem.cs",
        @"src\PodWin.Presentation\ImagePickerLiveModels.cs",
        @"src\PodWin.Presentation\ImagePickerModels.cs",
        @"src\PodWin.Presentation\ImagePickerViewModel.cs",
        @"src\PodWin.Presentation\ImagePickerViewModel.Lookups.cs",
        @"src\PodWin.Presentation\ImagePullViewModel.cs",
        @"src\PodWin.Presentation\ImageShortListsKeeper.cs",
        @"src\PodWin.Presentation\ImagesViewModel.cs",
        @"src\PodWin.Presentation\InspectTimestampText.cs",
        @"src\PodWin.Presentation\LogLineSegments.cs",
        @"src\PodWin.Presentation\MainViewModel.cs",
        @"src\PodWin.Presentation\NavigationService.cs",
        @"src\PodWin.Presentation\NavigationViewModel.cs",
        @"src\PodWin.Presentation\NetworkConsentText.cs",
        @"src\PodWin.Presentation\NetworkCreateViewModel.cs",
        @"src\PodWin.Presentation\NetworksViewModel.cs",
        @"src\PodWin.Presentation\NetworksViewModel.Create.cs",
        @"src\PodWin.Presentation\PublishedPortLinksViewModel.cs",
        @"src\PodWin.Presentation\PaneFooterText.cs",
        @"src\PodWin.Presentation\CountText.cs",
        @"src\PodWin.Presentation\ShellFooterText.cs",
        @"src\PodWin.Presentation\PropertyRow.cs",
        @"src\PodWin.Presentation\RunFieldErrorText.cs",
        @"src\PodWin.Presentation\SessionConsentText.cs",
        @"src\PodWin.Presentation\SettingsStore.cs",
        @"src\PodWin.Presentation\SettingsViewModel.cs",
        @"src\PodWin.Presentation\TitleBarLayout.cs",
        @"src\PodWin.Presentation\UnavailablePageViewModel.cs",
        @"src\PodWin.Presentation\UserGuideViewModel.cs",
        @"src\PodWin.Presentation\VolumeDetailsViewModel.cs",
        @"src\PodWin.Presentation\VolumeCreateViewModel.cs",
        @"src\PodWin.Presentation\VolumeConsentText.cs",
        @"src\PodWin.Presentation\VolumesViewModel.cs",
        @"src\PodWin.Presentation\VolumesViewModel.Create.cs",
        @"src\PodWin.Presentation\WindowPlacement.cs",
        @"src\PodWin.App\AboutSection.xaml.cs",
        @"src\PodWin.App\AgentSandboxesPage.xaml.cs",
        @"src\PodWin.App\AgentSandboxes\AgentMcpController.cs",
        @"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs",
        @"src\PodWin.App\App.xaml.cs",
        @"src\PodWin.App\CommandPaletteDialog.xaml.cs",
        @"src\PodWin.App\ComposePage.xaml.cs",
        @"src\PodWin.App\ConnectionDialogsHost.cs",
        @"src\PodWin.App\ContainerDetailsDialog.xaml.cs",
        @"src\PodWin.App\ContainerLogsView.xaml.cs",
        @"src\PodWin.App\ContainerRowText.cs",
        @"src\PodWin.App\ContainersPage.xaml.cs",
        @"src\PodWin.App\Controls\ContainerStatePill.xaml.cs",
        @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs",
        @"src\PodWin.App\ContentDialogPresenter.cs",
        @"src\PodWin.App\EnvironmentPage.xaml.cs",
        @"src\PodWin.App\ImageDetailsDialog.xaml.cs",
        @"src\PodWin.App\ImagePullDialog.xaml.cs",
        @"src\PodWin.App\ImagesPage.xaml.cs",
        @"src\PodWin.App\HumanSandboxTrialDialog.xaml.cs",
        @"src\PodWin.App\MainWindow.xaml.cs",
        @"src\PodWin.App\NetworksPage.xaml.cs",
        @"src\PodWin.App\NetworkCreateDialog.xaml.cs",
        @"src\PodWin.App\NetworkAttachDialog.xaml.cs",
        @"src\PodWin.App\OperationErrorBoundary.cs",
        @"src\PodWin.App\SessionLaunchFlowViewModel.cs",
        @"src\PodWin.App\SessionLifecycleViewModel.cs",
        @"src\PodWin.App\SettingsPage.xaml.cs",
        @"src\PodWin.App\Shell\ShellCommandPaletteHost.cs",
        @"src\PodWin.App\Shell\SessionFlyoutPresenter.cs",
        @"src\PodWin.App\Shell\TitleBarInsetCorrection.cs",
        @"src\PodWin.App\ShellPages.cs",
        @"src\PodWin.App\UserGuideDialog.xaml.cs",
        @"src\PodWin.App\VolumeDetailsDialog.xaml.cs",
        @"src\PodWin.App\VolumeCreateDialog.xaml.cs",
        @"src\PodWin.App\VolumesPage.xaml.cs",
        @"src\PodWin.App\DirectStartup\StartupViewModel.cs",
        @"src\PodWin.App\DirectStartup\Views\StartupSection.xaml.cs",
        @"src\PodWin.App\DirectUpdates\UpdateRestartPreparation.cs",
        @"src\PodWin.App\DirectUpdates\UpdateManifest.cs",
        @"src\PodWin.App\DirectUpdates\UpdateTrustRoot.cs",
        @"src\PodWin.App\DirectUpdates\VerifiedUpdateFeed.cs",
        @"src\PodWin.App\DirectUpdates\VerifiedUpdateManager.cs",
        @"src\PodWin.App\DirectUpdates\VerifiedUpdateSource.cs",
        @"src\PodWin.App\DirectUpdates\UpdatesSection.xaml.cs",
        @"src\PodWin.App\DirectUpdates\UpdateViewModel.cs",
        @"src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs",
        @"src\PodWin.App\StoreStartup\LaunchAtSignInSection.xaml.cs",
        @"src\PodWin.App\StoreStartup\LaunchAtSignInViewModel.cs",
    ];

    // Exact "path|literal" pairs, in the same format the scanners report, that are
    // technical or never shown to the user.
    private static HashSet<string> TechnicalLiterals { get; } = new(
        [
            @"src\PodWin.App\App.xaml.cs|Windows declined PodWin's foreground request; select PodWin from the taskbar.",
            @"src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs|PodWinUpdateRepositoryUrl",
            @"src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs|PodWinUpdatePublicKeys",
            @"src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs|PodWin",
            @"src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs|The Direct update {} value is missing from assembly metadata.",
            @"src\PodWin.App\DirectUpdates\UpdateManifest.cs|PodWin update manifest v1\n",
            @"src\PodWin.App\DirectUpdates\UpdateManifest.cs|PodWin",
            @"src\PodWin.App\DirectUpdates\UpdateManifest.cs|PodWin-{}-{}-full.nupkg",
            @"src\PodWin.App\DirectUpdates\VerifiedUpdateSource.cs|PodWin",
            @"src\PodWin.App\DirectUpdates\VerifiedUpdateSource.cs|The requested update package does not match the verified manifest.",
            @"src\PodWin.App\DirectUpdates\VerifiedUpdateFeed.cs|The update package integrity check could not be completed.",
            @"src\PodWin.App\MainWindow.xaml|PodWin",
            @"src\PodWin.App\ContainerDetailsDialog.xaml.cs|PublishedPortPrimaryText",
            @"src\PodWin.App\ContainerDetailsDialog.xaml.cs|PublishedPortHostText",
            @"src\PodWin.App\ContainerLogsView.xaml.cs|LogTimerTicks={};LogTimerRunning={}",
            @"src\PodWin.App\ContentDialogPresenter.cs|ConsentDescribed={}",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyLabel",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyValue",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyCopy",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGlyphSuccess",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGlyphCaution",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGlyphCritical",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGridMonospaceValueStyle",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGridValueStyle",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGridRowStyle",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|PropertyGridLastRowStyle",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|Label_",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|Value_",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|Copy_",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongPropertyValueExpander",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongPropertyValuePreview",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongPropertyValue",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongPropertyCopy",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|Expander_",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongValue_",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongCopy_",
            @"src\PodWin.App\Controls\PropertyGridControl.xaml.cs|LongCopy",
            @"src\PodWin.App\ContainersPage.xaml.cs|ContainerStatePill",
            @"src\PodWin.App\ContainersPage.xaml.cs|ContainerStalePillStyle",
            @"src\PodWin.App\ContainersPage.xaml.cs|ContainerStateDot",
            @"src\PodWin.App\ContainersPage.xaml.cs|ContainerStaleDotStyle",
            @"src\PodWin.Presentation\ContainersViewModel.cs|ContainerStatePill",
            @"src\PodWin.App\EnvironmentPage.xaml.cs|EnvironmentMetricValueStyle",
            @"src\PodWin.App\EnvironmentPage.xaml.cs|EnvironmentUnknownValueStyle",
            @"src\PodWin.App\EnvironmentPage.xaml.cs|EnvironmentSessionConnect_{}",
            @"src\PodWin.App\EnvironmentPage.xaml.cs|EnvironmentSessionDisconnect_{}",
            @"src\PodWin.App\CommandPaletteDialog.xaml.cs|GroupedResults",
            @"src\PodWin.App\UserGuideDialog.xaml.cs|CloseButton",
            @"src\PodWin.App\UserGuideDialog.xaml.cs|UserGuideExternalLink",
            @"src\PodWin.App\MainWindow.xaml.cs|Assets",
            @"src\PodWin.App\HumanSandboxTrialDialog.xaml.cs|CloseButton",
            @"src\PodWin.App\MainWindow.xaml.cs|PodWin.ico",
            @"src\PodWin.App\MainWindow.xaml.cs|NavigateSettings",
            @"src\PodWin.App\Shell\SessionFlyoutPresenter.cs|FlyoutAccentButtonStyle",
            @"src\PodWin.App\Shell\SessionFlyoutPresenter.cs|SessionSwitchReviewDialog",
            @"src\PodWin.App\ImagesPage.xaml.cs|ImagesPullOpenAccentStyle",
            @"src\PodWin.App\ImagesPage.xaml.cs|ImagesPullOpenDefaultStyle",
            @"src\PodWin.App\ImagesPage.xaml.cs|SessionNeededDialog",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|PrimaryButton",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|ImagePullStart",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|ImagePullAndRun",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|SecondaryButton",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|CloseButton",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|CommandSpace",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|ImagePickerNotice",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|ImagePickerStatus",
            @"src\PodWin.App\ImagePullDialog.xaml.cs|ImagePickerLive",
            @"src\PodWin.Presentation\ImagePickerLiveModels.cs|ImagePickerRepository_",
            @"src\PodWin.Presentation\ImagePickerLiveModels.cs|ImagePickerTag_",
            @"src\PodWin.Presentation\ImagePickerModels.cs|ImagePickerPill_",
            @"src\PodWin.Presentation\ImagePickerModels.cs|ImagePickerRow_",
            @"src\PodWin.Presentation\ImagePickerModels.cs|ImagePickerPin_",
            @"src\PodWin.Presentation\ImagePickerModels.cs|ImagePickerTrial_",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Id",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Tags",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Digests",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Created",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Author",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Architecture",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|OperatingSystem",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Size",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Parent",
            @"src\PodWin.Presentation\ImageDetailsViewModel.cs|Comment",
            @"src\PodWin.Presentation\ImagePullViewModel.cs|Starting",
            @"src\PodWin.Presentation\ImagePullViewModel.cs|Pulling",
            @"src\PodWin.Presentation\ImagePullViewModel.cs|Canceling",
            @"src\PodWin.Presentation\ContainersViewModel.cs|Containers",
            @"src\PodWin.Presentation\ImagesViewModel.cs|Images",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkCopyId_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkEndpointCopyId_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkEndpointViewContainer_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkEndpoints_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkActions_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkMore_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkDelete_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkConnect_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkDisconnect_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|NetworkEndpointDisconnect_",
            @"src\PodWin.Presentation\NetworksViewModel.cs|_Reason",
            @"src\PodWin.Presentation\UserGuideViewModel.cs|Agent Sandboxes and opt-in MCP",
            @"src\PodWin.Presentation\UserGuideViewModel.cs|Limits",
            @"src\PodWin.Presentation\VolumesViewModel.cs|NotConnected",
            @"src\PodWin.Presentation\VolumesViewModel.cs|NotRead",
            @"src\PodWin.Presentation\VolumesViewModel.cs|Loading",
            @"src\PodWin.Presentation\VolumesViewModel.cs|Unavailable",
            @"src\PodWin.Presentation\VolumesViewModel.cs|StaleFiltered",
            @"src\PodWin.Presentation\VolumesViewModel.cs|Stale",
            @"src\PodWin.Presentation\VolumesViewModel.cs|NoMatches",
            @"src\PodWin.Presentation\VolumesViewModel.cs|NoItems",
            @"src\PodWin.Presentation\VolumeDetailsViewModel.cs|Name",
            @"src\PodWin.Presentation\VolumeDetailsViewModel.cs|Driver",
            @"src\PodWin.Presentation\VolumeDetailsViewModel.cs|Scope",
            @"src\PodWin.Presentation\VolumeDetailsViewModel.cs|Mountpoint",
            @"src\PodWin.Presentation\VolumeDetailsViewModel.cs|Created",
            .. new[] { "Name", "Id", "Image", "Created", "State", "Health", "HealthFailures", "HealthLastCheck",
                "ExitCode", "User", "WorkingDirectory",
                "NetworkMode", "Ports", "MountDestinations", "Networks" }
                .Select(property => $@"src\PodWin.Presentation\ContainerDetailsViewModel.cs|{property}"),
            @"src\PodWin.App\AgentSandboxesPage.xaml.cs|AgentSandboxLogs_",
            @"src\PodWin.App\ContainersPage.xaml.cs|WideContainers",
            @"src\PodWin.App\ContainersPage.xaml.cs|NarrowContainers",
            @"src\PodWin.App\ContainersPage.xaml.cs|ContainersConnectSession",
            @"src\PodWin.App\ContainersPage.xaml.cs|ContainersClearFilters",
            @"src\PodWin.App\ContainersPage.xaml|Auto",
            @"src\PodWin.App\ImagesPage.xaml.cs|ImagesConnectSession",
            @"src\PodWin.App\ImagesPage.xaml.cs|ImagesClearFilters",
            @"src\PodWin.App\ImagesPage.xaml.cs|ImagesEmptyStateRefresh",
            @"src\PodWin.App\ImagesPage.xaml.cs|NativeSmokeImagesSplit;Cap={};Usual={};Host={};Room={};Floor={};Result={};Viewer={};Port={};Extent={};Offset={};Clips={}",
            @"src\PodWin.App\VolumesPage.xaml.cs|WideVolumes",
            @"src\PodWin.App\VolumesPage.xaml.cs|NarrowVolumes",
            @"src\PodWin.App\NetworksPage.xaml.cs|WideNetworks",
            @"src\PodWin.App\NetworksPage.xaml.cs|NarrowNetworks",
            @"src\PodWin.App\NetworksPage.xaml.cs|NetworksConnectSession",
            @"src\PodWin.App\NetworksPage.xaml.cs|NetworksOpenSessionControls",
            @"src\PodWin.App\NetworksPage.xaml.cs|NetworksSwitchToPodWinSession",
            @"src\PodWin.App\NetworksPage.xaml.cs|NetworksEmptyStateRead",
            @"src\PodWin.App\NetworksPage.xaml.cs|NetworksClearFilters",
            @"src\PodWin.App\MainWindow.xaml.cs|PodWin.NavigationPane",
            @"src\PodWin.App\MainWindow.xaml.cs|{}:Viewport={}x{},Extent={}x{},Offset={}x{},Scrollable={}x{}",
            @"src\PodWin.App\VolumesPage.xaml.cs|VolumesConnectSession",
            @"src\PodWin.App\VolumesPage.xaml.cs|VolumesReadInventory",
            @"src\PodWin.App\VolumesPage.xaml.cs|VolumesClearFilters",
            @"src\PodWin.App\VolumeCreateDialog.xaml.cs|PrimaryButton",
            @"src\PodWin.App\VolumeCreateDialog.xaml.cs|VolumeCreateReview",
            @"src\PodWin.App\VolumeCreateDialog.xaml.cs|VolumeCreateFieldMessage",
            @"src\PodWin.App\NetworkCreateDialog.xaml.cs|PrimaryButton",
            @"src\PodWin.App\NetworkCreateDialog.xaml.cs|NetworkCreateReview",
            @"src\PodWin.App\NetworkCreateDialog.xaml.cs|NetworkCreateFieldMessage",
            @"src\PodWin.App\NetworkAttachDialog.xaml.cs|PrimaryButton",
            @"src\PodWin.App\NetworkAttachDialog.xaml.cs|NetworkAttachReview",
            @"src\PodWin.App\NetworkAttachDialog.xaml.cs|NetworkAttachFieldMessage",
            @"src\PodWin.App\MainWindow.xaml.cs|NativeSmoke;Reads={};Trace={};Theme={};CaptionTheme={};Viewport={}x{};RasterizationScale={};TextScale={};HighContrast={};OpenPaneLength={};Frame={}x{};Scrolls={};Close={};PassthroughRegions={};CaptionRegions={};Focus={};EndpointClipboard={};EndpointClipboardWrites={};Channel={}",
            @"src\PodWin.App\MainWindow.xaml.cs|NativeSmokeAccessKeyToggle",
            @"src\PodWin.App\MainWindow.xaml.cs|ContainerRunReviewDialog",
            @"src\PodWin.App\MainWindow.xaml.cs|CommandPaletteExpanded",
            @"src\PodWin.App\MainWindow.xaml.cs|CommandPaletteCompact",
            @"src\PodWin.App\MainWindow.xaml.cs|CommandPaletteExpandedSpacing",
            @"src\PodWin.App\MainWindow.xaml.cs|CommandPaletteCompactSpacing",
            @"src\PodWin.App\UserGuideDialog.xaml.cs|NativeSmokeFocusGranted",
            @"src\PodWin.App\UserGuideDialog.xaml.cs|NativeSmokeFocusRequested",
            @"src\PodWin.App\Shell\TitleBarInsetCorrection.cs|PART_LayoutRoot",
            @"src\PodWin.App\Shell\TitleBarInsetCorrection.cs|LeftPaddingColumn",
            @"src\PodWin.App\Shell\TitleBarInsetCorrection.cs|RightPaddingColumn",
            .. new[] {
                "PART_BackButton", "BackButtonVisible", "PART_PaneToggleButton", "PaneToggleButtonVisible",
                "PART_LeftHeaderPresenter", "LeftHeaderVisible", "PART_Icon", "IconVisible",
                "PART_TitleText", "TitleTextVisible", "PART_SubtitleText", "SubtitleTextVisible",
                "PART_ContentPresenterGrid", "ContentVisible",
                "PART_RightHeaderPresenter", "RightHeaderVisible",
                "BackButtonDeactivated", "PaneToggleButtonDeactivated", "LeftHeaderDeactivated",
                "IconDeactivated", "TitleTextDeactivated", "SubtitleTextDeactivated",
                "ContentDeactivated", "RightHeaderDeactivated"
            }.Select(literal => $@"src\PodWin.App\Shell\TitleBarInsetCorrection.cs|{literal}"),
            @"src\PodWin.App\DirectStartup\StartupViewModel.cs|The startup confirmation could not be shown.",
            @"src\PodWin.App\StoreStartup\LaunchAtSignInViewModel.cs|The Windows startup setting could not be read or changed.",
            @"src\PodWin.Presentation\MainViewModel.cs|Runtime discovery completed.",
            @"src\PodWin.Presentation\MainViewModel.cs|Runtime discovery failed. HResult={HResult}.",
            .. new[] { "SchemaVersion", "Theme", "Appearance", "Placement", "AgentSandboxes" }
                .Select(property => $@"src\PodWin.Presentation\SettingsStore.cs|{property}"),
        ],
        StringComparer.Ordinal);

    private static string[] UserFacingAttributes { get; } =
    [
        "Text", "Content", "Header", "Title", "PlaceholderText", "Description", "Message",
        "ToolTipService.ToolTip", "AutomationProperties.Name", "AutomationProperties.HelpText",
        "AutomationProperties.FullDescription", "PrimaryButtonText", "SecondaryButtonText",
        "CloseButtonText", "OffContent", "OnContent", "Label", "PaneTitle", "Subtitle",
        "ActionButtonContent",
    ];

    private static Regex ExceptionLine { get; } =
        new(@"\bthrow\s+new\b|\bnew\s+\w*Exception\s*\(", RegexOptions.CultureInvariant);

    private static Regex KeyStem { get; } = new(@"^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.CultureInvariant);

    private static Regex Whitespace { get; } = new(@"\s+", RegexOptions.CultureInvariant);

    [Fact]
    public void AllowlistEntriesShareOneIndentation()
    {
        var lines = File.ReadAllLines(Path.Combine(SourceTree.Root(), @"tests\PodWin.Core.Tests\LocalizationLiteralContractTests.cs"))
            .Where(line => line.TrimStart().StartsWith("@\"src\\", StringComparison.Ordinal) && line.Contains('|', StringComparison.Ordinal))
            .Select(line => line.Length - line.TrimStart().Length)
            .Distinct()
            .ToArray();

        Assert.Equal([12], lines);
    }

    [Fact]
    public void MigratedXamlFilesHaveNoUserFacingLiterals()
    {
        var keys = ResourceKeys();
        var errors = new List<string>();
        foreach (var path in MigratedXaml)
        {
            var full = Path.Combine(SourceTree.Root(), path);
            Assert.True(File.Exists(full), path);
            errors.AddRange(ScanXaml(path, File.ReadAllText(full), keys, TechnicalLiterals));
        }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void MigratedCodeFilesHaveNoUserFacingLiterals()
    {
        var keys = ResourceKeys();
        var errors = new List<string>();
        foreach (var path in MigratedCode)
        {
            var full = Path.Combine(SourceTree.Root(), path);
            Assert.True(File.Exists(full), path);
            errors.AddRange(ScanCode(path, File.ReadAllText(full), keys, TechnicalLiterals));
        }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void EveryTechnicalLiteralIsStillReportedWithoutTheAllowlist()
    {
        var keys = ResourceKeys();
        var none = new HashSet<string>(StringComparer.Ordinal);
        var reported = MigratedXaml
            .SelectMany(path => ScanXaml(path, File.ReadAllText(Path.Combine(SourceTree.Root(), path)), keys, none))
            .Concat(MigratedCode.SelectMany(path => ScanCode(path, File.ReadAllText(Path.Combine(SourceTree.Root(), path)), keys, none)))
            .ToHashSet(StringComparer.Ordinal);

        var stale = TechnicalLiterals.Where(entry => !reported.Contains(entry)).ToList();

        Assert.True(stale.Count == 0, string.Join(Environment.NewLine, stale));
    }

    [Fact]
    public void XamlScannerFlagsAttributeAndTextLiteralsButNotBindingsKeysOrAllowedText()
    {
        const string xaml = """
            <Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <StackPanel>
                <Button Content="Check for updates" AutomationProperties.Name="{x:Bind Name}" x:Uid="SomeKey" />
                <TextBlock Text="{}{Literal braces}" />
                <NavigationView PaneTitle="Menu" />
                <TextBlock><Run>Inline run</Run></TextBlock>
                <Button><Button.Content>Element text</Button.Content></Button>
                <TextBlock Text="AlreadyAKey" />
                <TextBlock Text="Allowed text" />
                <TextBlock Text="12" />
              </StackPanel>
            </Page>
            """;
        var keys = new HashSet<string>(StringComparer.Ordinal) { "AlreadyAKey" };
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "synthetic.xaml|Allowed text" };

        var errors = ScanXaml("synthetic.xaml", xaml, keys, allowed);

        Assert.Equal(
            [
                "synthetic.xaml|Check for updates",
                "synthetic.xaml|{Literal braces}",
                "synthetic.xaml|Menu",
                "synthetic.xaml|Inline run",
                "synthetic.xaml|Element text",
            ],
            errors);
    }

    [Fact]
    public void CodeScannerFlagsUserTextButNotCommentsKeysExceptionsOrAllowedText()
    {
        const string source = """"
            using var scope = Begin("Using scope");
            // Title = "Line comment";
            /* Label = "Block comment"; */
            #region Region name
            Title = "OK";
            Status = "Copied!";
            Progress = "Loading…";
            Prefix = "Error:";
            var raw = """
                Raw text block
                """;
            var verbatim = @"Say ""hi"" now";
            var nested = $"{(ready ? "Ready now" : count)} items";
            var quote = '"'; var after = "After char";
            var trailing = "Trailing text"; // "Comment text"
            var stage = strings.GetString("ImagePullStage" + stage);
            var status = strings.GetString($"DirectStartupStatus{state}");
            var missing = "Missing" + suffix;
            throw new InvalidOperationException("Thrown text");
            var dll = "user32.dll";
            var known = "AlreadyAKey";
            var allowed = "Allowed text";
            """";
        var keys = new HashSet<string>(StringComparer.Ordinal)
        {
            "AlreadyAKey", "ImagePullStageDownloading", "DirectStartupStatusEnabled",
        };
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "synthetic.cs|Allowed text" };

        var errors = ScanCode("synthetic.cs", source, keys, allowed);

        Assert.Equal(
            [
                "synthetic.cs|Using scope",
                "synthetic.cs|OK",
                "synthetic.cs|Copied!",
                "synthetic.cs|Loading…",
                "synthetic.cs|Error:",
                "synthetic.cs|Raw text block",
                "synthetic.cs|Say \"hi\" now",
                "synthetic.cs|Ready now",
                "synthetic.cs|{} items",
                "synthetic.cs|After char",
                "synthetic.cs|Trailing text",
                "synthetic.cs|Missing",
            ],
            errors);
    }

    [Fact]
    public void ResourceKeysAreUnique()
    {
        var names = LoadResources().Root!.Elements("data").Select(data => (string?)data.Attribute("name") ?? "").ToList();

        var duplicates = names.GroupBy(name => name, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();

        Assert.True(names.Count > 0);
        Assert.True(duplicates.Count == 0, string.Join(", ", duplicates));
    }

    internal static List<string> ScanXaml(string path, string xaml, ISet<string> keys, ISet<string> allowed)
    {
        var errors = new List<string>();
        foreach (var node in XDocument.Parse(xaml).DescendantNodes())
        {
            if (node is XElement element)
            {
                foreach (var attribute in element.Attributes())
                {
                    if (!UserFacingAttributes.Contains(attribute.Name.LocalName, StringComparer.Ordinal))
                        continue;
                    var value = attribute.Value;
                    if (value.StartsWith("{}", StringComparison.Ordinal))
                        value = value[2..];
                    else if (value.StartsWith('{'))
                        continue;
                    Check(value);
                }
            }
            else if (node is XText text)
            {
                Check(Whitespace.Replace(text.Value, " ").Trim());
            }
        }

        return errors;

        void Check(string value)
        {
            if (value.Count(char.IsLetter) >= 2 && !keys.Contains(value) && !allowed.Contains($"{path}|{value}"))
                errors.Add($"{path}|{value}");
        }
    }

    internal static List<string> ScanCode(string path, string source, ISet<string> keys, ISet<string> allowed)
    {
        var lines = source.Split('\n');
        var errors = new List<string>();
        foreach (var literal in CodeLexer.Literals(source))
        {
            var text = literal.Text;
            if (text.Count(char.IsLetter) < 2
                || !(text.Any(char.IsWhiteSpace) || char.IsUpper(text.First(char.IsLetter)))
                || keys.Contains(text)
                || (literal.Composed && IsKeyStem(text.Replace("{}", "", StringComparison.Ordinal), keys))
                || ExceptionLine.IsMatch(lines[literal.Line - 1])
                || allowed.Contains($"{path}|{text}"))
                continue;
            errors.Add($"{path}|{text}");
        }

        return errors;
    }

    private static bool IsKeyStem(string stem, ISet<string> keys) =>
        KeyStem.IsMatch(stem) && keys.Any(key => key.StartsWith(stem, StringComparison.Ordinal));

    private static XDocument LoadResources() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"));

    private static HashSet<string> ResourceKeys() =>
        LoadResources().Root!.Elements("data").Select(data => (string?)data.Attribute("name") ?? "").ToHashSet(StringComparer.Ordinal);

    internal readonly record struct CodeLiteral(int Line, string Text, bool Composed);

    // A small C# tokenizer: enough to find string literals while skipping comments,
    // preprocessor lines, and char literals, including strings nested in interpolations.
    private sealed class CodeLexer
    {
        private readonly string source;
        private readonly List<CodeLiteral> literals = [];
        private int index;
        private int line = 1;

        private CodeLexer(string source) => this.source = source;

        public static List<CodeLiteral> Literals(string source)
        {
            var lexer = new CodeLexer(source);
            lexer.ReadCode(inHole: false);
            return lexer.literals;
        }

        private char Peek(int offset = 0) => index + offset < source.Length ? source[index + offset] : '\0';

        private void Advance(int count = 1)
        {
            for (var step = 0; step < count && index < source.Length; step++)
            {
                if (source[index] == '\n')
                    line++;
                index++;
            }
        }

        private void ReadCode(bool inHole)
        {
            var depth = 0;
            var lineStart = !inHole;
            while (index < source.Length)
            {
                var c = Peek();
                if (c == '\n')
                {
                    lineStart = !inHole;
                    Advance();
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    Advance();
                    continue;
                }

                if (lineStart && c == '#')
                {
                    SkipToLineEnd();
                    continue;
                }

                lineStart = false;
                if (c == '/' && Peek(1) == '/')
                {
                    SkipToLineEnd();
                    continue;
                }

                if (c == '/' && Peek(1) == '*')
                {
                    Advance(2);
                    while (index < source.Length && !(Peek() == '*' && Peek(1) == '/'))
                        Advance();
                    Advance(2);
                    continue;
                }

                if (c == '\'')
                {
                    SkipCharLiteral();
                    continue;
                }

                if (TryReadString())
                    continue;

                if (inHole)
                {
                    if (c == ':' && Peek(1) == ':')
                    {
                        Advance(2);
                        continue;
                    }

                    if (c is '(' or '[' or '{')
                        depth++;
                    else if (c is ')' or ']')
                        depth--;
                    else if (c == '}' && depth-- == 0)
                        return;
                    else if (c == ':' && depth == 0)
                    {
                        while (index < source.Length && Peek() != '}')
                            Advance();
                        return;
                    }
                }

                Advance();
            }
        }

        private void SkipToLineEnd()
        {
            while (index < source.Length && Peek() != '\n')
                Advance();
        }

        private void SkipCharLiteral()
        {
            Advance();
            while (index < source.Length && Peek() is not '\'' and not '\n')
                Advance(Peek() == '\\' ? 2 : 1);
            Advance();
        }

        private bool TryReadString()
        {
            var offset = 0;
            var dollars = 0;
            var verbatim = false;
            while (true)
            {
                if (Peek(offset) == '$')
                    dollars++;
                else if (Peek(offset) == '@' && !verbatim)
                    verbatim = true;
                else
                    break;
                offset++;
            }

            if (Peek(offset) != '"')
                return false;

            var startLine = line;
            Advance(offset);
            var quotes = 0;
            while (Peek(quotes) == '"')
                quotes++;
            var interpolated = dollars > 0;
            var text = quotes >= 3 && !verbatim ? ReadRaw(quotes, interpolated) : ReadQuoted(verbatim, interpolated);

            var probe = index;
            while (probe < source.Length && char.IsWhiteSpace(source[probe]))
                probe++;
            var composed = (probe < source.Length && source[probe] == '+')
                || (interpolated && text.Contains("{}", StringComparison.Ordinal));
            literals.Add(new CodeLiteral(startLine, text, composed));
            return true;
        }

        private string ReadRaw(int quotes, bool interpolated)
        {
            Advance(quotes);
            var text = new StringBuilder();
            while (index < source.Length)
            {
                if (Peek() == '"')
                {
                    var run = 0;
                    while (Peek(run) == '"')
                        run++;
                    Advance(run);
                    if (run >= quotes)
                        break;
                    text.Append('"', run);
                    continue;
                }

                text.Append(Peek());
                Advance();
            }

            var result = Whitespace.Replace(text.ToString(), " ").Trim();
            return interpolated ? Regex.Replace(result, @"\{+[^{}]*\}+", "{}") : result;
        }

        private string ReadQuoted(bool verbatim, bool interpolated)
        {
            Advance();
            var text = new StringBuilder();
            while (index < source.Length)
            {
                var c = Peek();
                if (c == '"')
                {
                    if (verbatim && Peek(1) == '"')
                    {
                        text.Append('"');
                        Advance(2);
                        continue;
                    }

                    Advance();
                    break;
                }

                if (!verbatim && c == '\n')
                    break;

                if (!verbatim && c == '\\')
                {
                    text.Append(c).Append(Peek(1));
                    Advance(2);
                    continue;
                }

                if (interpolated && c == '{')
                {
                    if (Peek(1) == '{')
                    {
                        text.Append('{');
                        Advance(2);
                        continue;
                    }

                    Advance();
                    ReadCode(inHole: true);
                    Advance();
                    text.Append("{}");
                    continue;
                }

                if (interpolated && c == '}' && Peek(1) == '}')
                {
                    text.Append('}');
                    Advance(2);
                    continue;
                }

                text.Append(c);
                Advance();
            }

            return text.ToString();
        }
    }
}