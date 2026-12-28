using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Core.Archives;
using PodWin.Core.Catalog;
using PodWin.Core.Contracts;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.App;

internal enum NativeSmokeOwnedScenario { Refuse, Succeed, StartFails, LateTermination }

internal enum NativeSmokeAgentSandboxScenario
{
    Unavailable, Disabled, Serving, ServingPopulated, Kill, McpEnable, OperationConsent, Destinations, Listing
}

internal enum NativeSmokeHumanSandboxTrialScenario
{
    None, FullFlow, Decline, Busy, Timeout, Stop, AgentListenerOff, Probes
}

// Immutable-per-read snapshot of the agent sandbox MCP state; no listener or pipe backs it.
// Only opt-in scenario operations replace its synthetic state.
internal sealed record NativeSmokeAgentSandboxSnapshot(
    AgentMcpState State, bool IsEnabled, string Status, string ClientConfiguration,
    ImmutableArray<SandboxInstance> Sandboxes = default,
    ImmutableDictionary<Guid, SandboxConfig>? Configurations = null,
    ImmutableDictionary<Guid, long>? OutputBytesUsed = null,
    ImmutableDictionary<Guid, SandboxNetworkStatus>? NetworkStatuses = null)
{
    internal ImmutableArray<SandboxInstance> SandboxList => Sandboxes.IsDefault ? [] : Sandboxes;
}

internal sealed class NativeSmokeAgentOperationConsentScenario(
    AgentSandboxSession session, ISandboxManager manager, NativeSmokeRuntime runtime)
{
    internal bool IsEnabled => runtime.IsAgentOperationConsent;

    internal async Task RunAsync(CancellationToken token)
    {
        if (!IsEnabled)
            return;
        token.ThrowIfCancellationRequested();
        session.SetEnabled(true);
        try
        {
            foreach (var request in Requests)
            {
                if (request.WaitForAppearance is { } appearance)
                    await runtime.WaitForSavedAppearanceAsync(appearance, token);
                runtime.SetAgentOperationDestinations(request.Destinations);
                try
                {
                    switch (request.Operation)
                    {
                        case SandboxOperation.Create:
                            await manager.CreateAsync(request.Config ?? NativeSmokeRuntime.AgentOperationConfig, token);
                            break;
                        case SandboxOperation.Execute:
                            await manager.ExecuteAsync(request.Id, request.Argv, token);
                            break;
                        case SandboxOperation.Destroy:
                            await manager.DestroyAsync(request.Id, token);
                            break;
                        default:
                            throw new InvalidOperationException("The NativeSmoke operation request is unsupported.");
                    }
                }
                catch (SandboxConsentRequiredException) { }
            }
        }
        finally
        {
            runtime.SetAgentOperationDestinations(false);
        }
    }

    // The first three requests are the dialogs that ship while the switch is off: a Create with its hosts in a field, Execute and
    // Destroy, as the journey has always asked for them. The Create requests after them name hosts so that the destinations
    // layout shows a mixed request, the same mixed request again in Light and in Dark (the journey chooses each theme in the
    // pause before it), a request for a host that is not allowed, a request without a network, and last the allowed request
    // that the journey accepts.
    internal static ImmutableArray<NativeSmokeAgentOperationRequest> Requests =>
    [
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationConfig, Destinations: false),
        new(SandboxOperation.Execute, NativeSmokeRuntime.AgentOperationExistingId,
            NativeSmokeRuntime.AgentOperationArgv, Destinations: false),
        new(SandboxOperation.Destroy, NativeSmokeRuntime.AgentOperationExistingId, [], Destinations: false),
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationMixedConfig),
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationMixedConfig, WaitForAppearance: Appearance.Light),
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationMixedConfig, WaitForAppearance: Appearance.Dark),
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationNotAllowedConfig),
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationNoNetworkConfig),
        new(SandboxOperation.Create, NativeSmokeRuntime.AgentOperationCreateId, [],
            NativeSmokeRuntime.AgentOperationAllowedConfig)
    ];
}

internal sealed record NativeSmokeAgentOperationRequest(
    SandboxOperation Operation, Guid Id, ImmutableArray<string> Argv, SandboxConfig? Config = null,
    bool Destinations = true, Appearance? WaitForAppearance = null);

internal sealed class NativeSmokeSandboxOperationGate(
    Func<ISandboxAuthorizer> authorizer, NativeSmokeRuntime runtime)
{
    internal async Task<T> RunAsync<T>(SandboxOperation operation, SandboxConfig config, Guid id,
        ImmutableArray<string> argv, Func<T> action, CancellationToken token)
    {
        await using var authorization = await authorizer().AuthorizeAsync(
            operation, config, id, argv, token) ??
            throw new SandboxConsentRequiredException("Consent was not granted.");
        var result = action();
        runtime.RecordAgentSandboxOperation(operation);
        return result;
    }

    internal async Task RunAsync(SandboxOperation operation, SandboxConfig config, Guid id,
        ImmutableArray<string> argv, Action action, CancellationToken token)
    {
        await using var authorization = await authorizer().AuthorizeAsync(
            operation, config, id, argv, token) ??
            throw new SandboxConsentRequiredException("Consent was not granted.");
        action();
        runtime.RecordAgentSandboxOperation(operation);
    }
}

internal enum NativeSmokeSandboxSlotOwner { None, Agent, Human }

internal sealed class NativeSmokeSandboxSlot
{
    private int owner;

    internal bool TryClaim(NativeSmokeSandboxSlotOwner claimant) =>
        Interlocked.CompareExchange(ref owner, (int)claimant, (int)NativeSmokeSandboxSlotOwner.None) ==
            (int)NativeSmokeSandboxSlotOwner.None;

    internal bool IsOwnedBy(NativeSmokeSandboxSlotOwner expected) =>
        Volatile.Read(ref owner) == (int)expected;

    internal bool RejectCrossAdmission(NativeSmokeSandboxSlotOwner claimant)
    {
        var current = Volatile.Read(ref owner);
        return current != (int)NativeSmokeSandboxSlotOwner.None && current != (int)claimant;
    }

    internal void Release(NativeSmokeSandboxSlotOwner claimant) =>
        Interlocked.CompareExchange(ref owner, (int)NativeSmokeSandboxSlotOwner.None, (int)claimant);
}

