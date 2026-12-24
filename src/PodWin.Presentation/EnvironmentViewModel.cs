using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class EnvironmentViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private bool discoveryFailed;
    private bool discoveryCompleted;
    private string? inventoryProblemKey;
    private string? podWinVersion;
    private RuntimeChannel channel = RuntimeChannel.Unknown;
    private PodWin.Core.RuntimeEnvironment? environment;
    private PrerequisiteFailure[] prerequisiteFailures = [];
    private RuntimeSession? connectedSession;
    private Inventory? inventory;
    private ContainerInventoryState inventoryState = ContainerInventoryState.Unknown;
    private SessionStatusInput? sessionStatusInput;
    private RuntimeSession? ownedSession;
    private bool canUseRuntime;
    private bool runtimeUnavailableOnThisPc;
    private string? nativeRuntimeVersion;
    private RuntimeCapabilityContext capabilityContext = new(
        null, null, WslcSdk.PackageVersion, System.Environment.OSVersion.Version.Build,
        HostArchitecture.Current(),
        RuntimeChannel.Unknown);

    public EnvironmentViewModel(IUiStrings strings, ManagedPolicyViewModel? managed = null)
    {
        this.strings = strings;
        Managed = managed ?? new ManagedPolicyViewModel(strings, new ManagedPolicy(ManagedPolicy.NothingSet));
        ApplyDiscovery(null);
        ApplyInventory(null, null, ContainerInventoryState.Unknown);
    }

    /// <summary>The section <b>Managed by your organization</b>. It is on the page only when a policy is set.</summary>
    public ManagedPolicyViewModel Managed { get; }

    [ObservableProperty]
    public partial string WslVersion { get; private set; } = "";

    [ObservableProperty]
    public partial string ClientVersion { get; private set; } = "";

    [ObservableProperty]
    public partial string ManagerVersion { get; private set; } = "";

    [ObservableProperty]
    public partial string SessionsText { get; private set; } = "";

    [ObservableProperty]
    public partial string SessionState { get; private set; } = "";

    [ObservableProperty]
    public partial string SessionStateLayoutText { get; private set; } = "";

    [ObservableProperty]
    public partial string ContainerCount { get; private set; } = "";

    [ObservableProperty]
    public partial string ContainerCountLayoutText { get; private set; } = "";

    [ObservableProperty]
    public partial string ImageCount { get; private set; } = "";

    [ObservableProperty]
    public partial string ImageCountLayoutText { get; private set; } = "";

    [ObservableProperty]
    public partial string StatusMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsStatusVisible { get; private set; }

    [ObservableProperty]
    public partial bool IsClientVersionMeasured { get; private set; }

    [ObservableProperty]
    public partial bool IsManagerVersionMeasured { get; private set; }

    [ObservableProperty]
    public partial bool IsSessionListMeasured { get; private set; }

    [ObservableProperty]
    public partial bool IsSessionStateMeasured { get; private set; }

    [ObservableProperty]
    public partial bool IsInventoryMeasured { get; private set; }

    [ObservableProperty]
    public partial string CopyDiagnosticsStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsCopyDiagnosticsStatusVisible { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentSessionRow> Sessions { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasSessions { get; private set; }

    [ObservableProperty]
    public partial bool IsDiscoverVisible { get; private set; }

    [ObservableProperty]
    public partial bool IsDiscoverEnabled { get; private set; }

    [ObservableProperty]
    public partial string DiscoveryActionLabel { get; private set; } = "";

    [ObservableProperty]
    public partial string? DiscoveryHelpText { get; private set; }

    [ObservableProperty]
    public partial bool IsDiscoveryHelpVisible { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<EnvironmentCapabilityRow> Capabilities { get; private set; } = [];

    public string DiscoveryAccessKey => strings.GetString("EnvironmentDiscoverAccessKey");

    public string StatusTitle => strings.GetString("EnvironmentStatusTitle");
    public string VolumeStatus => runtimeUnavailableOnThisPc
        ? strings.GetString("EnvironmentRuntimeUnavailableValue")
        : strings.GetString("EnvironmentNotInInventory");
    public string NetworkStatus => runtimeUnavailableOnThisPc
        ? strings.GetString("EnvironmentRuntimeUnavailableValue")
        : strings.GetString("EnvironmentNotInInventory");
    public string UsageStatus => runtimeUnavailableOnThisPc
        ? strings.GetString("EnvironmentRuntimeUnavailableValue")
        : strings.GetString("EnvironmentUsageUnknown");
    public string CopyDiagnosticsAction => strings.GetString("EnvironmentCopyDiagnosticsAction");

    public void ConfigureDiagnostics(
        string? version, RuntimeChannel distributionChannel,
        RuntimeCapabilityContext? observedContext = null)
    {
        podWinVersion = version;
        channel = distributionChannel;
        capabilityContext = (observedContext ?? capabilityContext) with { Channel = distributionChannel };
        ProjectCapabilities();
    }

    public void ApplyDiscovery(
        PodWin.Core.RuntimeEnvironment? environment,
        bool failed = false,
        IReadOnlyList<PrerequisiteFailure>? failures = null)
    {
        this.environment = environment;
        nativeRuntimeVersion = null;
        discoveryCompleted = environment is not null;
        discoveryFailed = failed;
        prerequisiteFailures = failed ? failures?.ToArray() ?? [] : [];
        runtimeUnavailableOnThisPc = failed && prerequisiteFailures.Length > 0 &&
            prerequisiteFailures.All(failure => failure == PrerequisiteFailure.UnsupportedArchitecture);
        var unavailable = strings.GetString(runtimeUnavailableOnThisPc
            ? "EnvironmentRuntimeUnavailableValue"
            : failed ? "EnvironmentDiscoveryFailedValue" : "EnvironmentNotReadYet");
        WslVersion = runtimeUnavailableOnThisPc
            ? unavailable
            : strings.GetString("EnvironmentWslVersionUnknown");
        ClientVersion = environment is null ? unavailable : DisplayVersion(environment.ClientVersion);
        ManagerVersion = environment is null ? unavailable : DisplayVersion(environment.ManagerVersion);
        IsClientVersionMeasured = environment is not null && !string.IsNullOrWhiteSpace(environment.ClientVersion);
        IsManagerVersionMeasured = environment is not null && !string.IsNullOrWhiteSpace(environment.ManagerVersion);
        IsSessionListMeasured = environment is not null;
        ProjectSessions();
        StatusMessage = strings.GetString(runtimeUnavailableOnThisPc
            ? "EnvironmentRuntimeUnavailableMessage"
            : environment is not null
                ? "EnvironmentDiscoverySucceeded"
                : failed ? "EnvironmentDiscoveryFailed" : "EnvironmentNotReadYet");
        if (!failed && inventoryProblemKey is not null)
            StatusMessage = strings.GetString(inventoryProblemKey);
        IsStatusVisible = !runtimeUnavailableOnThisPc && (failed || inventoryProblemKey is not null);
        OnPropertyChanged(nameof(VolumeStatus));
        OnPropertyChanged(nameof(NetworkStatus));
        OnPropertyChanged(nameof(UsageStatus));
        capabilityContext = capabilityContext with
        {
            ClientVersion = environment?.ClientVersion,
            InstalledRuntimeVersion = null
        };
        ProjectCapabilities();
    }

    /// <summary>Supplies the observed native runtime version, or null, to SDK-owner rows.</summary>
    public void ApplyNativeRuntime(string? observedVersion)
    {
        nativeRuntimeVersion = observedVersion;
        ProjectCapabilities();
    }

    public void ApplyInventory(
        RuntimeSession? session,
        Inventory? inventory,
        ContainerInventoryState state)
    {
        connectedSession = session;
        this.inventory = inventory;
        inventoryState = state;
        SessionState = runtimeUnavailableOnThisPc
            ? strings.GetString("EnvironmentRuntimeUnavailableValue")
            : session is null
                ? strings.GetString("EnvironmentNotConnected")
                : string.Format(CultureInfo.CurrentCulture, strings.GetString("EnvironmentConnectedTo"), session.Name);

        IsSessionStateMeasured = session is not null;
        IsInventoryMeasured = inventory is not null && state == ContainerInventoryState.Ready;
        ContainerCount = FormatCount(inventory?.Containers.Count,
            "EnvironmentContainerCount", "EnvironmentContainerCountOne", state);
        ImageCount = FormatCount(inventory?.Images.Count,
            "EnvironmentImageCount", "EnvironmentImageCountOne", state);
        if (session is not null || string.IsNullOrEmpty(SessionStateLayoutText))
            SessionStateLayoutText = SessionState;
        if (inventory is not null || string.IsNullOrEmpty(ContainerCountLayoutText))
            ContainerCountLayoutText = ContainerCount;
        if (inventory is not null || string.IsNullOrEmpty(ImageCountLayoutText))
            ImageCountLayoutText = ImageCount;
        if (runtimeUnavailableOnThisPc)
        {
            ContainerCount = ImageCount = strings.GetString("EnvironmentRuntimeUnavailableValue");
            inventoryProblemKey = null;
            StatusMessage = strings.GetString("EnvironmentRuntimeUnavailableMessage");
            IsStatusVisible = false;
            ProjectSessions();
            return;
        }
        inventoryProblemKey = state switch
        {
            ContainerInventoryState.Failed => "EnvironmentInventoryFailed",
            ContainerInventoryState.Stale => "EnvironmentInventoryStale",
            _ => null,
        };
        if (discoveryFailed)
            StatusMessage = strings.GetString("EnvironmentDiscoveryFailed");
        else if (inventoryProblemKey is not null)
            StatusMessage = strings.GetString(inventoryProblemKey);
        else if (state == ContainerInventoryState.Loading)
            StatusMessage = strings.GetString("EnvironmentInventoryReading");
        else if (state == ContainerInventoryState.Ready)
            StatusMessage = strings.GetString("EnvironmentInventoryRead");
        else if (session is null)
            StatusMessage = strings.GetString(discoveryCompleted
                ? "EnvironmentDiscoverySucceeded"
                : discoveryFailed ? "EnvironmentDiscoveryFailed" : "EnvironmentNotReadYet");
        IsStatusVisible = !runtimeUnavailableOnThisPc && (discoveryFailed || inventoryProblemKey is not null);
        ProjectSessions();
        ProjectCapabilities();
    }

    public string BuildDiagnosticsText() =>
        EnvironmentDiagnosticsText.Build(strings, new EnvironmentDiagnosticsInput(
            podWinVersion,
            channel,
            System.Environment.OSVersion.Version,
            RuntimeInformation.OSArchitecture,
            RuntimeInformation.ProcessArchitecture,
            environment,
            prerequisiteFailures,
            discoveryFailed,
            connectedSession,
            inventory,
            inventoryState,
            Capabilities.Select(row => row.Summary).ToArray(),
            Managed.Diagnostics));

    public void ReportDiagnosticsCopy(bool copied)
    {
        // Every press is confirmed, so the same result is new again after it is cleared.
        IsCopyDiagnosticsStatusVisible = false;
        CopyDiagnosticsStatus = "";
        CopyDiagnosticsStatus = strings.GetString(copied
            ? "EnvironmentCopyDiagnosticsCopied"
            : "EnvironmentCopyDiagnosticsFailed");
        IsCopyDiagnosticsStatusVisible = true;
    }

    public void ApplySessionActions(
        SessionStatusInput input,
        string discoveryActionLabel,
        bool runtimeAvailable,
        RuntimeSession? ownedTarget)
    {
        ArgumentNullException.ThrowIfNull(input);
        sessionStatusInput = input;
        canUseRuntime = runtimeAvailable;
        ownedSession = ownedTarget;
        var actions = EnvironmentActions.For(input, runtimeAvailable);
        DiscoveryActionLabel = discoveryActionLabel;
        IsDiscoverVisible = actions.IsDiscoverVisible;
        IsDiscoverEnabled = actions.IsDiscoverEnabled;
        IsDiscoveryHelpVisible = input.ConnectedSessionName is not null;
        DiscoveryHelpText = IsDiscoveryHelpVisible
            ? strings.GetString("EnvironmentDiscoverDisabledHelp")
            : null;
        ProjectSessions();
        ProjectCapabilities();
    }

    private void ProjectCapabilities()
    {
        var channelPolicy = channel is RuntimeChannel.Direct or RuntimeChannel.Store
            ? new PodWinChannelCapabilities(channel)
            : null;
        var ownerIsConfirmedRunning =
            ownedSession is not null &&
            connectedSession == ownedSession &&
            sessionStatusInput?.ConnectedIsOwned == true &&
            sessionStatusInput.OwnedState == PodWin.Core.SessionState.Running;
        var observedContext = capabilityContext with
        {
            Channel = channel,
            InstalledRuntimeVersion = nativeRuntimeVersion
        };
        Capabilities = EnvironmentCapabilities.Project(
            strings, observedContext,
            channelPolicy?.SupportsImagePull == true,
            channelPolicy?.SupportsAgentSandboxes == true,
            ownerIsConfirmedRunning,
            observedContext);
    }

    private void ProjectSessions()
    {
        if (environment is null)
        {
            HasSessions = false;
            Sessions = [];
            SessionsText = strings.GetString(runtimeUnavailableOnThisPc
                ? "EnvironmentRuntimeUnavailableValue"
                : discoveryFailed ? "EnvironmentDiscoveryFailedValue" : "EnvironmentNotReadYet");
            return;
        }

        var owned = ownedSession ?? (sessionStatusInput?.ConnectedIsOwned == true ? connectedSession : null);
        var externalSessions = environment.Sessions
            .Where(session => session != owned)
            .ToArray();
        HasSessions = externalSessions.Length > 0;
        SessionsText = externalSessions.Length == 0
            ? strings.GetString(sessionStatusInput?.ConnectedIsOwned == true
                ? "EnvironmentNoExternalSessionsConnected"
                : "EnvironmentNoSessions")
            : string.Join(Environment.NewLine, externalSessions.Select(session =>
                string.Format(CultureInfo.CurrentCulture, strings.GetString("EnvironmentSessionRow"),
                    session.Name, session.Id)));
        var actions = sessionStatusInput is null
            ? new EnvironmentActionState(false, false, false, false, false)
            : EnvironmentActions.For(sessionStatusInput, canUseRuntime);
        Sessions = externalSessions.Select(session =>
        {
            var isConnected = connectedSession == session;
            return new EnvironmentSessionRow(
                session,
                string.Format(CultureInfo.CurrentCulture,
                    strings.GetString("EnvironmentSessionId"), session.Id),
                strings.GetString("EnvironmentSessionConnected"),
                isConnected,
                actions.IsConnectVisible && !isConnected,
                actions.IsConnectEnabled && !isConnected,
                isConnected,
                actions.IsDisconnectEnabled && isConnected,
                strings.GetString("EnvironmentSessionConnectAction"),
                string.Format(CultureInfo.CurrentCulture,
                    strings.GetString("EnvironmentSessionConnectAccessibleName"), session.Name),
                strings.GetString("EnvironmentSessionDisconnectAction"),
                string.Format(CultureInfo.CurrentCulture,
                    strings.GetString("EnvironmentSessionDisconnectAccessibleName"), session.Name));
        }).ToArray();
    }

    private string DisplayVersion(string? version) =>
        string.IsNullOrWhiteSpace(version)
            ? strings.GetString("EnvironmentNotReported")
            : version;

    private string FormatCount(int? count, string pluralKey, string singularKey, ContainerInventoryState state)
    {
        if (count is null)
            return strings.GetString(state is ContainerInventoryState.Failed or ContainerInventoryState.Stale
                ? "EnvironmentInventoryUnknown"
                : "EnvironmentNotReadYet");
        var knownCount = CountText.Format(count.Value, singularKey, pluralKey, strings);
        return state is ContainerInventoryState.Stale or ContainerInventoryState.Loading
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("EnvironmentCountStale"), knownCount)
            : knownCount;
    }
}

public sealed record EnvironmentSessionRow(
    RuntimeSession Session,
    string IdText,
    string ConnectedText,
    bool IsConnected,
    bool IsConnectVisible,
    bool IsConnectEnabled,
    bool IsDisconnectVisible,
    bool IsDisconnectEnabled,
    string ConnectText,
    string ConnectAccessibleName,
    string DisconnectText,
    string DisconnectAccessibleName);
