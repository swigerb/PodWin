using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PodWin.Core;
using PodWin.Presentation.Logging;

namespace PodWin.Presentation;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly WslcClient client;
    private readonly ILogger<MainViewModel> logger;
    private readonly IRuntimePrerequisites prerequisites;
    private readonly IUiStrings strings;
    private readonly NativeRuntimeObserver? nativeRuntimeObserver;
    private readonly Func<int?>? readWindowsBuild;

    public MainViewModel(WslcClient client, ILogger<MainViewModel> logger, IUiStrings strings,
        IRuntimePrerequisites prerequisites, INetworkReader? networkReader = null,
        NativeRuntimeObserver? nativeRuntimeObserver = null, Func<int?>? readWindowsBuild = null,
        ImagePickerServices? imagePicker = null, ManagedPolicy? managedPolicy = null)
    {
        this.nativeRuntimeObserver = nativeRuntimeObserver;
        this.readWindowsBuild = readWindowsBuild;
        this.client = client;
        this.logger = logger;
        this.prerequisites = prerequisites;
        this.strings = strings;
        // A caller with no registry to read gets a policy in which nothing is set. It never reads the real one.
        Policy = managedPolicy ?? new ManagedPolicy(ManagedPolicy.NothingSet);
        Discovery = DiscoveryNotice.Initial(strings);
        Containers = new ContainersViewModel(strings);
        Images = new ImagesViewModel(strings, Containers, picker: imagePicker);
        Compose = new ComposeViewModel(strings);
        Networks = new NetworksViewModel(strings, networkReader,
            () => Containers.InventoryState != ContainerInventoryState.Unknown);
        EnvironmentPage = new EnvironmentViewModel(strings, new ManagedPolicyViewModel(strings, Policy));
        ManagedSetup = new ManagedSetupNotice(Policy, strings);
        Volumes = new VolumesViewModel(strings);
    }

    public ContainersViewModel Containers { get; }
    public ImagesViewModel Images { get; }
    public VolumesViewModel Volumes { get; }
    public NetworksViewModel Networks { get; }
    public ComposeViewModel Compose { get; }
    public EnvironmentViewModel EnvironmentPage { get; }

    /// <summary>The organization's WSL policy. Discovery reads it, and so does the Environment page.</summary>
    public ManagedPolicy Policy { get; }

    /// <summary>What the setup card says first when containers are blocked.</summary>
    public ManagedSetupNotice ManagedSetup { get; }
    public NativeRuntimeObservationState NativeRuntime { get; } = new();

    /// <summary>Not wired to discovery yet; an unconfigured observer leaves the version unobserved.</summary>
    public Task<NativeRuntimeObservationOutcome> ObserveNativeRuntimeAsync(CancellationToken cancellationToken) =>
        nativeRuntimeObserver is null
            ? Task.FromResult(new NativeRuntimeObservationOutcome(
                NativeRuntimeObservationStatus.NotAttempted, NativeRuntime.Generation))
            : nativeRuntimeObserver.ObserveAsync(Environment, NativeRuntime.Generation, cancellationToken);

    [ObservableProperty]
    public partial RuntimeAvailability RuntimeAvailability { get; set; }

    partial void OnRuntimeAvailabilityChanged(RuntimeAvailability value)
    {
        Containers.RuntimeAvailability = value;
        Images.RuntimeAvailability = value;
        Volumes.RuntimeAvailability = value;
        Networks.RuntimeAvailability = value;
        Compose.RuntimeAvailability = value;
    }

    [ObservableProperty]
    public partial RuntimeEnvironment? Environment { get; set; }

    [ObservableProperty]
    public partial DiscoveryNotice Discovery { get; private set; }

    [ObservableProperty]
    public partial bool IsRuntimeVersionNoticeOpen { get; set; }

    [ObservableProperty]
    public partial string RuntimeVersionNoticeMessage { get; private set; } = "";

    public void SetDiscoveryNotice(DiscoveryNotice notice) => Discovery = notice;

    /// <summary>
    /// The page whose own lines already say the list read that the footer reports, or null when the footer is the only
    /// voice for it.
    /// </summary>
    public IPageVoices? PageThatSpeaksForFooter(NavigationDestination current) => current switch
    {
        NavigationDestination.Containers => Containers,
        NavigationDestination.Images => Images,
        _ => null
    };

    [RelayCommand(FlowExceptionsToTaskScheduler = true)]
    private async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        Environment = null;
        IsRuntimeVersionNoticeOpen = false;
        RuntimeVersionNoticeMessage = "";
        Discovery = DiscoveryNotice.Checking(strings);
        // Checking again is how a person finds out that the administrator changed the policy, so it reads the policy again.
        // It also asks WSLc again, so the last answer of WSLc no longer counts until WSLc answers below.
        Policy.Refresh();
        Policy.ForgetAnswer();
        try
        {
            (await prerequisites.CheckAsync(RuntimeOperation.Discover, cancellationToken)).EnsureReady();
            var discovered = await client.DiscoverAsync(cancellationToken);
            // WSLc answered, and its answer outweighs the reading of the policy. The card hears it before anything else.
            Policy.NoteAnswer(WslcContainersAnswer.Accepted);
            Environment = discovered;
            Discovery = DiscoveryNotice.FromEnvironment(strings, discovered);
            List<string> notices = [];
            if (RuntimeCapabilities.IsNewerThanTested(Environment.ClientVersion))
                notices.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    strings.GetString("RuntimeVersionNewerThanTestedMessage"),
                    Environment.ClientVersion));
            if (readWindowsBuild?.Invoke() is { } build && RuntimeCapabilities.IsNewerWindowsBuildThanTested(build))
                notices.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    strings.GetString("RuntimeWindowsBuildNewerThanTestedMessage"),
                    build));
            if (notices.Count > 0)
            {
                RuntimeVersionNoticeMessage = string.Join(' ', notices);
                IsRuntimeVersionNoticeOpen = true;
            }
            DiscoveryCompleted(logger);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Discovery = DiscoveryNotice.Canceled(strings);
            throw;
        }
        catch (Exception ex)
        {
            var failure = DiscoveryNotice.FromFailure(strings, ex);
            if (failure.ContainersRefused)
                Policy.NoteAnswer(WslcContainersAnswer.Refused);
            Discovery = failure;
            // Runtime exceptions may contain arbitrary CLI output; never pass them to logging.
            DiscoveryFailed(logger, ex.HResult);
            throw;
        }
    }

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = LogTemplates.DiscoveryCompleted)]
    private static partial void DiscoveryCompleted(ILogger logger);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning, Message = LogTemplates.DiscoveryFailed)]
    private static partial void DiscoveryFailed(ILogger logger, int hresult);
}