// Excluded from every configuration except NativeSmoke; arguments only select fake scenarios.
// The Direct-only update feed fake is the other part of this class, in DirectUpdates\NativeSmokeUpdateBackend.cs.
internal sealed partial class NativeSmokeRuntime(
    bool prerequisiteRetry = false, NativeSmokeOwnedScenario ownedScenario = NativeSmokeOwnedScenario.Refuse,
    bool largeInventory = false, bool volumesScenario = false, bool offscreenPlacement = false,
    bool longSessionName = false, bool consentPreview = false,
    NativeSmokeAgentSandboxScenario agentSandboxScenario = NativeSmokeAgentSandboxScenario.Unavailable,
    TimeSpan? lateTerminationDelayOverride = null,
    TaskCompletionSource? lateTerminationGateOverride = null, bool retainedReusable = false,
    bool updateRestart = false, bool updateRestartFailure = false, Action<string>? updateApplyDiagnostic = null,
    bool retainedSandboxStorage = false, bool unknownArchitecture = false, bool containerActions = false,
    bool imageRemove = false, bool imagePrune = false, bool containerStart = false,
    bool eventsScenario = false, bool imageTag = false, bool emptyPicker = false,
    NativeSmokeHumanSandboxTrialScenario humanSandboxTrialScenario =
        NativeSmokeHumanSandboxTrialScenario.None,
    bool newerWslc = false,
    bool containerRun = false, bool sandboxDestinations = false,
    TimeProvider? containerRunTimeProvider = null, bool imageLoad = false,
    RuntimeChannel channel = RuntimeChannel.Direct, bool containerHealth = false, bool pullAndRun = false,
    string? containerCopyRoot = null, bool sessionSwitchConnectFailure = false,
    bool sessionSwitch = false, bool containerShell = false, bool ownedSessionLaunch = false, bool imagePicker = false,
    bool storageInsights = false, bool listing = false, bool cleanup = false)
    : ICommandRunner, ISettingsStore, ISessionStorage, ISessionOwnerFactory, IRuntimePrerequisites,
    IPrivateStorageRepairer, IClipboardTextWriter
{
    public Task<PrivateStorageRepairResult> RepairAsync(
        string path, CancellationToken cancellationToken) =>
        Task.FromResult(new PrivateStorageRepairResult(false, PrivateStorageRepairFailure.Failed));

    internal const string PrerequisiteRetryArgument = "--native-smoke-prerequisite-retry";
    internal const string NewerWslcArgument = "--native-smoke-newer-wslc";
    internal const string UnknownArchitectureArgument = "--native-smoke-unknown-architecture";
    internal const string ContainerRunArgument = "--native-smoke-container-run";
    internal const string PullAndRunArgument = "--native-smoke-pull-and-run";
    internal const string ContainerShellArgument = "--native-smoke-container-shell";
    internal const string OwnedSessionArgument = "--native-smoke-owned-session";
    internal const string OwnedStartFailureArgument = "--native-smoke-owned-start-failure";
    internal const string LateTerminationArgument = "--native-smoke-late-termination";
    internal const string LargeInventoryArgument = "--native-smoke-large-inventory";
    internal const string VolumesArgument = "--native-smoke-volumes";
    internal const string ContainerActionsArgument = "--native-smoke-container-actions";
    // Adds one container for each health state to the default list. -ContainerActions always has them.
    internal const string ContainerHealthArgument = "--native-smoke-container-health";
    internal const string ImageRemoveArgument = "--native-smoke-image-remove";
    internal const string ImagePruneArgument = "--native-smoke-image-prune";
    internal const string ContainerStartArgument = "--native-smoke-container-start";
    internal const string EventsArgument = "--native-smoke-events";
    internal const string ImageTagArgument = "--native-smoke-image-tag";
    internal const string ImageLoadArgument = "--native-smoke-image-load";
    internal const string EmptyPickerArgument = "--native-smoke-empty-picker";
    internal const string SessionSwitchArgument = "--native-smoke-session-switch";
    internal const string SessionSwitchConnectFailureArgument = "--native-smoke-session-switch-connect-failure";
    internal const int LargeInventoryRows = 1000;
    internal const int VolumeInventoryRows = 40;
    internal const string LongSessionNameArgument = "--native-smoke-long-session-name";
    // One unbroken 96-character token; only its Connect consent is opened, and no runtime command is accepted for it.
    public const string LongSessionName = "UISmokeLongUnbrokenSessionName0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZTAIL";
    internal const string ConsentPreviewArgument = "--native-smoke-consent-preview";
    internal const string UpdateRestartArgument = "--native-smoke-update-restart";
    internal const string UpdateRestartFailureArgument = "--native-smoke-update-restart-failure";
    internal const string UpdateApplyMarker = "NativeSmoke: fake update apply-on-exit requested.";
    internal const string UpdateApplyRefusedMarker = "NativeSmoke: fake update apply-on-exit refused.";
    internal const string AgentSandboxesDisabledArgument = "--native-smoke-agent-sandboxes-disabled";
    internal const string AgentSandboxesServingArgument = "--native-smoke-agent-sandboxes-serving";
    // Serving plus a fixed set of fake sandbox cards; nothing real is created, listed, or mutated.
    internal const string AgentSandboxesPopulatedArgument = "--native-smoke-agent-sandboxes-populated";
    // Serving plus two fake cards: one exact stop succeeds and one fails without deletion.
    internal const string AgentSandboxesKillArgument = "--native-smoke-agent-sandboxes-kill";
    // Disabled for each fresh launch; the scenario may opt into one synthetic serving listener.
    internal const string AgentSandboxesMcpEnableArgument = "--native-smoke-agent-sandboxes-mcp-enable";
    internal const string AgentOperationConsentArgument = "--native-smoke-agent-operation-consent";
    internal const string SandboxDestinationsArgument = "--native-smoke-sandbox-destinations";
    internal const string StorageInsightsArgument = "--native-smoke-storage-insights";
    internal const string HumanSandboxTrialFullFlowArgument = "--native-smoke-human-trial-full";
    internal const string HumanSandboxTrialDeclineArgument = "--native-smoke-human-trial-decline";
    internal const string HumanSandboxTrialBusyArgument = "--native-smoke-human-trial-busy";
    internal const string HumanSandboxTrialTimeoutArgument = "--native-smoke-human-trial-timeout";
    internal const string HumanSandboxTrialStopArgument = "--native-smoke-human-trial-stop";
    internal const string HumanSandboxTrialListenerOffArgument = "--native-smoke-human-trial-listener-off";
    // The review offers every fixed command, and the fake answers each one. Its image has no df.
    internal const string HumanSandboxTrialProbesArgument = "--native-smoke-human-trial-probes";
    // Obviously fake endpoint values; the fake never opens this pipe or launches this path.
    internal const string SyntheticAgentPipeName = "podwin-nativesmoke-synthetic-pipe";
    internal const string SyntheticAgentAppExecutable = @"NativeSmoke:\Synthetic\PodWin.exe";
    // The sidecar command of each channel. A Direct client starts the bare sidecar name. A Store client starts the
    // execution alias that comes with the package, so the Store fixture shows the alias, not the Direct name.
    internal const string SyntheticDirectAgentCommand = "PodWin.McpServer.exe";
    internal const string SyntheticStoreAgentCommand = @"NativeSmoke:\Synthetic\podwin-mcp.exe";
    internal static string SyntheticAgentCommandFor(RuntimeChannel channel) =>
        channel == RuntimeChannel.Store ? SyntheticStoreAgentCommand : SyntheticDirectAgentCommand;
    private static readonly string[] syntheticAgentArguments =
        ["--pipe", SyntheticAgentPipeName, "--app-executable", SyntheticAgentAppExecutable];
    // Every text that a configuration copy puts on the fake clipboard; the fake refuses anything else.
    internal static IEnumerable<string> SyntheticConfigurationTexts(RuntimeChannel channel) =>
        Enum.GetValues<McpClientFormat>().Select(format =>
            McpClientConfigurations.Build(format, SyntheticAgentCommandFor(channel), syntheticAgentArguments));
    internal static readonly Guid AgentSandboxKillSuccessId = Guid.Parse("12345678-0000-0000-0000-000000000001");
    internal static readonly Guid AgentSandboxKillFailureId = Guid.Parse("12345678-0000-0000-0000-000000000002");
    internal static readonly Guid AgentOperationCreateId = Guid.Parse("95a95a95-0000-0000-0000-000000000001");
    internal static readonly Guid AgentOperationExistingId = Guid.Parse("95a95a95-0000-0000-0000-000000000002");
    internal static readonly SandboxConfig AgentOperationConfig = new(
        "ubuntu:24.04", new NetworkPolicy(["api.github.com"]),
        new SandboxLimits(600, 30, 1024, cumulativeOutputBudgetBytes: 2048), 2, 1024);
    // An agent names hosts that the seeded person did not allow. The config holds only what was allowed, and the request
    // keeps what was asked for, as the MCP tools record it.
    internal const string AgentOperationUnallowedHost = "internal.example.com";
    internal static readonly SandboxConfig AgentOperationMixedConfig = RequestedAgentConfig(
        ["api.github.com"], ["api.github.com", AgentOperationUnallowedHost]);
    internal static readonly SandboxConfig AgentOperationNotAllowedConfig = RequestedAgentConfig(
        [], [AgentOperationUnallowedHost]);
    internal static readonly SandboxConfig AgentOperationNoNetworkConfig = RequestedAgentConfig([], []);
    // The allowed request that the journey accepts: the person allowed this host and the agent asked for exactly it.
    internal static readonly SandboxConfig AgentOperationAllowedConfig = RequestedAgentConfig(
        ["api.github.com"], ["api.github.com"]);
    internal static bool IsAgentOperationCreateConfig(SandboxConfig config) =>
        config == AgentOperationConfig || ReferenceEquals(config, AgentOperationMixedConfig) ||
        ReferenceEquals(config, AgentOperationNotAllowedConfig) ||
        ReferenceEquals(config, AgentOperationNoNetworkConfig) ||
        ReferenceEquals(config, AgentOperationAllowedConfig);
    private static SandboxConfig RequestedAgentConfig(string[] allowed, string[] requested)
    {
        var config = new SandboxConfig(
            "ubuntu:24.04", new NetworkPolicy(allowed),
            new SandboxLimits(600, 30, 1024, cumulativeOutputBudgetBytes: 2048), 2, 1024);
        SandboxRequestedDestinations.Record(config, [.. requested]);
        return config;
    }
    internal static readonly ImmutableArray<string> AgentOperationArgv =
        ["/usr/bin/printf", "%s", "native-smoke-execute"];
    internal static readonly Guid RetainedSandboxStorageA = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    internal static readonly Guid RetainedSandboxStorageB = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
    // The second set of the storage scenario, listed once its first journey ended with the partial removal of B: F and H
    // can be removed, and G changes after its review, so that its removal is refused.
    internal static readonly Guid RetainedSandboxStorageF = Guid.Parse("d5e6f7a8-4444-4555-8666-c77788889999");
    internal static readonly Guid RetainedSandboxStorageG = Guid.Parse("e6f7a8b9-5555-4666-9777-d888999900aa");
    internal static readonly Guid RetainedSandboxStorageH = Guid.Parse("f7a8b9c0-6666-4777-a888-e99900aabbbb");
    internal const string SingleInstanceArgument = "--native-smoke-single-instance";
    internal const string OffscreenPlacementArgument = "--native-smoke-offscreen-placement";
    internal const string RetainedReusableArgument = "--native-smoke-retained-reusable";
    internal const string RetainedSandboxStorageArgument = "--native-smoke-retained-sandbox-storage";
    internal const string PseudoLocaleArgument = "--native-smoke-pseudo-locale";
    internal const string LanguageArgument = "--native-smoke-language";
    internal const string RightToLeftArgument = "--native-smoke-rtl";
    internal const string CrashPreviewArgument = "--native-smoke-crash-preview=";
    internal const string PseudoLocaleTag = "qps-ploc";
    internal const string OwnedStoragePath = @"NativeSmoke:\Sessions\PodWin";
    internal static string? ResolveLanguageOverride(IReadOnlyList<string> arguments)
    {
        var language = FindLanguageOverride(arguments);
        var pseudoLocale = arguments.Contains(PseudoLocaleArgument, StringComparer.Ordinal);
        if (pseudoLocale && language is not null &&
            !string.Equals(language, PseudoLocaleTag, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select only one NativeSmoke language override.");

        return pseudoLocale ? PseudoLocaleTag : language;
    }

    private static string? FindLanguageOverride(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var prefix = LanguageArgument + "=";
            string? language;
            if (argument.StartsWith(prefix, StringComparison.Ordinal))
                language = argument[prefix.Length..];
            else if (argument == LanguageArgument)
                language = index + 1 < arguments.Count
                    ? arguments[index + 1]
                    : throw new ArgumentException("The NativeSmoke language override is missing.");
            else
                continue;

            if (string.IsNullOrWhiteSpace(language))
                throw new ArgumentException("The NativeSmoke language override is empty.");
            return language;
        }

        return null;
    }

    internal static SessionCreationRequest OwnedRequest { get; } = new("PodWin", 2, 2048);
    // The channel this build compiles. The test project has no channel symbol and keeps the Direct fixture.
#if PODWIN_STORE
    internal const RuntimeChannel BuildChannel = RuntimeChannel.Store;
#else
    internal const RuntimeChannel BuildChannel = RuntimeChannel.Direct;
#endif
    // A saved window on a monitor that no longer exists, far outside every virtual-screen coordinate.
    internal static WindowPlacement OffscreenPlacement { get; } = new(1, 20000, 15000, 1200, 800, false,
        new(@"\\.\DISPLAY99", 0, 0, 1920, 1040, 1.0));
    internal static readonly TimeSpan OwnedSessionTerminationConfirmationTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan lateTerminationMargin = TimeSpan.FromSeconds(15);
    // Made on first use and not among the static fields: those get their values in the order of the file, and a scenario that read
    // one from further down found null and closed the app at its start.
    private static readonly Lazy<NativeSmokeRuntime> instance =
        new(static () => FromArguments(Environment.GetCommandLineArgs(), channel: BuildChannel));
    internal static NativeSmokeRuntime Instance => instance.Value;
    private readonly Lock gate = new();
    private readonly List<string> trace = [];
    private int discoveryChecks;
    private int inventoryReads;
    private int imageMutations;
    private int ownedStage;
    private bool ownedRegistered;
    // What the kept-session folder is like. See CreateNew.
    private bool ownedLeaseHeld;
    private bool ownedFolderKept;
    private bool ownedFolderReady;
    private int eventSubscriptions;
    private readonly System.Threading.Channels.Channel<bool> eventsPauseSignal =
        System.Threading.Channels.Channel.CreateUnbounded<bool>();
    private Action? notifyOwnedTerminated;
    internal bool IsEventsScenario { get; } = eventsScenario;
    internal bool IsImageLoadScenario { get; } = imageLoad;
    private volatile bool ownedImagePulled;
    private readonly bool imageTagScenario = imageTag;
    // The -ImagePicker scenario has one image on this PC, the one of a starter that the catalog marks for the sandbox trial.
    private readonly bool imagePickerMode = imagePicker;
    private readonly string smokeClientVersion = containerShell ? "3.1.0" : newerWslc ? "3.1.1" : "3.0.4";
    // The session manager of the fake says the same version as the client in the listing scenario, which shows one PC.
    private string ServerVersionReported => listingMode ? ListingWslcVersion : "3.0.4";
    // The listing scenario shows the pictures of the Store listing and of the guide, see NativeSmokeRuntime.Listing.cs.
    private readonly bool listingMode = listing;
    // Creating needs WSLc 3.1.0, the newest version that was tested, so the Volumes journey and the owned-session launch
    // report it and can cover Create volume and Create network. Every other scenario keeps the version of the probe.
    private string ClientVersionReported => listingMode ? ListingWslcVersion
        : volumesScenario || ownedSessionLaunch ? "3.1.0" : smokeClientVersion;
    private readonly HashSet<string> ownedTagReferences =
        [TagExistingReference];
    private bool imageTagStaleInventory;
    private int imageTagMutations;
    private readonly NativeSmokeOwnedScenario ownedScenarioMode = ownedScenario;
    private readonly bool sessionSwitchConnectFailureMode = sessionSwitchConnectFailure;
    // The switch journeys connect to the external session more than once, so its reads never start failing.
    private readonly bool sessionSwitchMode = sessionSwitch || sessionSwitchConnectFailure;
    private int ownedContainerReads;
    private readonly NativeSmokeAgentSandboxScenario agentSandboxScenarioMode = agentSandboxScenario;
    private int agentSandboxOperations;
    private readonly bool unknownArchitectureMode = unknownArchitecture;
    private readonly bool containerRunMode = containerRun;
    private readonly string? copyRoot = containerCopyRoot;
    private readonly bool containerShellMode = containerShell;
    private readonly bool pullAndRunMode = pullAndRun;
    // The scenarios that run an image through the real executor against the fake session.
    private bool RunFakeMode => containerRunMode || pullAndRunMode;
    private readonly bool sandboxDestinationsMode = sandboxDestinations;
    private int storageMeasures;
    private int diskCompactions;
    private readonly TimeProvider runTimeProvider = containerRunTimeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, RunRow> runRows = [];
    private int containerRunCreates;
    private readonly TimeSpan lateTerminationDelay = lateTerminationDelayOverride
        ?? OwnedSessionTerminationConfirmationTimeout + lateTerminationMargin;
    private readonly TaskCompletionSource? lateTerminationGate = lateTerminationGateOverride;
    internal Action<string> UpdateApplyOutput { get; } =
        updateApplyDiagnostic ?? (message => Console.Error.WriteLine(message));
    private AppSettings settings = offscreenPlacement
        ? new(Placement: OffscreenPlacement)
        : sandboxDestinations ? SeededDestinationsSettings() : new();
    private NativeSmokeAgentSandboxSnapshot agentSandbox = AgentSandboxSnapshotFor(agentSandboxScenario, channel);
    private readonly RuntimeChannel channelMode = channel;
    internal int InventoryReads => Volatile.Read(ref inventoryReads);
    internal int ImageMutations => Volatile.Read(ref imageMutations);
    internal int AgentSandboxOperations => Volatile.Read(ref agentSandboxOperations);
    internal NativeSmokeHumanSandboxTrialScenario HumanSandboxTrialScenario =>
        humanSandboxTrialScenario;
    internal bool IsAgentOperationConsent => agentSandboxScenarioMode ==
        NativeSmokeAgentSandboxScenario.OperationConsent;
    // Which layout the Create dialog has while the scenario asks for a request: the destinations layout, or the 1.6.0 layout
    // that ships while the switch is off. The scenario sets it for each request, so the answer is the one in force when the
    // dialog is built, and it is false whenever no scenario request is being asked.
    private volatile bool agentOperationDestinations;
    internal bool AgentOperationDestinations => agentOperationDestinations;
    internal void SetAgentOperationDestinations(bool value) => agentOperationDestinations = value;

    // The operation-consent scenario asks the same Create request again in a theme that the journey chooses between two requests.
    // It waits until the saved appearance is that theme, so that the dialog is built in it. The wait ends after this long, so
    // that a journey that never chooses cannot hold the app, and the journey then fails on the theme that it finds.
    internal TimeSpan AgentOperationThemeWait { get; set; } = TimeSpan.FromMinutes(2);
    internal Appearance SavedAppearance
    {
        get
        {
            lock (gate)
                return settings.Appearance;
        }
    }

    internal async Task WaitForSavedAppearanceAsync(Appearance appearance, CancellationToken token)
    {
        var deadline = DateTimeOffset.UtcNow + AgentOperationThemeWait;
        while (SavedAppearance != appearance && DateTimeOffset.UtcNow < deadline)
            await Task.Delay(TimeSpan.FromMilliseconds(100), token);
    }
    internal bool ConsentPreview => consentPreview || updateRestart || updateRestartFailure;
    internal bool IsSandboxDestinations => sandboxDestinationsMode;
    internal bool IsStorageInsights => storageInsights;
    internal bool IsListing => listingMode;
    // The storage scenario lists the same five fixed retained folders: they give it sizes, a link, a folder in use and a partial removal.
    internal bool HasRetainedSandboxStorage => retainedSandboxStorage || storageInsights || listingMode;
    internal NativeSmokeAgentSandboxSnapshot AgentSandbox
    {
        get
        {
            lock (gate)
                return agentSandbox;
        }
    }

    internal static bool TryGetCrashPreview(
        IEnumerable<string> args, string baseDirectory, out string? diagnosticsDirectory)
    {
        foreach (var argument in args)
        {
            if (!argument.StartsWith(CrashPreviewArgument, StringComparison.Ordinal))
                continue;

            diagnosticsDirectory = argument[CrashPreviewArgument.Length..] switch
            {
                "saved" => Path.Combine(baseDirectory, "NativeSmokeCrashPreview"),
                "unavailable" => null,
                _ => throw new ArgumentException("Select Saved or Unavailable for the crash preview.", nameof(args))
            };
            return true;
        }

        diagnosticsDirectory = null;
        return false;
    }

    // Ordered prerequisite gates and runtime calls for the native oracle.
    internal string Trace
    {
        get
        {
            lock (gate)
                return string.Join(',', trace);
        }
    }

    internal event Action? Changed;
    internal event Action? AgentSandboxChanged;

    internal static NativeSmokeRuntime FromArguments(IReadOnlyCollection<string> arguments,
        Action<string>? updateApplyDiagnostic = null, RuntimeChannel channel = RuntimeChannel.Direct)
    {
        var succeed = arguments.Contains(OwnedSessionArgument, StringComparer.Ordinal);
        var emptyPicker = arguments.Contains(EmptyPickerArgument, StringComparer.Ordinal);
        var fail = arguments.Contains(OwnedStartFailureArgument, StringComparer.Ordinal);
        var late = arguments.Contains(LateTerminationArgument, StringComparer.Ordinal);
        if ((succeed ? 1 : 0) + (fail ? 1 : 0) + (late ? 1 : 0) > 1)
            throw new ArgumentException("Select at most one native smoke owned-session scenario.", nameof(arguments));
        var retry = arguments.Contains(PrerequisiteRetryArgument, StringComparer.Ordinal);
        var newerWslcScenario = arguments.Contains(NewerWslcArgument, StringComparer.Ordinal);
        if (newerWslcScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The newer-WSLc native smoke scenario runs alone.", nameof(arguments));
        var retainedReusableScenario = arguments.Contains(RetainedReusableArgument, StringComparer.Ordinal);
        var retainedStorageScenario = arguments.Contains(RetainedSandboxStorageArgument, StringComparer.Ordinal);
        if (retainedStorageScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The retained sandbox storage native smoke scenario runs alone.", nameof(arguments));
        var large = arguments.Contains(LargeInventoryArgument, StringComparer.Ordinal);
        var offscreen = arguments.Contains(OffscreenPlacementArgument, StringComparer.Ordinal);
        if (large && (retry || succeed || fail || late))
            throw new ArgumentException("The large-inventory native smoke scenario runs alone.", nameof(arguments));
        var longName = arguments.Contains(LongSessionNameArgument, StringComparer.Ordinal);
        if (longName && (retry || succeed || fail || late || large || offscreen))
            throw new ArgumentException("The long-session-name native smoke scenario runs alone.", nameof(arguments));
        var consent = arguments.Contains(ConsentPreviewArgument, StringComparer.Ordinal);
        if (emptyPicker && arguments
                .Where(argument => argument.StartsWith("--native-smoke-", StringComparison.Ordinal))
                .Any(argument => argument != EmptyPickerArgument &&
                    argument != OwnedSessionArgument &&
                    argument != PseudoLocaleArgument &&
                    argument != RightToLeftArgument &&
                    !argument.StartsWith(LanguageArgument + "=", StringComparison.Ordinal)))
            throw new ArgumentException(
                "The empty-picker native smoke scenario runs alone or with the owned-session scenario.",
                nameof(arguments));
        if (consent && (retry || succeed || fail || late || large || offscreen || longName))
            throw new ArgumentException("The consent-preview native smoke scenario runs alone.", nameof(arguments));
        var agentDisabled = arguments.Contains(AgentSandboxesDisabledArgument, StringComparer.Ordinal);
        var agentServing = arguments.Contains(AgentSandboxesServingArgument, StringComparer.Ordinal);
        var agentPopulated = arguments.Contains(AgentSandboxesPopulatedArgument, StringComparer.Ordinal);
        var agentKill = arguments.Contains(AgentSandboxesKillArgument, StringComparer.Ordinal);
        var agentMcpEnable = arguments.Contains(AgentSandboxesMcpEnableArgument, StringComparer.Ordinal);
        var agentOperationConsent = arguments.Contains(AgentOperationConsentArgument, StringComparer.Ordinal);
        if ((agentDisabled ? 1 : 0) + (agentServing ? 1 : 0) + (agentPopulated ? 1 : 0) +
            (agentKill ? 1 : 0) + (agentMcpEnable ? 1 : 0) + (agentOperationConsent ? 1 : 0) > 1)
            throw new ArgumentException("Select at most one native smoke agent sandbox snapshot.", nameof(arguments));
        var volumes = arguments.Contains(VolumesArgument, StringComparer.Ordinal);
        var containerActions = arguments.Contains(ContainerActionsArgument, StringComparer.Ordinal);
        var containerHealth = arguments.Contains(ContainerHealthArgument, StringComparer.Ordinal);
        if (containerHealth && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal) &&
                argument != PseudoLocaleArgument &&
                argument != RightToLeftArgument &&
                !argument.StartsWith(LanguageArgument + "=", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The container-health native smoke scenario runs alone.", nameof(arguments));
        var containerStart = arguments.Contains(ContainerStartArgument, StringComparer.Ordinal);
        var events = arguments.Contains(EventsArgument, StringComparer.Ordinal);
        var imageTag = arguments.Contains(ImageTagArgument, StringComparer.Ordinal);
        if (imageTag && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal) &&
                argument != PseudoLocaleArgument) != 1)
            throw new ArgumentException("The image-tag native smoke scenario runs alone.", nameof(arguments));
        var imageLoad = arguments.Contains(ImageLoadArgument, StringComparer.Ordinal);
        if (imageLoad && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal) &&
                argument != PseudoLocaleArgument) != 1)
            throw new ArgumentException("The image-load native smoke scenario runs alone.", nameof(arguments));
        var sessionSwitch = arguments.Contains(SessionSwitchArgument, StringComparer.Ordinal);
        var sessionSwitchConnectFailure =
            arguments.Contains(SessionSwitchConnectFailureArgument, StringComparer.Ordinal);
        if ((sessionSwitch || sessionSwitchConnectFailure) && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The session-switch native smoke scenarios run alone.", nameof(arguments));
        if (events && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The events native smoke scenario runs alone.", nameof(arguments));
        if (containerActions && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal) &&
                argument != PseudoLocaleArgument &&
                argument != RightToLeftArgument) != 1)
            throw new ArgumentException("The container-actions native smoke scenario runs alone.", nameof(arguments));
        if (containerStart && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The container-actions native smoke scenario runs alone.", nameof(arguments));
        var imageRemove = arguments.Contains(ImageRemoveArgument, StringComparer.Ordinal);
        var imagePrune = arguments.Contains(ImagePruneArgument, StringComparer.Ordinal);
        if ((agentKill || agentMcpEnable || agentOperationConsent) &&
            (retry || succeed || fail || late || large || offscreen || longName || consent))
            throw new ArgumentException("The agent sandbox mutation scenarios run alone.", nameof(arguments));
        if (volumes && (retry || succeed || fail || late || large || offscreen || longName || consent ||
                agentDisabled || agentServing || agentPopulated || agentKill || agentMcpEnable ||
                agentOperationConsent))
            throw new ArgumentException("The volumes native smoke scenario runs alone.", nameof(arguments));
        if ((imageRemove || imagePrune) && (retry || succeed || fail || late || large || offscreen || longName || consent ||
                containerActions || imageRemove && imagePrune ||
                volumes || agentDisabled || agentServing || agentPopulated || agentKill || agentMcpEnable ||
                agentOperationConsent))
            throw new ArgumentException("The image mutation native smoke scenarios run alone.", nameof(arguments));
        if (retainedReusableScenario && (retry || succeed || fail || late || large || volumes || offscreen || longName || consent ||
                agentDisabled || agentServing || agentPopulated || agentKill || agentMcpEnable || agentOperationConsent))
            throw new ArgumentException("The retained-reusable native smoke scenario runs alone.", nameof(arguments));
        var updateRestart = arguments.Contains(UpdateRestartArgument, StringComparer.Ordinal);
        var updateRestartFailure = arguments.Contains(UpdateRestartFailureArgument, StringComparer.Ordinal);
        if (channel == RuntimeChannel.Store && (updateRestart || updateRestartFailure))
            throw new ArgumentException(
                "The update-restart native smoke scenarios check the Direct updater, which the Store build does not have.",
                nameof(arguments));
        if (updateRestart && (retry || succeed || fail || late || large || volumes || offscreen || longName ||
                consent || retainedReusableScenario || agentDisabled || agentServing || agentPopulated || agentKill ||
                agentMcpEnable || agentOperationConsent || updateRestartFailure))
            throw new ArgumentException("The update-restart native smoke scenario runs alone.", nameof(arguments));
        if (updateRestartFailure && (retry || succeed || fail || late || large || volumes || offscreen || longName ||
                consent || retainedReusableScenario || agentDisabled || agentServing || agentPopulated || agentKill ||
                agentMcpEnable || agentOperationConsent || updateRestart))
            throw new ArgumentException("The update-restart-failure native smoke scenario runs alone.", nameof(arguments));
        var containerRunScenario = arguments.Contains(ContainerRunArgument, StringComparer.Ordinal);
        if (containerRunScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The container-run native smoke scenario runs alone.", nameof(arguments));
        var containerCopyScenario = arguments.Contains(ContainerCopyArgument, StringComparer.Ordinal);
        var copyRoots = arguments.Where(argument =>
            argument.StartsWith(CopyRootArgumentPrefix, StringComparison.Ordinal)).ToArray();
        // It runs alone with its folder, and the language or the pseudo-locale only change the text that it shows.
        if (containerCopyScenario && (copyRoots.Length != 1 || arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal) &&
                argument != PseudoLocaleArgument &&
                !argument.StartsWith(LanguageArgument + "=", StringComparison.Ordinal)) != 2))
            throw new ArgumentException(
                "The container-copy native smoke scenario runs alone with exactly one scenario folder.", nameof(arguments));
        if (!containerCopyScenario && copyRoots.Length != 0)
            throw new ArgumentException("A native smoke scenario folder needs the container-copy scenario.", nameof(arguments));
        var copyRootPath = containerCopyScenario ? copyRoots[0][CopyRootArgumentPrefix.Length..] : null;
        if (copyRootPath is not null && (!Path.IsPathFullyQualified(copyRootPath) || !Directory.Exists(copyRootPath)))
            throw new ArgumentException(
                "The container-copy native smoke scenario folder must be an existing absolute folder.", nameof(arguments));
        var pullAndRunScenario = arguments.Contains(PullAndRunArgument, StringComparer.Ordinal);
        if (pullAndRunScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The pull-and-run native smoke scenario runs alone.", nameof(arguments));
        var containerShellScenario = arguments.Contains(ContainerShellArgument, StringComparer.Ordinal);
        if (containerShellScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The container-shell native smoke scenario runs alone.", nameof(arguments));
        var sandboxDestinationsScenario = arguments.Contains(SandboxDestinationsArgument, StringComparer.Ordinal);
        if (sandboxDestinationsScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException(
                "The sandbox-destinations native smoke scenario runs alone.", nameof(arguments));
        var storageInsightsScenario = arguments.Contains(StorageInsightsArgument, StringComparer.Ordinal);
        if (storageInsightsScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The storage-insights native smoke scenario runs alone.", nameof(arguments));
        var listingScenario = arguments.Contains(ListingArgument, StringComparer.Ordinal);
        // It runs alone. A language only changes the text that it shows.
        if (listingScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal) &&
                argument != LanguageArgument &&
                !argument.StartsWith(LanguageArgument + "=", StringComparison.Ordinal)) != 1)
            throw new ArgumentException(
                "The listing native smoke scenario runs alone, or with a language.", nameof(arguments));
        var cleanupScenario = arguments.Contains(CleanupArgument, StringComparer.Ordinal);
        if (cleanupScenario && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The cleanup native smoke scenario runs alone.", nameof(arguments));
        var unknownArchitecture = arguments.Contains(UnknownArchitectureArgument, StringComparer.Ordinal);
        if (unknownArchitecture && (retry || succeed || fail || late || large || volumes || offscreen || longName ||
                consent || retainedReusableScenario || retainedStorageScenario || agentDisabled ||
                agentServing || agentPopulated || agentKill || agentMcpEnable || agentOperationConsent ||
                updateRestart || updateRestartFailure))
            throw new ArgumentException("The unrecognized-architecture native smoke scenario runs alone.", nameof(arguments));
        var humanTrialSelections = new[]
        {
            (HumanSandboxTrialFullFlowArgument, NativeSmokeHumanSandboxTrialScenario.FullFlow),
            (HumanSandboxTrialDeclineArgument, NativeSmokeHumanSandboxTrialScenario.Decline),
            (HumanSandboxTrialBusyArgument, NativeSmokeHumanSandboxTrialScenario.Busy),
            (HumanSandboxTrialTimeoutArgument, NativeSmokeHumanSandboxTrialScenario.Timeout),
            (HumanSandboxTrialStopArgument, NativeSmokeHumanSandboxTrialScenario.Stop),
            (HumanSandboxTrialListenerOffArgument, NativeSmokeHumanSandboxTrialScenario.AgentListenerOff),
            (HumanSandboxTrialProbesArgument, NativeSmokeHumanSandboxTrialScenario.Probes)
        };
        var selectedHumanTrial = humanTrialSelections
            .Where(selection => arguments.Contains(selection.Item1, StringComparer.Ordinal)).ToArray();
        if (selectedHumanTrial.Length > 1)
            throw new ArgumentException("Select at most one human sandbox trial scenario.", nameof(arguments));
        if (selectedHumanTrial.Length == 1 && arguments.Count(argument =>
                argument.StartsWith("--native-smoke-", StringComparison.Ordinal)) != 1)
            throw new ArgumentException("The human sandbox trial native smoke scenario runs alone.",
                nameof(arguments));
        return new(retry,
            succeed || events || imageTag || imageLoad || containerRunScenario || pullAndRunScenario ||
                containerShellScenario || containerCopyScenario || volumes || sessionSwitch ||
                sessionSwitchConnectFailure || listingScenario ? NativeSmokeOwnedScenario.Succeed
            : fail ? NativeSmokeOwnedScenario.StartFails
            : late ? NativeSmokeOwnedScenario.LateTermination : NativeSmokeOwnedScenario.Refuse,
            large, volumes, offscreen, longName,
            consent,
            listingScenario ? NativeSmokeAgentSandboxScenario.Listing
            : agentOperationConsent ||
            selectedHumanTrial.SingleOrDefault().Item2 == NativeSmokeHumanSandboxTrialScenario.Busy
                ? NativeSmokeAgentSandboxScenario.OperationConsent
            : agentMcpEnable ? NativeSmokeAgentSandboxScenario.McpEnable
            : agentKill ? NativeSmokeAgentSandboxScenario.Kill
            : agentPopulated ? NativeSmokeAgentSandboxScenario.ServingPopulated
            : agentServing ? NativeSmokeAgentSandboxScenario.Serving
            : agentDisabled ? NativeSmokeAgentSandboxScenario.Disabled
            : sandboxDestinationsScenario ? NativeSmokeAgentSandboxScenario.Destinations
            : NativeSmokeAgentSandboxScenario.Unavailable,
            retainedReusable: retainedReusableScenario, updateRestart: updateRestart,
            updateRestartFailure: updateRestartFailure, updateApplyDiagnostic: updateApplyDiagnostic, retainedSandboxStorage: retainedStorageScenario,
            unknownArchitecture: unknownArchitecture, containerActions: containerActions, imageRemove: imageRemove,
            imagePrune: imagePrune, containerStart: containerStart, eventsScenario: events,
            imageTag: imageTag, emptyPicker: emptyPicker || listingScenario,
            humanSandboxTrialScenario: selectedHumanTrial.SingleOrDefault().Item2,
            newerWslc: newerWslcScenario, containerRun: containerRunScenario,
            sandboxDestinations: sandboxDestinationsScenario, imageLoad: imageLoad, channel: channel,
            containerHealth: containerHealth, pullAndRun: pullAndRunScenario || listingScenario, containerCopyRoot: copyRootPath,
            sessionSwitchConnectFailure: sessionSwitchConnectFailure, sessionSwitch: sessionSwitch,
            containerShell: containerShellScenario, ownedSessionLaunch: succeed, storageInsights: storageInsightsScenario,
            imagePicker: succeed && arguments.Contains(NativeSmokeImagePicker.ScenarioArgument, StringComparer.Ordinal),
            listing: listingScenario, cleanup: cleanupScenario);
    }

    internal IRuntimeEventSource CreateEventSource()
    {
        if (!IsEventsScenario)
            throw new InvalidOperationException("The NativeSmoke events source is not enabled for this scenario.");
        return new NativeSmokeEventSource(this);
    }

    private sealed class NativeSmokeEventSource(NativeSmokeRuntime fixture) : IRuntimeEventSource
    {
        public async IAsyncEnumerable<RuntimeEvent> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var subscription = Interlocked.Increment(ref fixture.eventSubscriptions);
            for (var index = 1; index <= SessionEventsViewModel.EventCapacity + 1; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return new RuntimeEvent
                {
                    Type = "container",
                    Action = index == 101 ? "remove" : "start",
                    Actor = new RuntimeEventActor { ID = $"native-smoke-event-{index}", Attributes = [] },
                    Scope = "local",
                    Time = 1762214400 + index,
                    TimeNano = (1762214400 + index) * 1_000_000_000L
                };
            }
            if (subscription >= 3)
                fixture.LoseOwnedSession();
            if (subscription == 2)
            {
                // The second watch is the one a person pauses. Each Pause brings events: 12 that fit the held
                // buffer, then 130 that overflow it, so the journey sees the count and the dropped-event note.
                var held = 0;
                foreach (var burst in new[] { 12, 130 })
                {
                    await fixture.eventsPauseSignal.Reader.ReadAsync(cancellationToken);
                    for (var count = 0; count < burst; count++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await Task.Yield();
                        held++;
                        yield return new RuntimeEvent
                        {
                            Type = "container",
                            Action = "die",
                            Actor = new RuntimeEventActor { ID = $"native-smoke-held-{held}", Attributes = [] },
                            Scope = "local",
                            Time = 1762214600 + held,
                            TimeNano = (1762214600 + held) * 1_000_000_000L
                        };
                    }
                }
            }
            if (subscription >= 2)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    // The events dialog reports each Pause so the fake delivers its events while the view is paused.
    internal void NoteEventsPauseChanged(bool paused)
    {
        if (paused)
            eventsPauseSignal.Writer.TryWrite(true);
    }

    private static NativeSmokeAgentSandboxSnapshot AgentSandboxSnapshotFor(
        NativeSmokeAgentSandboxScenario scenario, RuntimeChannel channel) =>
        scenario switch
        {
            NativeSmokeAgentSandboxScenario.Disabled => DisabledSnapshot(),
            NativeSmokeAgentSandboxScenario.Serving => ServingSnapshot(channel),
            NativeSmokeAgentSandboxScenario.ServingPopulated => PopulatedSnapshot(DateTimeOffset.UtcNow, channel),
            NativeSmokeAgentSandboxScenario.Kill => KillSnapshot(DateTimeOffset.UtcNow, channel),
            NativeSmokeAgentSandboxScenario.McpEnable => DisabledSnapshot(),
            NativeSmokeAgentSandboxScenario.OperationConsent => OperationConsentSnapshot(DateTimeOffset.UtcNow, channel),
            NativeSmokeAgentSandboxScenario.Destinations => DestinationsSnapshot(DateTimeOffset.UtcNow, channel),
            NativeSmokeAgentSandboxScenario.Listing => ListingSandboxSnapshot(DateTimeOffset.UtcNow, channel),
            _ => new(AgentMcpState.Unavailable, false, "NativeSmoke: listener unavailable (fake only).", "")
        };

    private static NativeSmokeAgentSandboxSnapshot DisabledSnapshot() => new(AgentMcpState.Disabled, false,
        "NativeSmoke: agent sandboxes disabled (fake snapshot only).", "");

    private static NativeSmokeAgentSandboxSnapshot ServingSnapshot(RuntimeChannel channel) => new(AgentMcpState.Serving, true,
        "NativeSmoke: synthetic endpoint (fake snapshot only; no listener is open).",
        McpClientConfigurations.Build(McpClientFormat.Json, SyntheticAgentCommandFor(channel), syntheticAgentArguments));

    // Deterministic fake cards relative to a single startup instant. Ids 1 and 2 share their first 8 hex digits,
    // so the visible short IDs match while the full-GUID machine IDs stay unique. Only sandbox 1 has a config,
    // while every card has realistic cumulative output usage.
    private static NativeSmokeAgentSandboxSnapshot PopulatedSnapshot(DateTimeOffset now, RuntimeChannel channel)
    {
        var first = AgentSandboxKillSuccessId;
        var second = AgentSandboxKillFailureId;
        var third = Guid.Parse("9abcdef0-0000-0000-0000-000000000003");
        return ServingSnapshot(channel) with
        {
            Sandboxes =
            [
                new(first, new string('a', 64), SandboxState.Running, now.AddMinutes(-10), now.AddMinutes(50), 1234),
                new(second, new string('b', 64), SandboxState.Stopping, now.AddMinutes(-27), now.AddMinutes(3), null),
                new(third, new string('c', 64), SandboxState.Running, now.AddMinutes(-5), now.AddMinutes(125), null)
            ],
            Configurations = ImmutableDictionary<Guid, SandboxConfig>.Empty.Add(first,
                new SandboxConfig("ubuntu:24.04", new NetworkPolicy(["api.github.com"]), new SandboxLimits())),
            OutputBytesUsed = ImmutableDictionary<Guid, long>.Empty
                .Add(first, 786432)
                .Add(second, 0)
                .Add(third, 33554432)
        };
    }

    // The destinations scenario also shows the network row of the cards. The first sandbox runs with the Package Registries
    // hosts and has refused three connections, the second runs with a custom list and has stopped, and the third has no
    // configuration, so the card says that its network is unknown.
    internal static readonly string[] DestinationsCardCustomHosts = ["pypi.org", "*.githubusercontent.com"];

    private static NativeSmokeAgentSandboxSnapshot DestinationsSnapshot(DateTimeOffset now, RuntimeChannel channel)
    {
        var populated = PopulatedSnapshot(now, channel);
        var first = AgentSandboxKillSuccessId;
        var second = AgentSandboxKillFailureId;
        var registries = SandboxDestinationPresets.PackageRegistries;
        return populated with
        {
            Configurations = ImmutableDictionary<Guid, SandboxConfig>.Empty
                .Add(first, new SandboxConfig("ubuntu:24.04", registries.Policy, new SandboxLimits()))
                .Add(second, new SandboxConfig(
                    "ubuntu:24.04", new NetworkPolicy(DestinationsCardCustomHosts), new SandboxLimits())),
            NetworkStatuses = ImmutableDictionary<Guid, SandboxNetworkStatus>.Empty
                .Add(first, new SandboxNetworkStatus(
                    SandboxNetworkState.Active, registries.Hosts, 8080,
                    new SandboxNetworkCounts(40, 2, 1, 0, 0, 0), SandboxEgressFailure.None, false))
                .Add(second, new SandboxNetworkStatus(
                    SandboxNetworkState.Stopped, [.. DestinationsCardCustomHosts], null,
                    new SandboxNetworkCounts(5, 0, 0, 1, 0, 0), SandboxEgressFailure.None, false))
        };
    }

    private static NativeSmokeAgentSandboxSnapshot KillSnapshot(DateTimeOffset now, RuntimeChannel channel)
    {
        var populated = PopulatedSnapshot(now, channel);
        var sandboxes = populated.SandboxList.Where(sandbox =>
            sandbox.Id == AgentSandboxKillSuccessId || sandbox.Id == AgentSandboxKillFailureId)
            .Select(sandbox => sandbox.Id == AgentSandboxKillFailureId
                ? sandbox with { State = SandboxState.Running }
                : sandbox)
            .ToImmutableArray();
        return populated with { Sandboxes = sandboxes };
    }

    private static NativeSmokeAgentSandboxSnapshot OperationConsentSnapshot(DateTimeOffset now, RuntimeChannel channel) =>
        ServingSnapshot(channel) with
        {
            Sandboxes =
            [
                new(AgentOperationExistingId, new string('d', 64), SandboxState.Running,
                    now.AddMinutes(-1), now.AddMinutes(9), null)
            ],
            Configurations = ImmutableDictionary<Guid, SandboxConfig>.Empty
                .Add(AgentOperationExistingId, AgentOperationConfig)
        };

    internal void RecordAgentSandboxOperation(SandboxOperation operation)
    {
        if (agentSandboxScenarioMode != NativeSmokeAgentSandboxScenario.OperationConsent)
            throw new SandboxConsentRequiredException("NativeSmoke agent operations require the exact consent scenario.");
        if (operation is not (SandboxOperation.Create or SandboxOperation.Execute or SandboxOperation.Destroy))
            throw new SandboxConsentRequiredException("NativeSmoke accepts only synthetic Create, Execute, and Destroy.");
        Interlocked.Increment(ref agentSandboxOperations);
        lock (gate)
            trace.Add($"agent:sandbox:{operation.ToString().ToLowerInvariant()}");
        Changed?.Invoke();
    }

    internal Task StopAgentSandboxAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var changed = false;
        var failed = false;
        lock (gate)
        {
            if (agentSandboxScenarioMode != NativeSmokeAgentSandboxScenario.Kill)
                throw new SandboxConsentRequiredException("NativeSmoke agent sandbox stops are scenario-gated.");
            var current = agentSandbox.SandboxList;
            if (!current.Any(sandbox => sandbox.Id == id))
                throw new SandboxConsentRequiredException("NativeSmoke cannot stop a sandbox absent from the exact snapshot.");
            if (id == AgentSandboxKillSuccessId)
            {
                agentSandbox = agentSandbox with
                {
                    Sandboxes = current.Where(sandbox => sandbox.Id != id).ToImmutableArray()
                };
                trace.Add($"agent:sandbox:stop:{id:D}");
                changed = true;
            }
            else if (id == AgentSandboxKillFailureId)
            {
                trace.Add($"agent:sandbox:stop-fail:{id:D}");
                failed = true;
            }
            else
                throw new SandboxConsentRequiredException("NativeSmoke accepts only its exact synthetic stop targets.");
        }
        Changed?.Invoke();
        if (changed)
            AgentSandboxChanged?.Invoke();
        if (failed)
            throw new InvalidOperationException("Synthetic agent sandbox stop failure.");
        return Task.CompletedTask;
    }

    internal Task EnableAgentMcpAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (agentSandboxScenarioMode != NativeSmokeAgentSandboxScenario.McpEnable ||
                agentSandbox.IsEnabled)
                throw new SandboxConsentRequiredException(
                    "NativeSmoke MCP enablement requires this launch's exact disabled scenario.");
            agentSandbox = ServingSnapshot(channelMode);
            trace.Add("agent:mcp:enable");
        }
        Changed?.Invoke();
        AgentSandboxChanged?.Invoke();
        return Task.CompletedTask;
    }

    internal Task DisableAgentMcpAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (agentSandboxScenarioMode != NativeSmokeAgentSandboxScenario.McpEnable)
                return Task.CompletedTask;
            if (!agentSandbox.IsEnabled)
                throw new SandboxConsentRequiredException(
                    "NativeSmoke cannot disable a listener that is not enabled.");
            agentSandbox = DisabledSnapshot();
            trace.Add("agent:mcp:disable");
        }
        Changed?.Invoke();
        AgentSandboxChanged?.Invoke();
        return Task.CompletedTask;
    }

    private static readonly string largeContainers = string.Join('\n', Enumerable.Range(0, LargeInventoryRows).Select(index =>
        FormattableString.Invariant(
            $$"""{"ID":"{{index:x12}}0000000000000000000000000000000000000000000000000000","Names":"smoke-web-{{index:D4}}","Image":"smoke-image","State":"running","Status":"Up","Ports":""}""")));

    private static readonly string lateTerminationContainers = string.Join('\n',
        Enumerable.Range(0, LargeInventoryRows).Select(index =>
            FormattableString.Invariant(
                $$"""{"ID":"{{index:x12}}0000000000000000000000000000000000000000000000000000","Names":"smoke-web-{{index:D4}}{{(index == 0 ? "-with-a-deliberately-long-name-for-stale-inspector-wrapping" : "")}}","Image":"smoke-image","State":"running","Status":"Up","Ports":""}""")));

    private static readonly string largeImages = string.Join('\n', Enumerable.Range(0, LargeInventoryRows).Select(index =>
        FormattableString.Invariant(
            $$"""{"ID":"smoke-image-{{index:D4}}","Repository":"smoke-{{index:D4}}","Tag":"latest","Size":"1048576 B"}""")));

    // Synthetic full digest so the real Image Details dialog accepts the default UI smoke image row.
    internal const string SmokeImageId = "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
    internal const string SmokeImageEnvironment =
        "PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/opt/podwin/tools:/home/smoke/.local/bin";
    internal const string SmokeVolumeName = "smoke-volume";
    internal const string SmokeInUseVolumeName = SmokeVolumeName + "-001";
    // Volumes that the Create journey makes. They sort after the synthetic rows, so a new row is off screen until the
    // page scrolls to it.
    internal const string SmokeCreateGuestName = "zz-guest";
    internal const string SmokeCreateVhdName = "zz-vhd";
    // WSLc already holds this name, but the list that PodWin read doesn't show it: another program was faster.
    internal const string SmokeCreateRaceName = "zz-race";
    // WSLc's answer is lost, and the volume is not made.
    internal const string SmokeCreateUnknownName = "zz-unknown";
    // The first list read after the create leaves the volume out, as a list that lags behind does.
    internal const string SmokeCreateLagName = "zz-lag";
    // The list read right after the create fails once.
    internal const string SmokeCreateRefreshFailsName = "zz-refresh-fails";
    // Containers of the owned session for the Connect and Disconnect journeys, besides smoke-endpoint. Each ID is one
    // repeated digit. Only the explicit owned-session launch lists them.
    internal const string PodwinSmokeName = "podwin-smoke";
    internal const string SmokeAttachWebName = "smoke-web";
    internal static readonly string SmokeAttachWebId = new('d', 64);
    internal const string SmokeAttachStoppedName = "smoke-stopped";
    internal const string SmokeAttachHostName = "smoke-host";
    // WSLc refuses the connect.
    internal const string SmokeAttachFailsName = "smoke-fails";
    // The connect prints something that it never prints, and nothing changes.
    internal const string SmokeAttachUnknownName = "smoke-unknown";
    // The first list read after the connect leaves the container out of the network.
    internal const string SmokeAttachLagName = "smoke-lag";
    // The list read right after the connect fails once.
    internal const string SmokeAttachRefreshFailsName = "smoke-refresh-fails";
    // The synthetic free space of the disk that holds the session's storage. A 10 GB VHD volume is larger than it.
    internal const long SmokeVolumeFreeBytes = 8L << 30;
    internal long? VolumeFreeBytes => volumesScenario ? SmokeVolumeFreeBytes : null;
    internal const string SmokeLogStdout = "smoke-web ready: needle";
    internal const string SmokeLogStderr = "smoke-web diagnostic: needle";
    internal static readonly DateTimeOffset NaturalLogEndSince = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
    // A source that ends by itself and sends only standard output, like a container with a terminal.
    internal static readonly DateTimeOffset StdoutOnlyLogSince = new(2031, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private const string imageInspectJson = $$$"""
        [{"Id":"{{{SmokeImageId}}}","RepoTags":["smoke:latest"],"RepoDigests":[],"Parent":"",
          "Comment":"Synthetic fixture","Created":"2026-01-01T00:00:00Z","Author":"synthetic-author",
          "Architecture":"amd64","Os":"linux","Size":1048576,"Metadata":{"LastTagTime":"2026-01-01T00:00:00Z"},
          "Config":{"Cmd":["/bin/sh"],"Entrypoint":[],"Env":["{{{SmokeImageEnvironment}}}"],"Labels":{"purpose":"synthetic"},
            "StopSignal":"SIGTERM","User":"synthetic-user","WorkingDir":"/synthetic"},
          "RootFS":{"Type":"layers","Layers":["sha256:1111111111111111111111111111111111111111111111111111111111111111",
            "sha256:2222222222222222222222222222222222222222222222222222222222222222"]}}]
        """;

    private const string inspectJson = """
        [{"Id":"smoke-container","Name":"/smoke-web","Created":"2026-01-01T00:00:00Z",
          "Image":"sha256:synthetic-image",
          "State":{"Status":"running","Running":true,"ExitCode":0,"StartedAt":"2026-01-01T00:00:01Z","FinishedAt":""},
          "HostConfig":{"NetworkMode":"default","Memory":0,"NanoCpus":0,"Ulimits":[],
            "RestartPolicy":{"Name":"no","MaximumRetryCount":0},"CapAdd":[],"CapDrop":[]},
          "Config":{"Image":"example.invalid/podwin/smoke:fixture","User":"synthetic-user","WorkingDir":"/synthetic",
            "Env":["SMOKE_TOKEN=synthetic-inspect-secret","SMOKE_MODE=synthetic-demo",
              "SMOKE_ALPHA=synthetic-alpha","SMOKE_BETA=synthetic-beta",
              "SMOKE_GAMMA=synthetic-gamma","SMOKE_DELTA=synthetic-delta"],"Labels":{}},
          "Ports":{"5432/tcp":[],"80/tcp":[{"HostIp":"127.0.0.1","HostPort":"8080"}]},
          "Mounts":[{"Type":"volume","Name":"smoke-volume-001","Source":"/synthetic/volumes/smoke-volume-001","Destination":"/data","ReadWrite":true}],
          "Labels":{},"NetworkSettings":{"Networks":{}}}]
        """;

    private const string volumeListJson =
        """{"Availability":"N/A","Driver":"local","Group":"N/A","Labels":"fixture=synthetic-list-secret","Links":"N/A","Mountpoint":"/synthetic/volumes/smoke-volume","Name":"smoke-volume","Scope":"local","Size":"4 GB","Status":"N/A"}""";

    private static readonly string largeVolumeListJson = string.Join('\n',
        Enumerable.Range(0, VolumeInventoryRows).Select(index =>
        {
            var name = index == 0
                ? SmokeVolumeName
                : FormattableString.Invariant($"{SmokeVolumeName}-{index:D3}");
            var size = index switch
            {
                0 => "8 GB",
                1 => "512 MB",
                2 => "N/A",
                _ => "4 GB"
            };
            return FormattableString.Invariant(
                $$"""{"Availability":"N/A","Driver":"local","Group":"N/A","Labels":"","Links":"N/A","Mountpoint":"/synthetic/volumes/{{name}}","Name":"{{name}}","Scope":"local","Size":"{{size}}","Status":"N/A"}""");
        }));

    private int volumeMutations;
    internal int VolumeMutations => Volatile.Read(ref volumeMutations);
    private int networkMutations;
    internal int NetworkMutations => Volatile.Read(ref networkMutations);
    private int containerMutations;
    internal int ContainerMutations => Volatile.Read(ref containerMutations);
    private int containerStarted;
    private bool containerRemoved;
    private bool volumeRemoved;
    private readonly List<(string Name, string Driver)> createdVolumes = [];
    private string? laggingVolume;
    private readonly List<SmokeNetwork> createdNetworks = [];
    private string? laggingNetwork;
    // The networks that each container is on, by container ID, as Docker keeps them: the entry of the network that the
    // container was made on from the start, one more for every connect and one less for every disconnect. The network
    // mode of the container never changes, so a container can leave the network that it was made on. The container whose
    // change the list doesn't show yet keeps showing the networks that it had.
    private readonly Dictionary<string, HashSet<string>> containerNetworks = new(StringComparer.Ordinal);
    private string? laggingContainer;
    private HashSet<string> laggingNetworks = [];
    private bool networkRemoved;
    // The list read that fails once, right after an operation that worked.
    private string? failingRead;
    private int resourceUsageReads;
    private int liveRun;
    private int liveRead;
    private bool liveActive;
    internal int ResourceUsageReads => Volatile.Read(ref resourceUsageReads);

    private const string volumeInspectJson = """
        [{"Name":"smoke-volume","Driver":"local","CreatedAt":"2026-01-01T00:00:00Z",
          "Mountpoint":"/synthetic/volumes/smoke-volume","Scope":"local",
          "Options":{"device":"synthetic-volume-option-secret"},
          "Labels":{"token":"synthetic-volume-label-secret"},
          "Status":{"owner":"synthetic-volume-status-secret"}}]
        """;

    internal IContainerLogSource CreateLogSource(ContainerLogOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Record("logs:follow");
        if (listingMode)
            return new ListingLogSource();
        return options.Since == StdoutOnlyLogSince
            ? new SmokeLogSource(naturalEnd: true, stdoutOnly: true)
            : new SmokeLogSource(options.Since == NaturalLogEndSince);
    }

    internal Task<IReadOnlyList<ContainerStatsSample>> ReadResourceUsageAsync(
        RuntimeSession confirmedTarget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int run;
        int liveReading;
        lock (gate)
        {
            if (!ownedRegistered || confirmedTarget != new RuntimeSession(70, "PodWin"))
                throw new InvalidOperationException("The exact synthetic owned target is required.");
            Interlocked.Increment(ref resourceUsageReads);
            trace.Add("owned:stats");
            run = liveActive ? liveRun : 0;
            liveReading = liveActive ? ++liveRead : 0;
        }
        Changed?.Invoke();
        if (listingMode)
            return Task.FromResult(ListingUsageRows(run > 0 ? liveReading : listingSnapshotReading));
        if (run > 0)
            return Task.FromResult(LiveUsageRows(run, liveReading));
        IReadOnlyList<ContainerStatsSample> rows =
        [
            new()
            {
                ID = "smoke-stats-missing", Name = "smoke-web",
                CPUPerc = "", MemUsage = "Not available", MemPerc = "", NetIO = "",
                BlockIO = "", PIDs = 0
            },
            new()
            {
                ID = "smoke-stats-zero", Name = "smoke-zero",
                CPUPerc = "0.00%", MemUsage = "0B / 1GiB", MemPerc = "0.00%", NetIO = "0B / 0B",
                BlockIO = "0B / 0B", PIDs = 0
            }
        ];
        return Task.FromResult(rows);
    }

    // The dialog tells the fake that a live run is about to start, before its first reading. Each run then follows
    // a fixed script, so the -OwnedSession journey needs no timing: run 1 has three busy turns (5 to 7), and run 2
    // has one failed reading, its second, which ends it. The CPU of the first container is 10 plus the reading.
    // Unlike Core, this fake keeps the owner confirmed after a failed reading, so that the journey can go on.
    internal void NoteLiveUsageStarting()
    {
        lock (gate)
        {
            liveRun++;
            liveRead = 0;
            liveActive = true;
        }
    }

    // Reads after a live run are snapshots again.
    internal void NoteLiveUsageEnded()
    {
        lock (gate)
            liveActive = false;
    }

    private static IReadOnlyList<ContainerStatsSample> LiveUsageRows(int run, int reading)
    {
        if (run == 1 && reading is >= 5 and <= 7)
            throw new SessionOperationBusyException();
        if (run == 2 && reading == 2)
            throw new IOException("Native smoke: a scripted failed reading.");
        return
        [
            new()
            {
                ID = "smoke-live-web", Name = "smoke-live-web",
                CPUPerc = $"{10 + reading}.00%", MemUsage = $"{20 + reading}MiB / 1GiB", MemPerc = "1.00%",
                NetIO = "0B / 0B", BlockIO = "0B / 0B", PIDs = 1
            },
            new()
            {
                ID = "smoke-live-db", Name = "smoke-live-db",
                CPUPerc = "3.00%", MemUsage = "8MiB / 1GiB", MemPerc = "1.00%",
                NetIO = "0B / 0B", BlockIO = "0B / 0B", PIDs = 1
            }
        ];
    }

    internal string EndpointClipboardText { get; private set; } = "";
    internal int EndpointClipboardWrites { get; private set; }
    // The last client configuration that a copy action wrote; the page publishes it so that a journey can compare it.
    internal string ConfigurationClipboardText { get; private set; } = "";
    internal int ConfigurationClipboardWrites { get; private set; }
    internal string ResourceUsageClipboardText { get; private set; } = "";
    internal int ResourceUsageClipboardWrites { get; private set; }

    public bool TrySetText(string text, ClipboardWriteOptions options)
    {
        if (options != ClipboardWriteOptions.Private)
            return false;
        if (SyntheticConfigurationTexts(channelMode).Contains(text, StringComparer.Ordinal))
        {
            ConfigurationClipboardText = text;
            ConfigurationClipboardWrites++;
            Changed?.Invoke();
            return true;
        }
        if (text == OwnedNetworkId ||
            text == OwnedNetworkEndpointContainerId ||
            text == OwnedNetworkMissingContainerId)
        {
            EndpointClipboardText = text;
            EndpointClipboardWrites++;
            Changed?.Invoke();
            return true;
        }
        // Copy details of the log. A copy with the value that must never leave the log is refused, so the scenario fails.
        if (text.Contains(RunWslcText, StringComparison.Ordinal))
            return !text.Contains(LogSecretCanary, StringComparison.Ordinal);
        if (text.Contains('\t'))
        {
            ResourceUsageClipboardText = text;
            ResourceUsageClipboardWrites++;
            Changed?.Invoke();
            return true;
        }
        return false;
    }

    internal void CopyInspectText(string text)
    {
        if (text == "smoke-container")
        {
            Record("copy:container-id");
            return;
        }

        if (text == "example.invalid/podwin/smoke:fixture")
        {
            Record("copy:container-image");
            return;
        }
        if (text == "/synthetic/volumes/smoke-volume")
        {
            Record("copy:volume-mountpoint");
            return;
        }
        var hidden = new ContainerInspectRedactor(inspectJson);
        foreach (var projection in new[] { hidden, hidden.RevealEnvironmentValues() })
        {
            var kind = text == projection.CopyJson() ? "json"
                : text == projection.CopyAllEnvironmentVariables() ? "all"
                : text == projection.CopyEnvironmentVariable("SMOKE_TOKEN") ||
                  text == projection.CopyEnvironmentVariable("SMOKE_MODE") ? "variable" : null;
            if (kind is null)
                continue;
            Record($"copy:{kind}:{(projection.EnvironmentValuesRevealed ? "revealed" : "hidden")}");
            return;
        }
        throw new InvalidOperationException("Native smoke refused non-fixture clipboard data.");
    }

    // Replaces the real gate, which runs wsl.exe and activates the WSLc SDK.
    public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool blocked;
        lock (gate)
        {
            blocked = unknownArchitectureMode ||
                prerequisiteRetry && operation == RuntimeOperation.Discover && ++discoveryChecks == 2;
            trace.Add($"gate:{operation}");
            if (blocked)
                trace.Add(unknownArchitectureMode
                    ? "prerequisite:UnsupportedArchitecture"
                    : "prerequisite:PlatformMissing");
        }
        Changed?.Invoke();
        return Task.FromResult(new RuntimePrerequisiteReport(
            unknownArchitectureMode
                ? [new(PrerequisiteFailure.UnsupportedArchitecture)]
                : blocked ? [new(PrerequisiteFailure.PlatformMissing)] : []));
    }

    public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (arguments.SequenceEqual(["info", "--format", "json"]))
        {
            bool registered;
            lock (gate)
            {
                registered = ownedRegistered;
                trace.Add("info");
            }
            Changed?.Invoke();
            var sessions = new List<string>();
            // The listing scenario shows one PC whose only session is the one that PodWin made.
            if (!emptyPicker && !listingMode)
                sessions.Add("""{"ID":69,"Name":"UI smoke"}""");
            if (!emptyPicker && longSessionName)
                sessions.Add($$"""{"ID":71,"Name":"{{LongSessionName}}"}""");
            if (registered)
                sessions.Add("""{"ID":70,"Name":"PodWin"}""");
            if (!emptyPicker && retainedSandboxStorage)
                sessions.Add("""{"ID":72,"Name":"9a2b3c4d111142228333944455556666"}""");
            return Task.FromResult(new CommandResult(0,
                $$"""{"Client":{"Version":"{{ClientVersionReported}}"},"Server":{"SessionManagerVersion":"{{ServerVersionReported}}","Sessions":[""" +
                string.Join(',', sessions) + "]}}", ""));
        }
        if (cleanupMode && CleanupCommand(arguments) is { } cleaned)
        {
            Changed?.Invoke();
            return Task.FromResult(cleaned);
        }
        // The listing scenario answers every read of the session that PodWin made from its own table of one believable PC.
        if (listingMode && ListingRead(arguments) is { } listed)
        {
            Changed?.Invoke();
            return Task.FromResult(listed);
        }
        // PodWin creates volumes only in the session that it made. In the Volumes scenario that session answers every
        // command like "UI smoke" and leaves the same trace, so one set of rows and one script serve both.
        if (volumesScenario && arguments.ToArray() is ["--session", "PodWin", .. var ownedCommand])
        {
            lock (gate)
            {
                if (!ownedRegistered)
                    throw new InvalidOperationException("The synthetic owned session is not registered.");
            }
            arguments = ["--session", "UI smoke", .. ownedCommand];
        }
        if (ownedSessionLaunch && arguments.ToArray() is
            ["--session", "PodWin", "network", "create", .. var networkCreateTail] &&
            TryParseNetworkCreate(networkCreateTail) is { } networkCreate)
            return Task.FromResult(CreateSmokeNetwork(networkCreate));
        if (ownedSessionLaunch && arguments.ToArray() is
            ["--session", "PodWin", "network", "connect" or "disconnect", .. var attachTail] &&
            TryParseAttachment(arguments[3] == "connect", attachTail) is { } attachment)
            return Task.FromResult(ChangeSmokeAttachment(attachment));
        if (OwnedRead(arguments) is { } owned)
        {
            bool injectedFailure;
            lock (gate)
            {
                if (!ownedRegistered)
                    throw new InvalidOperationException("The synthetic owned session is not registered.");
                injectedFailure = TakeReadFailure(owned.Entry) || SessionSwitchConnectReadFails(owned.Entry);
                trace.Add(injectedFailure ? owned.Entry + "-fail" : owned.Entry);
                if (owned.Entry == "owned:network-remove")
                {
                    Interlocked.Increment(ref networkMutations);
                    networkRemoved = true;
                    failingRead = "owned:networks";
                }
                // A read that fails shows nothing, so the lag waits for the next one that works.
                else if (owned.Entry == "owned:networks" && !injectedFailure)
                    laggingNetwork = null;
                // The container list is the last command of a read, so a lagging container stays out until the read ends.
                else if (owned.Entry == "owned:container-inspect" && !injectedFailure)
                    laggingContainer = null;
            }
            Changed?.Invoke();
            return Task.FromResult(injectedFailure
                ? new CommandResult(5, "", "Synthetic inventory failure.")
                : new CommandResult(0, owned.Output, ""));
        }
        if (HasHealthContainers && arguments.ToArray() is
            ["--session", "UI smoke", "container", "inspect", "--format", "json", var healthId] &&
            HealthContainers.FirstOrDefault(row => row.Id == healthId) is { } healthRow)
        {
            Record("inspect");
            return Task.FromResult(new CommandResult(0, HealthInspectJson(healthRow), ""));
        }
        if (arguments.SequenceEqual(
            ["--session", "UI smoke", "container", "inspect", "--format", "json",
                (containerActions || containerStart) ? ContainerActionsId : "smoke-container"]))
        {
            Record("inspect");
            var output = inspectJson;
            if (containerStart)
            {
                var started = Volatile.Read(ref containerStarted) != 0;
                var container = JsonNode.Parse(output)!.AsArray()[0]!.AsObject();
                container["Id"] = ContainerActionsId;
                var state = container["State"]!.AsObject();
                state["Status"] = started ? "running" : "exited";
                state["Running"] = started;
                state["ExitCode"] = started ? 0 : 1;
                state["FinishedAt"] = started ? "" : "2026-01-01T00:00:02Z";
                output = container.Parent!.ToJsonString();
            }
            return Task.FromResult(new CommandResult(0, output, ""));
        }
        if (arguments.SequenceEqual(["--session", "UI smoke", "image", "inspect", "--format", "json", SmokeImageId]))
        {
            Record("image-inspect");
            return Task.FromResult(new CommandResult(0, imageInspectJson, ""));
        }
        if (arguments.SequenceEqual(["--session", "UI smoke", "volume", "list", "--format", "json"]))
        {
            bool failVolumes, removed;
            string? lagging = null;
            lock (gate)
            {
                (failVolumes, removed) = (TakeReadFailure("volumes"), volumeRemoved);
                // A read that fails shows nothing, so the lag waits for the next one that works.
                if (!failVolumes)
                    (lagging, laggingVolume) = (laggingVolume, null);
            }
            Record(failVolumes ? "volumes-fail" : "volumes");
            return Task.FromResult(failVolumes
                ? new CommandResult(5, "", "Synthetic inventory failure.")
                : new CommandResult(0, !volumesScenario ? volumeListJson : VolumeListRows(removed, lagging), ""));
        }
        if (volumesScenario && arguments.ToArray() is
            ["--session", "UI smoke", "volume", "create", "--driver", var createDriver, .. var createTail] &&
            TryParseVolumeCreate(createDriver, createTail))
            return Task.FromResult(CreateSmokeVolume(createTail[^1], createDriver));
        if (arguments.SequenceEqual(
            ["--session", "UI smoke", "volume", "inspect", "--format", "json", SmokeVolumeName]))
        {
            Record("volume-inspect");
            return Task.FromResult(new CommandResult(0, volumeInspectJson, ""));
        }
        if (arguments.SequenceEqual(
            ["--session", "UI smoke", "volume", "remove", SmokeVolumeName]))
        {
            Interlocked.Increment(ref volumeMutations);
            lock (gate)
                (volumeRemoved, failingRead) = (true, "volumes");
            Record("volume-remove");
            return Task.FromResult(new CommandResult(0, "", ""));
        }
        if ((containerActions || containerStart) && arguments.ToArray() is
            ["--session", "UI smoke", "container", var action, .. var actionTail] &&
            actionTail.LastOrDefault() == ContainerActionsId &&
            action is "start" or "stop" or "restart" or "rm")
        {
            Interlocked.Increment(ref containerMutations);
            if (action == "start")
                Interlocked.Exchange(ref containerStarted, 1);
            else if (action == "rm")
                lock (gate)
                    (containerRemoved, failingRead) = (true, "containers");
            Record($"container-{action}");
            return Task.FromResult(new CommandResult(
                0, action == "rm" ? ContainerActionsId : "", ""));
        }
        if (arguments.ToArray() is
            ["--session", "UI smoke", "image", "remove", SmokeImageId, "--no-prune",
                .. var imageRemoveOptions] &&
            (imageRemove && imageRemoveOptions is ["--force"] ||
             imagePrune && imageRemoveOptions.Length == 0))
        {
            if (!imageRemove && !imagePrune)
                throw new InvalidOperationException("Image removal is not enabled for this native smoke fixture.");
            Interlocked.Increment(ref imageMutations);
            if (imagePrune)
                lock (gate)
                    failingRead = "containers";
            Record($"{(imagePrune ? "image-prune" : "image-remove")}:{SmokeImageId[..19]}");
            return Task.FromResult(new CommandResult(0, $"Deleted: {SmokeImageId}", ""));
        }
        var containers = arguments.SequenceEqual(
            ["--session", "UI smoke", "container", "list", "--all", "--no-trunc", "--format", "json"]);
        var images = arguments.SequenceEqual(
            ["--session", "UI smoke", "image", "list", "--all", "--no-trunc", "--format", "json"]);
        if (!containers && !images)
            throw new InvalidOperationException("The native smoke runtime rejected an unexpected command.");
        bool failRead, containerGone;
        lock (gate)
        {
            var read = Interlocked.Increment(ref inventoryReads);
            containerGone = containerRemoved;
            failRead = TakeReadFailure(containers ? "containers" : "images") ||
                       !largeInventory && !volumesScenario && !imageRemove && !imagePrune &&
                       !containerStart && !containerActions && !sessionSwitchMode && read > 2;
            trace.Add((containers ? "containers" : "images") + (failRead ? "-fail" : ""));
        }
        Changed?.Invoke();
        return Task.FromResult(failRead
            ? new CommandResult(5, "", "Synthetic inventory failure.")
            : new CommandResult(0, largeInventory ? containers ? largeContainers : largeImages : containers
                ? imagePrune
                    ? ""
                    : containerActions
                        ? containerGone ? HealthContainerRows : string.Join('\n',
                            $$"""{"ID":"{{ContainerActionsId}}","Names":"smoke-web","Image":"smoke:latest","State":"running","Status":"Up","Ports":""}""",
                            HealthContainerRows)
                        : containerStart
                            ? containerStart && Volatile.Read(ref containerStarted) == 0
                                ? $$"""{"ID":"{{ContainerActionsId}}","Names":"smoke-web","Image":"smoke:latest","State":"exited","Status":"Exited","Ports":""}"""
                                : $$"""{"ID":"{{ContainerActionsId}}","Names":"smoke-web","Image":"smoke:latest","State":"running","Status":"Up","Ports":""}"""
                    : agentSandboxScenarioMode == NativeSmokeAgentSandboxScenario.ServingPopulated
                        ? string.Join('\n',
                            $$"""{"ID":"{{new string('a', 64)}}","Names":"sandbox-a","Image":"ubuntu:24.04","State":"running","Status":"Up","Ports":""}""",
                            $$"""{"ID":"{{new string('b', 64)}}","Names":"sandbox-b","Image":"ubuntu:24.04","State":"exited","Status":"Exited","Ports":""}""",
                            $$"""{"ID":"{{new string('c', 64)}}","Names":"sandbox-c","Image":"ubuntu:24.04","State":"running","Status":"Up","Ports":""}""")
                    : containerHealth
                        ? string.Join('\n',
                            """{"ID":"smoke-container","Names":"smoke-web","Image":"smoke:latest","State":"running","Status":"Up","Ports":""}""",
                            HealthContainerRows)
                    : """{"ID":"smoke-container","Names":"smoke-web","Image":"smoke:latest","State":"running","Status":"Up","Ports":""}"""
                : imageMutations > 0
                    ? ""
                    : imagePrune
                        ? $$"""{"ID":"{{SmokeImageId}}","Repository":"<none>","Tag":"<none>","Size":"1 MB"}"""
                        : imageRemove
                            ? $$"""{"ID":"{{SmokeImageId}}","Repository":"smoke","Tag":"latest","Size":"1 MB"}"""
                            : $$"""{"ID":"{{SmokeImageId}}","Repository":"smoke","Tag":"latest","Size":"1048576 B"}""", ""));
    }

    internal const string ContainerActionsId =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    // One container for each health state, listed after the primary container so that it stays the first row.
    // The status text is what the engine passes on, and each inspect has the matching Health object. The synthetic
    // output of the health command must never reach a screen, a copy or a log.
    internal sealed record HealthContainer(string Id, string Name, string State, string Status, string Variant);

    internal const string HealthOutputCanary = "synthetic-health-output-secret";

    internal static readonly IReadOnlyList<HealthContainer> HealthContainers =
    [
        new(new string('5', 64), "smoke-web-healthy", "running", "Up 3 minutes (healthy)", "healthy"),
        new(new string('6', 64), "smoke-web-unhealthy", "running", "Up 3 minutes (unhealthy)", "unhealthy"),
        new(new string('7', 64), "smoke-web-starting", "running", "Up 5 seconds (health: starting)", "starting"),
        new(new string('8', 64), "smoke-web-unreported", "running", "Up 10 seconds", "unreported"),
        new(new string('9', 64), "smoke-web-stopped", "exited", "Exited (0) 2 minutes ago", "stopped")
    ];

    private static string HealthContainerRows => string.Join('\n', HealthContainers.Select(row =>
        $$"""{"ID":"{{row.Id}}","Names":"{{row.Name}}","Image":"smoke:latest","State":"{{row.State}}","Status":"{{row.Status}}","Ports":""}"""));

    private bool HasHealthContainers => containerHealth || containerActions;

    private static string HealthInspectJson(HealthContainer row)
    {
        var container = JsonNode.Parse(inspectJson)!.AsArray()[0]!.AsObject();
        container["Id"] = row.Id;
        container["Name"] = "/" + row.Name;
        var running = row.State == "running";
        var state = container["State"]!.AsObject();
        state["Status"] = row.State;
        state["Running"] = running;
        state["FinishedAt"] = running ? "" : "2026-01-01T00:02:00Z";
        JsonObject Result(string end, int exitCode) => new()
        {
            ["Start"] = "2026-01-01T00:00:00Z", ["End"] = end, ["ExitCode"] = exitCode, ["Output"] = HealthOutputCanary
        };
        JsonObject Health(string word, int streak, params JsonObject[] log) => new()
        {
            ["Status"] = word, ["FailingStreak"] = streak, ["Log"] = new JsonArray(log)
        };
        container["Config"]!["Healthcheck"] = JsonNode.Parse(
            """{"Test":["CMD-SHELL","true"],"Interval":30000000000,"Timeout":5000000000,"StartPeriod":0,"Retries":3}""");
        switch (row.Variant)
        {
            case "healthy" or "stopped":
                state["Health"] = Health("healthy", 0, Result("2026-01-01T00:02:00Z", 0));
                break;
            case "unhealthy":
                state["Health"] = Health("unhealthy", 3, Result("2026-01-01T00:01:00Z", 1),
                    Result("2026-01-01T00:01:30Z", 1), Result("2026-01-01T00:02:00Z", 1));
                break;
            case "starting":
                state["Health"] = Health("starting", 0);
                break;
        }
        return container.Parent!.ToJsonString();
    }
    internal const string OwnedNetworkId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    internal const string OwnedDeletableNetworkId =
        "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
    internal const string OwnedNetworkEndpointContainerId =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    internal const string OwnedNetworkMissingContainerId =
        "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private readonly IReadOnlyList<string> ownedNetworkRemoveArguments =
        NetworkMutationCommandBuilder.BuildRemove(
            new(70, "PodWin"), OwnedDeletableNetworkId,
            new(newerWslc ? "3.1.1" : "3.0.4", null, null, 26300,
                RuntimeArchitecture.X64, RuntimeChannel.Direct));

    private const string ownedNetworkList = """
        {"ID":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","Name":"podwin-smoke","CreatedAt":"2026-01-01 00:00:00 +0000 UTC","Driver":"bridge","Scope":"local","IPv4":"true","IPv6":"false","Internal":"false","Labels":""}
        {"ID":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","Name":"podwin-empty","CreatedAt":"2026-01-01 00:00:00 +0000 UTC","Driver":"bridge","Scope":"local","IPv4":"true","IPv6":"false","Internal":"false","Labels":""}
        """;

    private const string ownedNetworkContainers =
        """{"ID":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","Names":"smoke-endpoint","Image":"smoke:latest","State":"running","Status":"Up","Ports":""}""";

    private const string ownedNetworkContainerInspect = """
        [{"Id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","Name":"/smoke-endpoint",
          "Created":"2026-01-01T00:00:00Z","Image":"smoke:latest",
          "State":{"Status":"running","Running":true,"ExitCode":0,"StartedAt":"2026-01-01T00:00:01Z","FinishedAt":""},
          "HostConfig":{"NetworkMode":"podwin-smoke","Memory":0,"NanoCpus":0,"Ulimits":[],
            "RestartPolicy":{"Name":"no","MaximumRetryCount":0},"CapAdd":[],"CapDrop":[]},
          "Config":{"Image":"smoke:latest","User":"","WorkingDir":"","Env":[],"Labels":{}},
          "Ports":{},"Mounts":[],"Labels":{},"NetworkSettings":{"Networks":{}}}]
        """;

    private const string ownedNetworkInspect = """
        [{"Id":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","Name":"podwin-smoke",
          "Created":"2026-01-01T00:00:00Z","Driver":"bridge","Scope":"local","EnableIPv4":true,"EnableIPv6":false,
          "Internal":false,"Attachable":false,"Ingress":false,"ConfigOnly":false,"ConfigFrom":{"Network":""},
          "IPAM":{"Driver":"default","Config":[{"Subnet":"192.0.2.0/24","Gateway":"192.0.2.1"}],"Options":{}},
          "Options":{},"Labels":{},"Containers":{
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa":{"Name":"smoke-endpoint","EndpointID":"","MacAddress":"","IPv4Address":"192.0.2.2/24","IPv6Address":""},
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb":{"Name":"missing-endpoint","EndpointID":"","MacAddress":"","IPv4Address":"192.0.2.3/24","IPv6Address":""}
          },"Status":{}}]
        """;

    private const string ownedDeletableNetworkInspect = """
        [{"Id":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","Name":"podwin-empty",
          "Created":"2026-01-01T00:00:00Z","Driver":"bridge","Scope":"local","EnableIPv4":true,"EnableIPv6":false,
          "Internal":false,"Attachable":false,"Ingress":false,"ConfigOnly":false,"ConfigFrom":{"Network":""},
          "IPAM":{"Driver":"default","Config":[],"Options":{}},"Options":{},"Labels":{},"Containers":{},"Status":{}}]
        """;

    internal const string OwnedPullReference = "example.invalid/podwin/pulled:fixture";
    internal const string TagAliasReference = "example.invalid/podwin/alias:fixture";
    internal const string TagExistingReference = "example.invalid/podwin/existing:fixture";
    internal const string TagCollisionReference = "example.invalid/podwin/collision:fixture";
    internal const string TagStaleReference = "example.invalid/podwin/stale:fixture";
    internal const string TagUncertainReference = "example.invalid/podwin/uncertain:fixture";

    // Names on Docker Hub, which Docker reads in several spellings and the list shows in the short one. Another image holds
    // held:hub, and podwin-long:latest is free. The image of the journey has smoke:latest.
    internal const string TagHeldHubName = "held:hub";
    internal const string TagFreeHubName = "podwin-long:latest";
    internal const string TagHeldHubImageId = "sha256:dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";

    internal const string FailingPullReference = "example.invalid/podwin/failing:fixture";
    internal const string CancelablePullReference = "example.invalid/podwin/cancelable:fixture";
    internal const string RefreshFailedPullReference = "example.invalid/podwin/refresh-failed:fixture";

    private const string pulledImageList = """
        {"ID":"smoke-pulled-image","Repository":"example.invalid/podwin/pulled","Tag":"fixture","Size":"2 MB"}
        """;

    // The one image that the -ImagePicker scenario has on this PC. It is the image of Alpine Linux, which the catalog marks for the
    // sandbox trial, so that its starter offers the link. The owned session answers its list row and its inspect.
    internal static readonly string PickerAlpineImageId = "sha256:" + new string('c', 64);

    private static readonly string pickerAlpineImageList =
        $$"""{"ID":"{{PickerAlpineImageId}}","Repository":"alpine","Tag":"latest","Size":"8 MB"}""";

    private static readonly string pickerAlpineInspectJson = $$$"""
        [{"Id":"{{{PickerAlpineImageId}}}","RepoTags":["alpine:latest"],"RepoDigests":["alpine@sha256:{{{new string('d', 64)}}}"],"Parent":"",
          "Comment":"Synthetic fixture","Created":"2026-01-01T00:00:00Z","Author":"synthetic-author",
          "Architecture":"amd64","Os":"linux","Size":8388608,"Metadata":{"LastTagTime":"2026-01-01T00:00:00Z"},
          "Config":{"Cmd":["/bin/sh"],"Entrypoint":[],"Env":[],"Labels":{},
            "StopSignal":"SIGTERM","User":"","WorkingDir":"/"},
          "RootFS":{"Type":"layers","Layers":["sha256:1111111111111111111111111111111111111111111111111111111111111111"]}}]
        """;

    // What the owned session lists before anything is tagged: nothing, until the synthetic pull succeeds, and in the -ImagePicker
    // scenario the one image of this PC first.
    private string OwnedPlainImageList() => string.Join('\n', new[]
    {
        imagePickerMode ? pickerAlpineImageList : "",
        ownedImagePulled ? pulledImageList : ""
    }.Where(rows => rows.Length > 0));

    // Synthetic container-run scenarios: each image reference selects one outcome of the real executor.
    internal const string RunRunningReference = "example.invalid/podwin/run-running:fixture";
    internal const string RunLoopbackReference = "example.invalid/podwin/run-loopback:fixture";
    internal const string RunWildcardReference = "example.invalid/podwin/run-wildcard:fixture";
    internal const string RunQuickExitReference = "example.invalid/podwin/run-quick-exit:fixture";
    internal const string RunNameConflictReference = "example.invalid/podwin/run-name-conflict:fixture";
    internal const string RunPortConflictReference = "example.invalid/podwin/run-port-conflict:fixture";
    /// <summary>What the fake WSLc says about a Run that it can't create or start. The result shows it as it is.</summary>
    internal const string RunWslcText =
        @"Synthetic runtime failure: C:\PodWinTest\empty can't be shared with sandbox 5f2c9d10-7a41-4c1e-9b0e-2f6d8c3a1b90";
    internal const string RunStartFailureReference = "example.invalid/podwin/run-start-failure:fixture";
    internal const string RunSessionLostReference = "example.invalid/podwin/run-session-lost:fixture";
    internal const string RunListFailureReference = "example.invalid/podwin/run-list-failure:fixture";
    internal const string RunImageChangedReference = "example.invalid/podwin/run-image-changed:fixture";
    internal const string RunImageMissingReference = "example.invalid/podwin/run-image-missing:fixture";
    internal const string RunRefreshFailedReference = "example.invalid/podwin/run-refresh-failed:fixture";
    // An image that starts a shell: it ends at once with code 0, unless the arguments are exactly the ones that the form suggests.
    internal const string RunShellReference = "example.invalid/podwin/run-shell:fixture";
    // A create that WSLc refuses without a cause that PodWin knows: with nothing left behind, with a container that appeared all
    // the same, and with a list that can't be read afterwards.
    internal const string RunCreateFailureReference = "example.invalid/podwin/run-create-failure:fixture";
    internal const string RunCreateLeftoverReference = "example.invalid/podwin/run-create-leftover:fixture";
    internal const string RunCreateUnreadReference = "example.invalid/podwin/run-create-unread:fixture";

    private static readonly string[] runReferences =
    [
        RunRunningReference, RunLoopbackReference, RunWildcardReference, RunQuickExitReference,
        RunNameConflictReference, RunPortConflictReference, RunStartFailureReference, RunSessionLostReference,
        RunListFailureReference, RunImageChangedReference, RunImageMissingReference, RunRefreshFailedReference,
        RunCreateFailureReference, RunCreateLeftoverReference, RunCreateUnreadReference,
        RunShellReference
    ];

    private sealed record RunRow(string Name, string Image, string State, OrdinaryRunPort? Port, string BindHost, int ExitCode = 3);

    internal int ContainerRunCreates => Volatile.Read(ref containerRunCreates);

    // The shipped catalog names only real images, so the fixture's shell image joins it as a copy of a real shell starter.
    internal static SafeStartersCatalog? WithShellStarter(SafeStartersCatalog? catalog) =>
        catalog?.Items.FirstOrDefault(item => item.LaunchKind == StarterLaunchKind.Shell) is { } shell
            ? catalog with { Items = catalog.Items.Add(shell with { PullReference = RunShellReference }) }
            : catalog;

    internal static string RunImageId(string reference) =>
        "sha256:" + (Array.IndexOf(runReferences, reference) + 1).ToString("x64", System.Globalization.CultureInfo.InvariantCulture);

    internal RuntimeCapabilityContext ContainerRunCapabilityContext(RuntimeChannel channel) =>
        new(listingMode ? ListingWslcVersion : RunFakeMode ? RunSmokeWslcVersion : smokeClientVersion,
            listingMode ? ListingWslcVersion : RunFakeMode ? RunSmokeWslcVersion : smokeClientVersion,
            WslcSdk.PackageVersion, 26300,
            unknownArchitectureMode ? RuntimeArchitecture.Unknown : RuntimeArchitecture.X64, channel);

    // The Run form's reads of this PC, as fakes. The folder checker, the picker and the ports never touch the disk or the
    // network, and the presets stay in memory.
    internal const string RunSmokeWslcVersion = "3.1.1";
    internal const string RunSmokeFolder = @"C:\SmokeData";
    internal const string RunSmokeMissingFolder = @"C:\SmokeMissing";
    internal const string RunSmokeLinkFolder = @"C:\SmokeLink";
    // A short name that Windows says is C:\SmokeData, and a folder that Windows can't place at all.
    internal const string RunSmokeAliasFolder = @"C:\SMOKED~1";
    internal const string RunSmokeUnplacedFolder = @"C:\SmokeUnplaced";
    internal const int RunSmokePortInUse = 8090;
    // A port that Windows doesn't let PodWin use, like the ranges that Hyper-V reserves: a bind is refused.
    internal const int RunSmokePortReserved = 8091;

    internal IRunFolderChecker RunFolderChecker { get; } = new SmokeRunFolderChecker();

    internal IHostPortReader RunPortReader { get; } =
        pullAndRun ? new SmokePullAndRunPortReader() : new SmokeRunPortReader();

    internal IRunFolderPicker RunFolderPicker { get; } = new SmokeRunFolderPicker(listing ? ListingFolder : RunSmokeFolder);

    internal static IRunPresetStore CreateRunPresetStore() => new SmokeRunPresetStore();

    private sealed class SmokeRunFolderChecker : IRunFolderChecker
    {
        public RunFolderCheck Check(string path) => path switch
        {
            RunSmokeFolder => RunFolderCheck.Shareable(path),
            ListingFolder => RunFolderCheck.Shareable(path),
            RunSmokeAliasFolder => RunFolderCheck.Shareable(RunSmokeFolder),
            RunSmokeMissingFolder => RunFolderCheck.Refused(RunFolderProblem.Missing),
            RunSmokeLinkFolder => RunFolderCheck.Refused(RunFolderProblem.Link),
            RunSmokeUnplacedFolder => RunFolderCheck.Refused(RunFolderProblem.RealPathUnknown),
            @"C:\" => RunFolderCheck.Refused(RunFolderProblem.DriveRoot),
            _ when path.StartsWith(@"\\", StringComparison.Ordinal) => RunFolderCheck.Refused(RunFolderProblem.NotLocal),
            _ => RunFolderCheck.Refused(RunFolderProblem.Invalid)
        };
    }

    private sealed class SmokeRunPortReader : IHostPortReader
    {
        public HostPortSnapshot Read() =>
            new([RunSmokePortInUse], port => port == RunSmokePortReserved ? HostPortState.Reserved : HostPortState.Free);
    }

    private sealed class SmokeRunFolderPicker(string folder) : IRunFolderPicker
    {
        public Task<string?> PickAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(folder);
    }

    // Like the file, it leaves a hidden value out of a preset that did not ask for it.
    private sealed class SmokeRunPresetStore : IRunPresetStore
    {
        private System.Collections.Immutable.ImmutableArray<RunPreset> presets = [];

        public Task<RunPresetLoadResult> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(new RunPresetLoadResult(presets));

        public Task SaveAsync(System.Collections.Immutable.ImmutableArray<RunPreset> next, CancellationToken cancellationToken)
        {
            presets = [.. next.Select(preset => preset with
            {
                Values = preset.Values with
                {
                    Environment = [.. preset.Values.Environment.Select(variable =>
                        variable.Hidden && !preset.IncludesHiddenValues ? variable with { Value = null } : variable)]
                }
            })];
            return Task.CompletedTask;
        }

        public Task StartNewAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    internal RuntimeCapabilityContext ContainerActionsCapabilityContext(RuntimeChannel channel) =>
        ContainerRunCapabilityContext(channel);

    private Task<OrdinaryContainerRunResult> RunSyntheticContainerAsync(
        OrdinaryContainerRunPlan plan, CancellationToken cancellationToken) =>
        OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified, () => RunLogging.Observe(new RunSession(this, plan.ImageReference), plan, runLog),
            runTimeProvider, cancellationToken, RunFolderChecker, RunPortReader);

    private static string RunImageList() => string.Join('\n', runReferences.Select(reference =>
    {
        int split = reference.LastIndexOf(':');
        return new JsonObject
        {
            ["ID"] = RunImageId(reference), ["Repository"] = reference[..split],
            ["Tag"] = reference[(split + 1)..], ["Size"] = "2 MB"
        }.ToJsonString();
    }));

    private string RunContainerList()
    {
        lock (gate)
            return string.Join('\n', new[] { ownedNetworkContainers }.Concat(runRows.Select(row => new JsonObject
            {
                ["ID"] = row.Key, ["Names"] = row.Value.Name, ["Image"] = row.Value.Image,
                ["State"] = row.Value.State, ["Status"] = row.Value.State, ["Ports"] = ""
            }.ToJsonString())));
    }

    // The container-shell scenario: a running container that has a user, an exited one, and one that the list shows as running
    // but that has already stopped when it is read again for the review.
    internal const string ShellRunningId = "5555555555555555555555555555555555555555555555555555555555555555";
    internal const string ShellStoppedId = "6666666666666666666666666666666666666666666666666666666666666666";
    internal const string ShellStoppingId = "7777777777777777777777777777777777777777777777777777777777777777";
    internal const string ShellRunningName = "smoke-shell";
    internal const string ShellStoppedName = "smoke-stopped";
    internal const string ShellStoppingName = "smoke-stopping";
    internal const string ShellRunningUser = "1000:1000";

    internal bool IsContainerShell => containerShellMode;

    private static string ShellContainerList() => string.Join('\n',
        ShellContainerRow(ShellRunningId, ShellRunningName, "running", "Up"),
        ShellContainerRow(ShellStoppedId, ShellStoppedName, "exited", "Exited"),
        ShellContainerRow(ShellStoppingId, ShellStoppingName, "running", "Up"));

    private static string ShellContainerRow(string id, string name, string state, string status) => new JsonObject
    {
        ["ID"] = id, ["Names"] = name, ["Image"] = "smoke:latest", ["State"] = state, ["Status"] = status, ["Ports"] = ""
    }.ToJsonString();

    private static bool IsShellContainerId(string id) => id is ShellRunningId or ShellStoppedId or ShellStoppingId;

    private static string ShellContainerInspect(IEnumerable<string> ids)
    {
        var array = new JsonArray();
        foreach (var id in ids)
        {
            var running = id == ShellRunningId;
            var node = JsonNode.Parse(ownedNetworkContainerInspect)!.AsArray()[0]!.DeepClone();
            var name = id switch
            {
                ShellRunningId => ShellRunningName,
                ShellStoppedId => ShellStoppedName,
                _ => ShellStoppingName
            };
            node["Id"] = id;
            node["Name"] = "/" + name;
            node["State"]!["Status"] = running ? "running" : "exited";
            node["State"]!["Running"] = running;
            node["State"]!["ExitCode"] = running ? 0 : 1;
            node["Config"]!["User"] = running ? ShellRunningUser : "";
            array.Add(node);
        }
        return array.ToJsonString();
    }

    internal void RecordShell(string state) => Record("shell:" + state);

    internal IContainerShellLauncher CreateShellLauncher() => new NativeSmokeShellLauncher(this);

    // The Volumes list reads every container in one call, and the fixed endpoint container is one of them.
    private string RunContainerInspect(IEnumerable<string> ids)
    {
        var array = new JsonArray();
        lock (gate)
            foreach (var id in ids)
            {
                if (id == OwnedNetworkEndpointContainerId)
                {
                    array.Add(JsonNode.Parse(ownedNetworkContainerInspect)!.AsArray()[0]!.DeepClone());
                    continue;
                }

                var row = runRows[id];
                var node = JsonNode.Parse(ownedNetworkContainerInspect)!.AsArray()[0]!.DeepClone();
                node["Id"] = id;
                node["Name"] = "/" + row.Name;
                node["Image"] = row.Image;
                node["Config"]!["Image"] = row.Image;
                node["State"]!["Status"] = row.State;
                node["State"]!["Running"] = row.State == "running";
                node["State"]!["ExitCode"] = row.State == "exited" ? row.ExitCode : 0;
                node["Ports"] = row.Port is { } port
                    ? new JsonObject
                    {
                        [$"{port.ContainerPort}/tcp"] = new JsonArray(new JsonObject
                        {
                            ["HostIp"] = row.BindHost,
                            ["HostPort"] = port.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        })
                    }
                    : new JsonObject();
                array.Add(node);
            }
        return array.ToJsonString();
    }

    private sealed class RunSession(NativeSmokeRuntime fixture, string reference) : IOrdinaryRunNativeSession
    {
        public bool IsCapabilityAvailable() =>
            fixture.RunFakeMode && (runReferences.Contains(reference) || PullAndRunRunOf(reference) is not null);

        public IReadOnlyList<OrdinaryNativeImage> ListImages()
        {
            fixture.Record("owned:run-list");
            if (fixture.pullAndRunMode)
                return fixture.PullAndRunNativeImages();
            if (reference == RunListFailureReference)
                throw new IOException("Synthetic image list failure.", unchecked((int)0x80131620));
            return
            [
                .. runReferences.Where(item => item != RunImageMissingReference).Select(item =>
                    new OrdinaryNativeImage(item, item == RunImageChangedReference
                        ? new string('e', 64)
                        : RunImageId(item)["sha256:".Length..]))
            ];
        }

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
        {
            fixture.Record("owned:run-create");
            int index = Interlocked.Increment(ref fixture.containerRunCreates);
            if (reference == RunNameConflictReference)
                throw CreateFailure(unchecked((int)0x800700B7));
            if (reference == RunCreateFailureReference)
                throw CreateFailure(OrdinaryRunFailureCodes.Unspecified, runWslcRawMessage);
            if (reference == RunCreateUnreadReference)
            {
                lock (fixture.gate)
                    fixture.failingRead = "owned:containers";
                throw CreateFailure(OrdinaryRunFailureCodes.Unspecified);
            }
            string id = index.ToString("x64", System.Globalization.CultureInfo.InvariantCulture);
            lock (fixture.gate)
                fixture.runRows[id] = new(spec.Name, spec.ImageName, "created", spec.Port,
                    reference == RunWildcardReference ? "0.0.0.0" : "127.0.0.1");
            if (reference == RunCreateLeftoverReference)
                throw CreateFailure(OrdinaryRunFailureCodes.Unspecified);
            // The first process that SdkOrdinaryContainerSettings sends. The command line route opens its container with one.
            var hasFirstProcess = spec.Route == OrdinaryRunRoute.Cli || !spec.Command.IsDefaultOrEmpty ||
                !spec.Environment.IsDefaultOrEmpty || spec.WorkingDirectory.Length > 0;
            return new RunContainer(fixture, reference, id, spec.Command, hasFirstProcess);
        }

        // The number goes through the classification of the real adapter, so the fixture never names a cause that WSLc didn't give.
        private static OrdinaryRunNativeException CreateFailure(int hresult, string said = RunWslcText) =>
            new(OrdinaryRunFailureCodes.OnCreate(hresult), hresult, new IOException(said, hresult));
    }

    private sealed class RunContainer(
        NativeSmokeRuntime fixture, string reference, string id, ImmutableArray<string> command, bool hasFirstProcess)
        : IOrdinaryRunNativeContainer
    {
        private readonly bool endsAtOnce = reference == RunShellReference && command is not ["sleep", "300"];

        public string Id => id;

        public void Start()
        {
            fixture.Record("owned:run-start");
            (OrdinaryContainerRunFailure Failure, int HResult)? failure = reference switch
            {
                RunPortConflictReference => (OrdinaryContainerRunFailure.PortConflict, unchecked((int)0x80072740)),
                RunStartFailureReference => (OrdinaryContainerRunFailure.Unclassified, unchecked((int)0x80004005)),
                RunSessionLostReference => (OrdinaryContainerRunFailure.SessionLost, unchecked((int)0x800706BA)),
                _ when PullAndRunRunOf(reference) == PullAndRunRun.StartFails =>
                    (OrdinaryContainerRunFailure.PortConflict, unchecked((int)0x80072740)),
                _ => null
            };
            if (failure is { } known)
                throw new OrdinaryRunNativeException(known.Failure, known.HResult, new IOException(RunWslcText, known.HResult));
            lock (fixture.gate)
            {
                fixture.runRows[id] = fixture.runRows[id] with
                {
                    State = endsAtOnce || reference == RunQuickExitReference || PullAndRunRunOf(reference) == PullAndRunRun.ExitsQuickly
                        ? "exited" : "running",
                    ExitCode = endsAtOnce ? 0 : 3
                };
                if (reference == RunRefreshFailedReference)
                    fixture.failingRead = "owned:containers";
            }
        }

        // Like the SDK, it gives no exit code for a container without a first process. Only the inspect has that one.
        public OrdinaryNativeObservation Observe() =>
            endsAtOnce ? new(OrdinaryNativeState.Exited, hasFirstProcess ? 0 : null)
            : reference == RunQuickExitReference || PullAndRunRunOf(reference) == PullAndRunRun.ExitsQuickly
                ? new(OrdinaryNativeState.Exited, hasFirstProcess ? 3 : null)
                : new(OrdinaryNativeState.Running, null);

        public void Dispose()
        {
        }
    }
    // "Pull & run": starters of the shipped catalog that each end in their own way. The references are the pull references of the
    // catalog, and Docker lists them by their short names. Every ID is a full digest. Nothing here uses the network or a real runtime.
    internal enum PullAndRunPull { Succeeds, Fails, ListFails, NotListed, Unknown }

    internal enum PullAndRunRun { Runs, ExitsQuickly, StartFails, ImageChanges }

    private sealed record PullAndRunStarter(string Reference, PullAndRunPull Pull, PullAndRunRun Run);

    // NGINX is the whole journey. Caddy exits at once, Apache is created and can't start, Prometheus can't be pulled, Redis is pulled and
    // its list can't be read, Valkey is pulled and is not in the list, Memcached changes its ID before it is created, PostgreSQL
    // needs a password, and the pull of MongoDB ends without an answer.
    private static readonly PullAndRunStarter[] pullAndRunStarters =
    [
        new("docker.io/library/nginx:alpine", PullAndRunPull.Succeeds, PullAndRunRun.Runs),
        new("docker.io/library/caddy:alpine", PullAndRunPull.Succeeds, PullAndRunRun.ExitsQuickly),
        new("docker.io/library/httpd:alpine", PullAndRunPull.Succeeds, PullAndRunRun.StartFails),
        new("quay.io/prometheus/prometheus:latest", PullAndRunPull.Fails, PullAndRunRun.Runs),
        new("docker.io/library/redis:7-alpine", PullAndRunPull.ListFails, PullAndRunRun.Runs),
        new("docker.io/valkey/valkey:8-alpine", PullAndRunPull.NotListed, PullAndRunRun.Runs),
        new("docker.io/library/memcached:alpine", PullAndRunPull.Succeeds, PullAndRunRun.ImageChanges),
        new("docker.io/library/postgres:17-alpine", PullAndRunPull.Succeeds, PullAndRunRun.Runs),
        new("docker.io/library/mongo:8", PullAndRunPull.Unknown, PullAndRunRun.Runs)
    ];

    // The port that the web starters suggest is in use on this PC, so their forms move to the next one.
    internal const int PullAndRunPortInUse = 8080;
    // A container that exists once a starter was pulled: the name of the form of NGINX is taken, so the form numbers it.
    private const string pullAndRunSeedContainerId = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";

    private readonly HashSet<string> pulledStarters = [];

    private sealed class SmokePullAndRunPortReader : IHostPortReader
    {
        public HostPortSnapshot Read() => new([PullAndRunPortInUse], _ => HostPortState.Free);
    }

    // The way that Docker, inside WSLc, lists an image: an official image of Docker Hub by its short name, and every other one in full.
    private static string PullAndRunListedName(string reference)
    {
        const string official = "docker.io/library/";
        const string hub = "docker.io/";
        return reference.StartsWith(official, StringComparison.Ordinal) ? reference[official.Length..]
            : reference.StartsWith(hub, StringComparison.Ordinal) ? reference[hub.Length..]
            : reference;
    }

    private static string PullAndRunImageId(PullAndRunStarter starter) =>
        "sha256:" + (Array.IndexOf(pullAndRunStarters, starter) + 1).ToString("x64", System.Globalization.CultureInfo.InvariantCulture);

    private static PullAndRunStarter? PullAndRunOf(string imageName) =>
        pullAndRunStarters.FirstOrDefault(starter => PullAndRunListedName(starter.Reference) == imageName);

    private static PullAndRunRun? PullAndRunRunOf(string imageName) => PullAndRunOf(imageName)?.Run;

    private void PullStarter(ImagePullRequest request, IProgress<ImagePullProgress> progress)
    {
        var starter = pullAndRunStarters.SingleOrDefault(candidate => request == new ImagePullRequest(candidate.Reference))
            ?? throw new InvalidOperationException("Native smoke accepts only the starters of its pull-and-run scenario.");
        progress.Report(new(ImagePullStage.Downloading, 1024, 2048));
        if (starter.Pull == PullAndRunPull.Fails)
        {
            Record("owned:image-pull-fail");
            throw new ImagePullException(unchecked((int)0x80070057));
        }
        if (starter.Pull == PullAndRunPull.Unknown)
        {
            // The runtime stopped answering after the pull began, so nobody can say whether it finished. It did: the image is in the
            // list that follows. A flow that went on after an unknown pull would find it, and open step 2 for it.
            lock (gate)
                pulledStarters.Add(starter.Reference);
            Record("owned:image-pull-unknown");
            throw new TimeoutException("The synthetic pull ended without an answer.");
        }
        progress.Report(new(ImagePullStage.Complete, 2048, 2048));
        lock (gate)
        {
            pulledStarters.Add(starter.Reference);
            runRows.TryAdd(pullAndRunSeedContainerId, new("nginx-web", "nginx:1.0", "exited", null, "127.0.0.1"));
            // The pull worked; the read of the list that follows it fails once.
            if (starter.Pull == PullAndRunPull.ListFails)
                failingRead = "owned:images";
        }
        Record("owned:image-pull");
    }

    // What the pulled starters are called in the list, with two rows that are not the image of a starter: a tag of the same repository
    // and a base image.
    private string PullAndRunImageList()
    {
        lock (gate)
            return string.Join('\n', new[]
            {
                new JsonObject { ["ID"] = "sha256:" + new string('a', 64), ["Repository"] = "alpine", ["Tag"] = "3", ["Size"] = "8 MB" }.ToJsonString(),
                new JsonObject { ["ID"] = "sha256:" + new string('b', 64), ["Repository"] = "nginx", ["Tag"] = "stable", ["Size"] = "9 MB" }.ToJsonString()
            }.Concat(PullAndRunListed().Select(starter =>
            {
                var name = PullAndRunListedName(starter.Reference);
                var split = name.LastIndexOf(':');
                return new JsonObject
                {
                    ["ID"] = PullAndRunImageId(starter), ["Repository"] = name[..split],
                    ["Tag"] = name[(split + 1)..], ["Size"] = "2 MB"
                }.ToJsonString();
            })));
    }

    // The images that the executor of the fake session finds: the same as the list, except that one starter changes its ID.
    private IReadOnlyList<OrdinaryNativeImage> PullAndRunNativeImages()
    {
        lock (gate)
            return [.. PullAndRunListed().Select(starter => new OrdinaryNativeImage(
                PullAndRunListedName(starter.Reference),
                starter.Run == PullAndRunRun.ImageChanges
                    ? new string('e', 64)
                    : listingMode
                        ? ListingImageId(PullAndRunListedName(starter.Reference))["sha256:".Length..]
                        : PullAndRunImageId(starter)["sha256:".Length..]))];
    }

    // Call this while holding the gate.
    private IEnumerable<PullAndRunStarter> PullAndRunListed() => pullAndRunStarters.Where(starter =>
        pulledStarters.Contains(starter.Reference) && starter.Pull != PullAndRunPull.NotListed);

    // Exact reads of the registered synthetic owner; its inventories are empty until the synthetic pull succeeds.
    private (string Entry, string Output)? OwnedRead(IReadOnlyList<string> arguments)
    {
        if (arguments.SequenceEqual(ownedNetworkRemoveArguments))
            return ("owned:network-remove", OwnedDeletableNetworkId);
        if (arguments.ToArray() is ["--session", "PodWin", "network", "inspect", "--format", "json", .. var networkIds] &&
            OwnedNetworkInspect(networkIds) is { } networkInspect)
            return ("owned:network-inspect", networkInspect);
        return arguments.ToArray() is ["--session", "PodWin", .. var command] ? command switch
        {
            ["container", "list", "--all", "--no-trunc", "--format", "json"] =>
                ("owned:containers", ownedScenarioMode == NativeSmokeOwnedScenario.LateTermination
                    ? lateTerminationContainers
                    : copyRoot is not null ? CopyContainerList()
                    : containerShellMode ? ShellContainerList()
                    : RunFakeMode ? RunContainerList()
                    : ownedSessionLaunch ? OwnedContainerList() : ownedNetworkContainers),
            ["container", "inspect", "--format", "json", .. var inspectIds] when ownedSessionLaunch &&
                !RunFakeMode && ownedScenarioMode != NativeSmokeOwnedScenario.LateTermination &&
                OwnedContainerInspect(inspectIds) is { } inspected =>
                ("owned:container-inspect", inspected),
            ["container", "inspect", "--format", "json", OwnedNetworkEndpointContainerId] =>
                ("owned:container-inspect", ownedNetworkContainerInspect),
            ["container", "inspect", "--format", "json", .. var shellIds] when containerShellMode &&
                shellIds.Length > 0 && shellIds.All(IsShellContainerId) =>
                ("owned:container-inspect", ShellContainerInspect(shellIds)),
            ["container", "inspect", "--format", "json", .. var ids] when RunFakeMode && ids.Length > 0 &&
                ids.All(id => { lock (gate) return id == OwnedNetworkEndpointContainerId || runRows.ContainsKey(id); }) =>
                ("owned:container-inspect", RunContainerInspect(ids)),
            ["image", "list", "--all", "--no-trunc", "--format", "json"] =>
                ("owned:images", pullAndRunMode ? PullAndRunImageList()
                    : containerRunMode ? RunImageList()
                    : imageTagScenario ? OwnedTagImageList() : OwnedPlainImageList()),
            ["image", "inspect", "--format", "json", var inspectedImage] when imagePickerMode && inspectedImage == PickerAlpineImageId =>
                ("owned:image-inspect", pickerAlpineInspectJson),
            ["network", "list", "--no-trunc", "--format", "json"] => ("owned:networks", OwnedNetworkList()),
            ["volume", "list", "--format", "json"] => ("owned:volumes", volumeListJson),
            ["volume", "inspect", "--format", "json", SmokeVolumeName] => ("owned:volume-inspect", volumeInspectJson),
            _ => null
        } : null;
    }

    // The two networks that every owned session has, then the ones that Create network made, without the one that the
    // list doesn't show yet.
    private string OwnedNetworkList()
    {
        lock (gate)
        {
            var rows = networkRemoved ? ownedNetworkList[..ownedNetworkList.IndexOf('\n')] : ownedNetworkList;
            return createdNetworks.Count == 0
                ? rows
                : rows + "\n" + string.Join('\n', createdNetworks.Where(network => network.Name != laggingNetwork)
                    .Select(network => new JsonObject
                    {
                        ["ID"] = network.Id, ["Name"] = network.Name, ["CreatedAt"] = "2026-01-01 00:00:00 +0000 UTC",
                        ["Driver"] = "bridge", ["Scope"] = "local", ["IPv4"] = "true",
                        ["IPv6"] = network.IPv6 ? "true" : "false", ["Internal"] = network.Internal ? "true" : "false",
                        ["Labels"] = ""
                    }.ToJsonString()));
        }
    }

    // The inspect of each id that the fixture knows, in the order that they were asked for. An id that it doesn't know
    // is refused like any other command.
    private string? OwnedNetworkInspect(string[] ids)
    {
        if (ids.Length == 0)
            return null;
        var parts = new List<string>();
        lock (gate)
            foreach (var id in ids)
            {
                var known = id == OwnedNetworkId
                    ? (ownedSessionLaunch ? OwnedSmokeNetworkInspect() : ownedNetworkInspect)
                    : id == OwnedDeletableNetworkId ? ownedDeletableNetworkInspect
                    : createdNetworks.Find(network => network.Id == id) is { } created
                        ? NetworkInspectJson(created, AttachedEndpoints(created)) : null;
                if (known is null)
                    return null;
                parts.Add(known[1..^1]);
            }
        return $"[{string.Join(',', parts)}]";
    }

    // What wslc prints when a command fails: the message, a line with the bare code name, and a hint. WSL 3.1.0 builds
    // it with MessageErrorCode. Only the label of the second line is localized.
    private static CommandResult WslcFailure(string message, string code) => new(1, "",
        message + "\nError code: " + code + "\n" +
        "If this error was unexpected, please consider searching for existing issues or filing a new issue at https://github.com/microsoft/WSL/issues");

    // Only the argument lists that PodWin sends, in its order: subnet, gateway, internal, IPv6, options, then the name.
    // Anything else is refused like any other command that the fixture doesn't know.
    private static SmokeNetwork? TryParseNetworkCreate(string[] tail)
    {
        string subnet = "", gateway = "";
        bool internalOnly = false, ipv6 = false;
        List<string> options = [];
        var index = 0;
        if (index + 1 < tail.Length && tail[index] == "--subnet")
        {
            subnet = tail[index + 1];
            index += 2;
        }
        if (index + 1 < tail.Length && tail[index] == "--gateway")
        {
            gateway = tail[index + 1];
            index += 2;
        }
        if (index < tail.Length && tail[index] == "--internal")
        {
            internalOnly = true;
            index++;
        }
        if (index < tail.Length && tail[index] == "--ipv6")
        {
            ipv6 = true;
            index++;
        }
        while (index + 1 < tail.Length && tail[index] == "--opt")
        {
            options.Add(tail[index + 1]);
            index += 2;
        }
        if (index != tail.Length - 1 || (gateway.Length > 0 && subnet.Length == 0))
            return null;
        var name = tail[index];
        if (name.Length == 0 || name.StartsWith('-') || name is "bridge" or "host" or "none" or "default")
            return null;
        return new(name, subnet, gateway, internalOnly, ipv6, [.. options]);
    }

    private CommandResult CreateSmokeNetwork(SmokeNetwork network)
    {
        CommandResult result;
        lock (gate)
        {
            if (!ownedRegistered)
                throw new InvalidOperationException("The synthetic owned session is not registered.");
            Interlocked.Increment(ref networkMutations);
            trace.Add("owned:network-create:" + network.Name);
            // Like WSLc, a name that exists is an error, and names differ by their capitals.
            var exists = network.Name == SmokeCreateRaceName || network.Name == "podwin-smoke" ||
                network.Name == "podwin-empty" && !networkRemoved ||
                createdNetworks.Exists(created => created.Name == network.Name);
            if (exists)
                result = WslcFailure($"Network '{network.Name}' already exists.", "ERROR_ALREADY_EXISTS");
            else if (network.Name == SmokeCreateUnknownName)
                result = new(0, "", "");
            else
            {
                createdNetworks.Add(network);
                if (network.Name == SmokeCreateLagName)
                    laggingNetwork = network.Name;
                if (network.Name == SmokeCreateRefreshFailsName)
                    failingRead = "owned:networks";
                result = new(0, network.Name + "\n", "");
            }
        }
        Changed?.Invoke();
        return result;
    }

    internal int CreatedNetworkCount
    {
        get
        {
            lock (gate)
                return createdNetworks.Count;
        }
    }

    private sealed record SmokeNetwork(
        string Name, string Subnet, string Gateway, bool Internal, bool IPv6, string[] Options)
    {
        // A fixed 64-digit ID from the name, so that the IDs of two networks never share their first 12 digits.
        public string Id => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Name)));
    }

    // What WSLc inspects for a network that was created with these options. Like Docker, only a running container has an
    // endpoint, so a stopped container that joined is known to the container only.
    private static string NetworkInspectJson(SmokeNetwork network, IEnumerable<SmokeContainer> endpoints)
    {
        var config = new JsonObject { ["Subnet"] = network.Subnet };
        if (network.Gateway.Length > 0)
            config["Gateway"] = network.Gateway;
        return new JsonArray(new JsonObject
        {
            ["Id"] = network.Id, ["Name"] = network.Name, ["Created"] = "2026-01-01T00:00:00Z", ["Driver"] = "bridge",
            ["Scope"] = "local", ["EnableIPv4"] = true, ["EnableIPv6"] = network.IPv6, ["Internal"] = network.Internal,
            ["Attachable"] = false, ["Ingress"] = false, ["ConfigOnly"] = false,
            ["ConfigFrom"] = new JsonObject { ["Network"] = "" },
            ["IPAM"] = new JsonObject
            {
                ["Driver"] = "default",
                ["Config"] = network.Subnet.Length == 0 ? new JsonArray() : new JsonArray(config),
                ["Options"] = new JsonObject()
            },
            ["Options"] = new JsonObject(network.Options.Select(option => new KeyValuePair<string, JsonNode?>(
                option[..option.IndexOf('=')], option[(option.IndexOf('=') + 1)..]))),
            ["Labels"] = new JsonObject(),
            ["Containers"] = new JsonObject(endpoints.Select(container => new KeyValuePair<string, JsonNode?>(
                container.Id, new JsonObject
                {
                    ["Name"] = container.Name, ["EndpointID"] = "", ["MacAddress"] = "", ["IPv4Address"] = "",
                    ["IPv6Address"] = ""
                }))),
            ["Status"] = new JsonObject()
        }).ToJsonString();
    }

    private sealed record SmokeContainer(
        string Id, string Name, string State, string Mode, string[] Networks, string[] Ports);

    // Each port as host address, host port and container port, divided by a bar.
    private static readonly SmokeContainer[] attachContainers =
    [
        new(SmokeAttachWebId, SmokeAttachWebName, "running", "bridge", ["bridge"], ["127.0.0.1|8081|80/tcp"]),
        new(new string('7', 64), SmokeAttachStoppedName, "exited", "bridge", ["bridge"], []),
        new(new string('e', 64), SmokeAttachHostName, "running", "host", ["host"], []),
        new(new string('1', 64), SmokeAttachFailsName, "running", "bridge", ["bridge"], []),
        new(new string('2', 64), SmokeAttachUnknownName, "running", "bridge", ["bridge"], []),
        new(new string('3', 64), SmokeAttachLagName, "running", "bridge", ["bridge"], []),
        new(new string('4', 64), SmokeAttachRefreshFailsName, "running", "bridge", ["bridge"], [])
    ];

    // The container that the owned fixture always holds. It was made on podwin-smoke, so its mode is that network, and it
    // is running there. Like every other container it can leave that network again.
    private static readonly SmokeContainer endpointContainer =
        new(OwnedNetworkEndpointContainerId, "smoke-endpoint", "running", PodwinSmokeName, [PodwinSmokeName], []);

    private static SmokeContainer? AttachContainer(string id) =>
        id == endpointContainer.Id ? endpointContainer : Array.Find(attachContainers, container => container.Id == id);

    // Call this while holding the gate. The networks that a container is on, whatever the list shows right now.
    private HashSet<string> CurrentNetworks(SmokeContainer container)
    {
        if (!containerNetworks.TryGetValue(container.Id, out var networks))
            containerNetworks[container.Id] = networks = [.. container.Networks];
        return networks;
    }

    // Call this while holding the gate. The networks that a container is on now, as the fixture shows them.
    private HashSet<string> NetworksOf(SmokeContainer container) =>
        container.Id == laggingContainer ? [.. laggingNetworks] : [.. CurrentNetworks(container)];

    // The containers that a network lists: the running ones that are on it.
    private SmokeContainer[] AttachedEndpoints(string networkName)
    {
        lock (gate)
            return [.. attachContainers.Prepend(endpointContainer).Where(container => container.State == "running" &&
                NetworksOf(container).Contains(networkName))];
    }

    private SmokeContainer[] AttachedEndpoints(SmokeNetwork network) => AttachedEndpoints(network.Name);

    // Like Docker, only a running container has an endpoint. podwin-smoke also lists an endpoint whose container the
    // session doesn't hold, so its endpoint list can name a container that the container list doesn't.
    private string OwnedSmokeNetworkInspect()
    {
        var network = JsonNode.Parse(ownedNetworkInspect)!.AsArray()[0]!.DeepClone();
        var fixture = network["Containers"]!.AsObject();
        var endpoints = new JsonObject();
        foreach (var container in AttachedEndpoints(PodwinSmokeName))
            endpoints[container.Id] = fixture[container.Id]?.DeepClone() ?? new JsonObject
            {
                ["Name"] = container.Name, ["EndpointID"] = "", ["MacAddress"] = "", ["IPv4Address"] = "",
                ["IPv6Address"] = ""
            };
        endpoints[OwnedNetworkMissingContainerId] = fixture[OwnedNetworkMissingContainerId]!.DeepClone();
        network["Containers"] = endpoints;
        return new JsonArray(network).ToJsonString();
    }

    private string OwnedContainerList()
    {
        lock (gate)
            return string.Join('\n', new[] { ownedNetworkContainers }.Concat(attachContainers.Select(container =>
                new JsonObject
                {
                    ["ID"] = container.Id, ["Names"] = container.Name, ["Image"] = "smoke:latest",
                    ["State"] = container.State, ["Status"] = container.State, ["Ports"] = ""
                }.ToJsonString())));
    }

    // The inspect of each container that the fixture knows, in the order that they were asked for. An ID that it doesn't
    // know is refused like any other command.
    private string? OwnedContainerInspect(string[] ids)
    {
        if (ids.Length == 0)
            return null;
        var parts = new List<string>();
        lock (gate)
            foreach (var id in ids)
            {
                if (AttachContainer(id) is not { } container)
                    return null;
                var node = JsonNode.Parse(ownedNetworkContainerInspect)!.AsArray()[0]!.DeepClone();
                node["Id"] = container.Id;
                node["Name"] = "/" + container.Name;
                node["State"]!["Status"] = container.State;
                node["State"]!["Running"] = container.State == "running";
                node["State"]!["ExitCode"] = container.State == "exited" ? 3 : 0;
                node["HostConfig"]!["NetworkMode"] = container.Mode;
                node["Ports"] = new JsonObject(container.Ports.Select(port =>
                {
                    var fields = port.Split('|');
                    return new KeyValuePair<string, JsonNode?>(fields[2], new JsonArray(new JsonObject
                    {
                        ["HostIp"] = fields[0], ["HostPort"] = fields[1]
                    }));
                }));
                node["NetworkSettings"]!["Networks"] = new JsonObject(NetworksOf(container).Order(StringComparer.Ordinal)
                    .Select(name => new KeyValuePair<string, JsonNode?>(name, new JsonObject
                    {
                        ["IPAddress"] = "", ["Gateway"] = "", ["MacAddress"] = "", ["IPPrefixLen"] = 0,
                        ["Aliases"] = new JsonArray(), ["Links"] = new JsonArray(), ["DriverOpts"] = new JsonObject()
                    })));
                parts.Add(node.ToJsonString());
            }
        return $"[{string.Join(',', parts)}]";
    }

    private sealed record SmokeAttachment(bool Connect, string Alias, string NetworkId, string ContainerId);

    // Only the argument lists that PodWin sends: an optional alias for a connect, then the network, then the container.
    private static SmokeAttachment? TryParseAttachment(bool connect, string[] tail)
    {
        var alias = "";
        var index = 0;
        if (connect && tail.Length >= 2 && tail[0] == "--network-alias")
        {
            alias = tail[1];
            index = 2;
            if (NetworkAlias.Check(alias) is not null || alias.Length == 0)
                return null;
        }

        return tail.Length - index == 2 && NetworkAttachments.IsFullId(tail[index]) &&
            NetworkAttachments.IsFullId(tail[index + 1])
            ? new(connect, alias, tail[index], tail[index + 1])
            : null;
    }

    private CommandResult ChangeSmokeAttachment(SmokeAttachment change)
    {
        CommandResult result;
        lock (gate)
        {
            if (!ownedRegistered)
                throw new InvalidOperationException("The synthetic owned session is not registered.");
            // A network that the run created, or podwin-smoke, which the owned session always has.
            var networkName = createdNetworks.Find(item => item.Id == change.NetworkId)?.Name ??
                (change.NetworkId == OwnedNetworkId ? PodwinSmokeName : null) ??
                throw new InvalidOperationException("The fixture refused a network that it does not know.");
            var container = AttachContainer(change.ContainerId) ??
                throw new InvalidOperationException("The fixture refused a container that it does not know.");
            Interlocked.Increment(ref networkMutations);
            trace.Add($"owned:network-{(change.Connect ? "connect" : "disconnect")}:{networkName}:{container.Name}");
            var networks = CurrentNetworks(container);
            var isOn = networks.Contains(networkName);
            // Docker refuses a second connect and a disconnect of a container that isn't on the network.
            if (!NetworkAttachments.UsesOwnNetwork(container.Mode) || change.Connect == isOn)
                result = WslcFailure("The parameter is incorrect.", "E_INVALIDARG");
            else if (change.Connect && container.Name == SmokeAttachFailsName)
                result = WslcFailure("Unspecified error", "E_FAIL");
            else if (change.Connect && container.Name == SmokeAttachUnknownName)
                result = new(0, "unexpected output\n", "");
            else
            {
                var before = networks.ToHashSet(StringComparer.Ordinal);
                // Only the entry of the network changes. The mode that the container was made with stays.
                if (change.Connect)
                    networks.Add(networkName);
                else
                    networks.Remove(networkName);
                if (container.Name == SmokeAttachLagName)
                    (laggingContainer, laggingNetworks) = (container.Id, before);
                if (container.Name == SmokeAttachRefreshFailsName)
                    failingRead = "owned:networks";
                result = new(0, "", "");
            }
        }
        Changed?.Invoke();
        return result;
    }

    // Call this while holding the gate.
    private bool TakeReadFailure(string entry)
    {
        if (failingRead != entry)
            return false;
        failingRead = null;
        return true;
    }

    // The switch journey reads the PodWin session twice before the person asks again: the check, then the connection.
    // The second read fails once, so the old connection is already closed when the connection to the PodWin session
    // fails. Call this while holding the gate.
    private bool SessionSwitchConnectReadFails(string entry) =>
        sessionSwitchConnectFailureMode && entry == "owned:containers" && ++ownedContainerReads == 2;

    private void Record(string entry)
    {
        lock (gate)
            trace.Add(entry);
        Changed?.Invoke();
    }

    private string VolumeListRows(bool removed, string? lagging)
    {
        var rows = removed ? largeVolumeListJson[(largeVolumeListJson.IndexOf('\n') + 1)..] : largeVolumeListJson;
        (string Name, string Driver)[] created;
        lock (gate)
            created = [.. createdVolumes.Where(volume => volume.Name != lagging)];
        // WSLc lists the driver that the volume was made with, and the scope local.
        return created.Length == 0
            ? rows
            : rows + "\n" + string.Join('\n', created.Select(volume => FormattableString.Invariant(
                $$"""{"Availability":"N/A","Driver":"{{volume.Driver}}","Group":"N/A","Labels":"","Links":"N/A","Mountpoint":"/synthetic/volumes/{{volume.Name}}","Name":"{{volume.Name}}","Scope":"local","Size":"N/A","Status":"N/A"}""")));
    }

    // Only the argument lists that PodWin sends: a guest volume has its name alone, a VHD volume has a size in bytes.
    // Anything else is refused like any other command that the fixture doesn't know.
    private static bool TryParseVolumeCreate(string driver, string[] tail) => driver switch
    {
        "guest" => tail is [_],
        "vhd" => tail is ["--opt", var option, _] &&
            option.StartsWith("SizeBytes=", StringComparison.Ordinal) &&
            long.TryParse(option["SizeBytes=".Length..], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var bytes) && bytes > 0,
        _ => false
    };

    private CommandResult CreateSmokeVolume(string name, string driver)
    {
        Interlocked.Increment(ref volumeMutations);
        CommandResult result;
        lock (gate)
        {
            trace.Add("volume-create:" + name);
            // Like WSLc, a name that exists is an error. The base rows all start with the name of the first one.
            var exists = name == SmokeCreateRaceName ||
                name.StartsWith(SmokeVolumeName, StringComparison.OrdinalIgnoreCase) ||
                createdVolumes.Exists(volume => string.Equals(volume.Name, name, StringComparison.OrdinalIgnoreCase));
            if (exists)
                result = WslcFailure("Cannot create a file when that file already exists.", "ERROR_ALREADY_EXISTS");
            else if (name == SmokeCreateUnknownName)
                result = new(0, "", "");
            else
            {
                createdVolumes.Add((name, driver));
                if (name == SmokeCreateLagName)
                    laggingVolume = name;
                if (name == SmokeCreateRefreshFailsName)
                    failingRead = "volumes";
                result = new(0, name + "\n", "");
            }
        }
        Changed?.Invoke();
        return result;
    }

    private string OwnedTagImageList()
    {
        lock (gate)
        {
            var includeStale = imageTagStaleInventory;
            imageTagStaleInventory = false;
            var rows = new List<string>
            {
                $$"""{"ID":"{{SmokeImageId}}","Repository":"smoke","Tag":"latest","Size":"1 MB"}""",
                $$"""{"ID":"{{SmokeImageId}}","Repository":"example.invalid/podwin/existing","Tag":"fixture","Size":"1 MB"}""",
                $$"""{"ID":"sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","Repository":"example.invalid/podwin/collision","Tag":"fixture","Size":"1 MB"}""",
                $$"""{"ID":"{{TagHeldHubImageId}}","Repository":"held","Tag":"hub","Size":"1 MB"}"""
            };
            foreach (var reference in ownedTagReferences.Order(StringComparer.Ordinal))
                if (reference != TagExistingReference)
                {
                    var separator = reference.LastIndexOf(':');
                    rows.Add($$"""{"ID":"{{SmokeImageId}}","Repository":"{{reference[..separator]}}","Tag":"{{reference[(separator + 1)..]}}","Size":"1 MB"}""");
                }
            if (includeStale)
                rows.Add("""{"ID":"sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","Repository":"smoke","Tag":"changed","Size":"1 MB"}""");
            return string.Join('\n', rows);
        }
    }

    internal void RecordDetailsClosed() => Record("details:closed");

    // A lookup that the Pull image dialog asked of a registry fake, so the harness can prove that nothing asked before the
    // person allowed it. The fakes build the whole entry.
    internal void RecordLookup(string entry) => Record(entry);

    internal void RecordVolumeDetailsClosed() => Record("volume-details:closed");
    // The reads of one tag, counted from the first: the one before the plan, the two before the tag goes out, and the one that
    // checks the result. The stale list shows at the first read of the service, and the failed read is the one after the tag.
    internal void BeforeImageTagInventoryRead(int readNumber, string targetReference)
    {
        lock (gate)
        {
            if (targetReference == TagStaleReference && readNumber == 2)
            {
                imageTagStaleInventory = true;
                trace.Add("owned:image-tag-stale");
            }
            if (targetReference == TagUncertainReference && readNumber >= 4)
                throw new IOException("Synthetic image-tag refresh failure.");
        }
    }

    internal Task<ImageMutationPortResult> TagOwnedImageAsync(
        string exactImageId, string targetReference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The review names a name the way WSLc lists it, and exactly that is sent. A name in another spelling means that
        // something sent what was not reviewed, and the fake does not turn it into the listed name for the caller.
        if (ImageReferenceName.Listed(targetReference) != targetReference)
            throw new InvalidOperationException("Native smoke received a name that is not written the way WSLc lists it.");
        lock (gate)
        {
            if (!imageTagScenario || !ownedRegistered || exactImageId != SmokeImageId)
                throw new InvalidOperationException("Native smoke cannot tag this owner or image.");
            imageTagMutations++;
            trace.Add("owned:image-tag");
            if (targetReference is TagAliasReference or TagFreeHubName)
                ownedTagReferences.Add(targetReference);
        }
        Changed?.Invoke();
        return Task.FromResult(new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
    }

    internal void RecordRetainedSandboxMutation(string action, Guid id)
    {
        if (!retainedSandboxStorage || action is not ("acquire" or "delete") ||
            id != RetainedSandboxStorageA && id != RetainedSandboxStorageB &&
            id != RetainedSandboxStorageF && id != RetainedSandboxStorageH)
            throw new InvalidOperationException("Native smoke retained sandbox mutation is scenario-gated.");
        Record($"retained:{action}:{id:N}");
    }

    // Only the storage scenario records its measurements, so that no other scenario's exact trace changes.
    internal int RecordStorageMeasure()
    {
        if (!storageInsights)
            return 0;
        var number = Interlocked.Increment(ref storageMeasures);
        Record("storage:measure");
        return number;
    }

    // The storage scenario compacts fake disks. The call is traced with its target, and the fake knows which call it is.
    internal int RecordDiskCompaction(DiskCompactionTarget target)
    {
        if (!storageInsights)
            throw new InvalidOperationException("Native smoke disk compaction is scenario-gated.");
        var number = Interlocked.Increment(ref diskCompactions);
        Record(target.Kind == DiskCompactionTargetKind.Session ? "compact:session" : $"compact:{target.SandboxId:N}");
        return number;
    }

    // The destinations scenario opens on two fake rows: an exact host, then a wildcard. The saved choice is Package
    // Registries Only from an older list, so that Settings opens with the notice that the list changed.
    private static AppSettings SeededDestinationsSettings()
    {
        var defaults = AgentSandboxSettings.DisabledDefaults;
        return new(AgentSandboxes: new AgentSandboxSettings(
            defaults.Enabled, new NetworkPolicy(["pypi.org", "*.githubusercontent.com"]),
            defaults.Limits, defaults.CpuCount, defaults.MemorySizeInMB,
            new SandboxDestinationSelection(SandboxDestinationPresets.PackageRegistriesName, 1)));
    }

    public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SettingsLoadResult(settings));
    }

    private sealed class SmokeLogSource(bool naturalEnd, bool stdoutOnly = false) : IContainerLogSource
    {
        public async IAsyncEnumerable<LogChunk> ReadAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new(
                LogOutput.StandardOutput,
                Encoding.UTF8.GetBytes(SmokeLogStdout + Environment.NewLine));
            if (!stdoutOnly)
                yield return new(
                    LogOutput.StandardError,
                    Encoding.UTF8.GetBytes(SmokeLogStderr + Environment.NewLine));
            if (!naturalEnd)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            else
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var previousDestinations =
            this.settings.AgentSandboxes?.NetworkPolicy.AllowedHosts ?? [];
        var nextDestinations = settings.AgentSandboxes?.NetworkPolicy.AllowedHosts ?? [];
        bool changed = false;
        lock (gate)
        {
            this.settings = settings;
            if (sandboxDestinationsMode)
            {
                if (!nextDestinations.SequenceEqual(previousDestinations, StringComparer.Ordinal))
                {
                    trace.Add($"settings:destinations:{nextDestinations.Length}");
                    changed = true;
                }
            }
        }
        if (changed)
            Changed?.Invoke();
        return Task.CompletedTask;
    }

    // The owned scenarios hold one in-memory lease and owner for the shipped request; nothing touches the host. The
    // fake keeps what real storage keeps. While its lease is held, the kept-session folder is locked and no read can
    // answer. A lease that never became ready leaves a folder that PodWin can't reuse once the lease is released.
    public ISessionStorageLease CreateNew(SessionCreationRequest request)
    {
        AdvanceOwned(request, null, 1, "storage:create", "Native smoke cannot create storage.");
        lock (gate)
        {
            ownedLeaseHeld = true;
            ownedFolderKept = true;
            ownedFolderReady = false;
        }
        return new OwnedLease(this);
    }

    public ISessionStorageLease OpenExisting(SessionCreationRequest request) =>
        throw new NotSupportedException("Native smoke cannot reopen storage.");

    public SessionCreationRequest? ReadRetainedSessionRequest()
    {
        lock (gate)
        {
            // Real storage can't open the ownership record while PodWin holds it.
            if (ownedLeaseHeld)
                throw new IOException("The kept-session folder is locked by this process.");
            if (ownedFolderKept)
                return OwnedRequest;
        }
        return retainedReusable ? OwnedRequest : null;
    }

    // Mirrors real storage: None when nothing is retained, Reusable only for the retained owned request, Unknown while
    // PodWin itself holds the folder, and Unusable for a folder that never became ready; never opens anything.
    public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request)
    {
        lock (gate)
        {
            if (ownedLeaseHeld)
                return RetainedSessionProbeResult.Unknown;
            if (ownedFolderKept)
                return ownedFolderReady && request == OwnedRequest
                    ? RetainedSessionProbeResult.Reusable
                    : RetainedSessionProbeResult.Unusable;
        }
        return !retainedReusable
            ? RetainedSessionProbeResult.None
            : request == OwnedRequest
                ? RetainedSessionProbeResult.Reusable
                // An existing root with a request mismatch fails ownership validation.
                : RetainedSessionProbeResult.Unusable;
    }

    public ISessionOwner Create(SessionCreationRequest request, string storagePath)
    {
        AdvanceOwned(request, storagePath, 2, "owner:create", "Native smoke cannot create an SDK owner.");
        var owner = new OwnedOwner(this);
        notifyOwnedTerminated = owner.NotifyTerminated;
        return owner;
    }

    private void AdvanceOwned(SessionCreationRequest request, string? storagePath, int stage, string entry, string refusal)
    {
        if (ownedScenarioMode == NativeSmokeOwnedScenario.Refuse)
            throw new NotSupportedException(refusal);
        lock (gate)
        {
            if (request != OwnedRequest || ownedStage != stage - 1 || stage == 2 && storagePath != OwnedStoragePath)
                throw new InvalidOperationException("Native smoke accepts one owner for the shipped request and its lease.");
            ownedStage = stage;
            trace.Add(entry);
        }
        Changed?.Invoke();
    }

    private void SetOwnedRegistration(bool start)
    {
        var fail = start && ownedScenarioMode == NativeSmokeOwnedScenario.StartFails;
        lock (gate)
        {
            if (start == ownedRegistered)
                throw new InvalidOperationException("The synthetic owned session is already in that state.");
            ownedRegistered = start && !fail;
            trace.Add(!start ? "owner:terminate" : fail ? "owner:start-fail" : "owner:start");
        }
        Changed?.Invoke();
        if (fail)
            throw new InvalidOperationException("Synthetic owner start failure.");
    }

    private void LoseOwnedSession()
    {
        SetOwnedRegistration(false);
        notifyOwnedTerminated?.Invoke();
    }

    private sealed class OwnedLease(NativeSmokeRuntime fixture) : ISessionStorageLease
    {
        public string StoragePath => OwnedStoragePath;
        public RuntimeSession? ExpectedSession { get; private set; }

        public void MarkReady(RuntimeSession session)
        {
            ExpectedSession = session;
            lock (fixture.gate)
                fixture.ownedFolderReady = true;
            fixture.Record(FormattableString.Invariant($"storage:ready:{session.Id}"));
        }

        public void Rebind(RuntimeSession session)
        {
            ExpectedSession = session;
            fixture.Record(FormattableString.Invariant($"storage:rebind:{session.Id}"));
        }

        public void Dispose()
        {
            lock (fixture.gate)
                fixture.ownedLeaseHeld = false;
            fixture.Record("storage:release");
        }
    }

    private async Task<ImageLoadNativeResult> LoadSyntheticImageAsync(string stagedPath, CancellationToken cancellationToken)
    {
        Record("owned:image-load");
        if (stagedPath.EndsWith(ImageLoadFailName, StringComparison.Ordinal))
        {
            Record("owned:image-load-fail");
            return ImageLoadNativeResult.Failed(unchecked((int)0x80004005));
        }
        if (stagedPath.EndsWith(ImageLoadCancelName, StringComparison.Ordinal))
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Record("owned:image-load-cancel");
                return ImageLoadNativeResult.Canceled(unchecked((int)0x800704C7));
            }
        }
        if (stagedPath.EndsWith(ImageLoadReadFailName, StringComparison.Ordinal))
        {
            // The native load succeeds; the inventory read that follows it fails once.
            lock (gate)
                failingRead = "owned:images";
            return ImageLoadNativeResult.Succeeded();
        }
        lock (gate)
            ownedImagePulled = true;
        Changed?.Invoke();
        return ImageLoadNativeResult.Succeeded();
    }

    internal const string ImageLoadOkName = "smoke-load-ok.tar";
    internal const string ImageLoadFailName = "smoke-load-fail.tar";
    internal const string ImageLoadCancelName = "smoke-load-cancel.tar";
    internal const string ImageLoadReadFailName = "smoke-load-readfail.tar";
    internal const string ImageLoadRefusedName = "smoke-load-refused.tar";
    internal const string ImageLoadOtherArchitectureName = "smoke-load-arm64.tar";
    internal const string ImageLoadLowDiskName = "smoke-load-lowdisk.tar";
    internal const string ImageLoadSlowName = "smoke-load-slow.tar";
    internal const string ImageLoadTaggedName = "smoke-load-tagged.tar";

    // Never shows a real picker or touches disk: each pick yields the next synthetic archive name.
    internal static IImageArchivePicker CreateImageArchivePicker() => new ImageLoadPicker();

    internal IImageLoadStaging CreateImageLoadStaging() => new ImageLoadStagingFake(this);

    private sealed class ImageLoadPicker : IImageArchivePicker
    {
        // Journey order. The dialog is declined before anything is read, then checked and canceled at the facts. A refused archive
        // offers Choose another file, which asks for the next name, an archive of another architecture and one that does not fit
        // on the drive. The slow one is stopped and then checked again. Then the loads: failure, cancellation, success, an archive
        // with a tag that the list already has, and a success whose follow-up read fails.
        private static readonly string[] names =
        [
            ImageLoadOkName, ImageLoadOkName, ImageLoadRefusedName, ImageLoadOtherArchitectureName, ImageLoadLowDiskName,
            ImageLoadSlowName, ImageLoadFailName, ImageLoadCancelName, ImageLoadOkName, ImageLoadTaggedName,
            ImageLoadReadFailName
        ];
        private int next;

        public Task<ImageArchivePick?> PickAsync(CancellationToken cancellationToken) =>
            Task.FromResult<ImageArchivePick?>(
                new("smoke://picked/" + names[next++ % names.Length], names[(next - 1) % names.Length], 1024 * 1024));
    }

    private sealed class ImageLoadStagingFake(NativeSmokeRuntime fixture) : IImageLoadStaging
    {
        private int slowChecks;

        public async Task<ImageArchiveCheckResult> CheckAsync(ImageLoadRequest request,
            IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken)
        {
            fixture.Record("owned:image-check");
            if (request.FileName == ImageLoadRefusedName)
            {
                progress?.Report(new(request.Length, request.Length));
                return new(ArchiveStageFailure.UnsupportedFormat, Refusal: new(ImageArchiveRefusal.SeveralImages));
            }
            // The first check of the slow archive ends only when the person stops it, so that Stop can be pressed in the middle.
            if (request.FileName == ImageLoadSlowName && Interlocked.Increment(ref slowChecks) == 1)
            {
                progress?.Report(new(request.Length / 4, request.Length));
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    fixture.Record("owned:image-check-stop");
                    throw;
                }
            }
            progress?.Report(new(request.Length, request.Length));
            return new(ArchiveStageFailure.None, new CheckFake(request, fixture));
        }

        // The synthetic session has no data folder on a disk, and the fake never writes one: the drives have room, except for the
        // archive that is made not to fit.
        public Task<ImageLoadDiskSpace> MeasureDiskSpaceAsync(IImageArchiveCheck check, string sessionDataFolder,
            CancellationToken cancellationToken)
        {
            fixture.Record("owned:image-space");
            var free = check.Request.FileName == ImageLoadLowDiskName ? 1024L * 1024 * 1024 : long.MaxValue / 4;
            return Task.FromResult(ImageLoadDiskSpace.Calculate(
                check.Facts.UnpackedBytes, new(@"C:\", free), new(@"C:\", free)));
        }

        public Task<ImageLoadStageResult> StageAsync(IImageArchiveCheck check, ImageLoadDiskSpace diskSpace,
            IProgress<ArchiveCopyProgress>? progress, CancellationToken cancellationToken)
        {
            fixture.Record("owned:image-stage");
            progress?.Report(new(check.Request.Length, check.Request.Length));
            progress?.Report(new(check.Request.Length, check.Request.Length, ReadingBack: true));
            return Task.FromResult(new ImageLoadStageResult(
                ArchiveStageFailure.None, new StagedFake("smoke://staged/" + check.Request.FileName, fixture)));
        }
    }

    // A synthetic archive with one image. It never touches a disk, and it says when it was let go of.
    private sealed class CheckFake(ImageLoadRequest request, NativeSmokeRuntime fixture) : IImageArchiveCheck
    {
        private int released;

        public ImageLoadRequest Request => request;

        public ImageArchiveFacts Facts { get; } = request.FileName switch
        {
            ImageLoadOtherArchitectureName => new(
                ImageArchiveFormat.DockerBlobs, ImageArchiveCompression.Archive | ImageArchiveCompression.Layers,
                ["smoke/other:latest"], "linux", "arm64", "v8", ArchitectureSupport.NotSupported, 3,
                request.Length, request.Length),
            ImageLoadTaggedName => new(
                ImageArchiveFormat.OciLayout, ImageArchiveCompression.None, [OwnedPullReference], "linux", "amd64", null,
                ArchitectureSupport.Supported, 2, request.Length, request.Length),
            _ => new(
                ImageArchiveFormat.Flat, ImageArchiveCompression.None, ["smoke/example:latest"], "linux", "amd64", null,
                ArchitectureSupport.Supported, 1, request.Length, request.Length)
        };

        public void Dispose() =>
            fixture.Record(Interlocked.Exchange(ref released, 1) == 0 ? "owned:image-check-release" : "owned:image-check-released-twice");
    }

    private sealed class StagedFake(string path, NativeSmokeRuntime fixture) : IStagedArchive
    {
        public string Path => path;
        public ArchiveCleanupResult CleanupResult { get; private set; } = new(ArchiveCleanupState.NotNeeded);

        public ArchiveCleanupResult Cleanup()
        {
            fixture.Record("owned:image-load-cleanup");
            return CleanupResult = new(ArchiveCleanupState.Succeeded);
        }

        public void Dispose()
        {
        }
    }

    private void PullOwnedImage(ImagePullRequest request, IProgress<ImagePullProgress> progress)
    {
        if (request != new ImagePullRequest(OwnedPullReference))
            throw new InvalidOperationException("Native smoke accepts one synthetic pull reference.");
        lock (gate)
        {
            if (!ownedRegistered || ownedImagePulled)
                throw new InvalidOperationException("The synthetic owner cannot pull in its current state.");
            ownedImagePulled = true;
            trace.Add("owned:image-pull");
        }
        progress.Report(new(ImagePullStage.Downloading, 1024, 2048));
        progress.Report(new(ImagePullStage.Complete, 2048, 2048));
        Changed?.Invoke();
    }

    private sealed class OwnedOwner(NativeSmokeRuntime fixture) : ISessionOwner, IImagePullOwner, IContainerRunOwner, IImageLoadOwner
    {
        public Task<ImageLoadNativeResult> LoadImageAsync(string stagedPath,
            IProgress<ImagePullProgress> progress, Func<bool> stillCurrent, CancellationToken cancellationToken) =>
            stillCurrent() ? fixture.LoadSyntheticImageAsync(stagedPath, cancellationToken)
                : Task.FromResult(ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Refused));

        public Task<OrdinaryContainerRunResult> RunContainerAsync(
            OrdinaryContainerRunPlan plan, CancellationToken cancellationToken) =>
            fixture.RunSyntheticContainerAsync(plan, cancellationToken);

        public event Action? Terminated;
        public void NotifyTerminated() => Terminated?.Invoke();
        public void Start() => fixture.SetOwnedRegistration(true);

        public async Task PullImageAsync(ImagePullRequest request, IProgress<ImagePullProgress> progress,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The starters of the pull-and-run scenario each end in their own way, and nothing else is accepted.
            if (fixture.pullAndRunMode)
            {
                fixture.PullStarter(request, progress);
                return;
            }
            // Failing and cancellable references never mutate fixture state.
            if (request == new ImagePullRequest(FailingPullReference))
            {
                progress.Report(new(ImagePullStage.Downloading, 1024, 2048));
                fixture.Record("owned:image-pull-fail");
                throw new ImagePullException(unchecked((int)0x80070057));
            }
            if (request == new ImagePullRequest(CancelablePullReference))
            {
                progress.Report(new(ImagePullStage.Downloading, 1024, 2048));
                try { await Task.Delay(Timeout.Infinite, cancellationToken); }
                catch (OperationCanceledException)
                {
                    fixture.Record("owned:image-pull-cancel");
                    throw;
                }
            }

            // The native pull succeeds; the inventory read that follows it fails once.
            if (request == new ImagePullRequest(RefreshFailedPullReference))
            {
                lock (fixture.gate)
                    fixture.failingRead = "owned:images";
                fixture.Record("owned:image-pull");
                return;
            }

            fixture.PullOwnedImage(request, progress);
        }

        public void Terminate()
        {
            fixture.SetOwnedRegistration(false);
            if (fixture.ownedScenarioMode == NativeSmokeOwnedScenario.LateTermination)
            {
                _ = Task.Run(async () =>
                {
                    if (fixture.lateTerminationGate is not null)
                        await fixture.lateTerminationGate.Task.ConfigureAwait(false);
                    else
                        await Task.Delay(fixture.lateTerminationDelay).ConfigureAwait(false);
                    Terminated?.Invoke();
                });
                return;
            }
            Terminated?.Invoke();
        }

        public void Dispose() => fixture.Record("owner:release");
    }
}

internal sealed class NativeSmokeImageMutationPort(
    ICommandRunner runner,
    RuntimeSession session,
    string targetReference) : IImageMutationPort
{
    private readonly WslcClient client = new(runner);
    private readonly NativeSmokeRuntime runtime = runner as NativeSmokeRuntime
        ?? throw new ArgumentException("Native smoke requires its in-memory runtime.", nameof(runner));
    private int reads;

    public async Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
    {
        runtime.BeforeImageTagInventoryRead(
            Interlocked.Increment(ref reads), targetReference);
        return await client.ReadInventoryAsync(session, cancellationToken);
    }

    public Task<ImageMutationPortResult> RemoveImageAsync(
        string exactImageId, bool force, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId, string targetReference, CancellationToken cancellationToken) =>
        runtime.TagOwnedImageAsync(
            exactImageId, targetReference, cancellationToken);
}
