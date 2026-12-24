using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Core.Shells;
using PodWin.Core.Tests.Catalog;
using PodWin.Core.Tests.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Policy;

/// <summary>
/// A PC where PodWin is connected to a session and the organization then turns off WSL containers. The fake WSLc answers
/// like WSLc until the policy takes effect, and after that it refuses every call with the code name that the command
/// line prints, the way the real CLI does. Each method runs one surface of the app the way the shell does, against the
/// real <see cref="ConnectionService"/> and <see cref="WslcClient"/>, and returns what a person reads.
/// </summary>
internal sealed class RefusedPc
{
    public static readonly RuntimeSession Session = new(69, "UI smoke");

    // The refusal that the command line prints once the policy took effect.
    internal const string Refusal = "Error code: WSLC_E_CONTAINER_DISABLED";

    // The capability contexts as the app builds them for containers and for the other resources.
    public static readonly RuntimeCapabilityContext ContainerContext = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    public static readonly RuntimeCapabilityContext ResourceContext = new(
        "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    // A client that is new enough to create volumes and networks and to connect containers to a network.
    public static readonly RuntimeCapabilityContext CreateContext = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private const string discovery =
        """{"Client":{"Version":"3.0.4"},"Server":{"SessionManagerVersion":"3.0.4","Sessions":[{"ID":69,"Name":"UI smoke"}]}}""";

    private static readonly string containerId = new('a', 64);
    private static readonly string networkId = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));
    private static readonly string imageId =
        "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

    private readonly WslcAfterThePolicy wslc;

    private RefusedPc(IUiStrings strings, WslcAfterThePolicy wslc, ConnectionService connection)
    {
        Strings = strings;
        this.wslc = wslc;
        Connection = connection;
    }

    public IUiStrings Strings { get; }
    public ConnectionService Connection { get; }

    /// <summary>The calls that reached WSLc since the policy took effect.</summary>
    public IReadOnlyList<string[]> Calls => wslc.Calls;

    /// <summary>Connects while WSLc still answers, then turns containers off.</summary>
    public static async Task<RefusedPc> OpenAsync(IUiStrings? strings = null)
    {
        var wslc = new WslcAfterThePolicy();
        var connection = new ConnectionService(new WslcClient(wslc), new Accepting(), new FakeRuntimePrerequisites());
        Assert.NotNull(await connection.ConnectAsync(Session, CancellationToken.None));
        wslc.TurnOffContainers();
        return new(strings ?? LocalizationTests.English, wslc, connection);
    }

    /// <summary>
    /// WSLc refused before it ran anything: the only call that reached it is the check of the session. The refusal ended
    /// the action there, so no command ran and no list was read again.
    /// </summary>
    public void AssertOnlyTheCheckReachedWslc() =>
        Assert.Equal(["info", "--format", "json"], Assert.Single(Calls));

    // ----- Actions that end in the result banner of their page -----

    public async Task<OutcomePresentation> ContainerAsync(ContainerMutationAction action)
    {
        var row = new ContainerSummary(
            containerId, "web", "example:latest", action == ContainerMutationAction.Start ? "exited" : "running", "Up", "");
        var model = new ContainersViewModel(Strings) { CanRefresh = true };
        model.Apply([row], DateTimeOffset.UtcNow);
        model.SetMutationContext(Session, Session, ContainerContext);
        // The shell turns refresh off for the length of every operation.
        model.CanRefresh = false;

        var succeeded = await model.MutateAsync(
            Assert.Single(model.Items), action,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (session, requested, id, options, context, token) =>
                Connection.MutateContainerAsync(session, requested, id, options, context, token),
            token => Connection.RefreshAsync(Session, token),
            CancellationToken.None);

        Assert.False(succeeded);
        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    public async Task<OutcomePresentation> ImageAsync(bool prune)
    {
        var inventory = new Inventory([], [new(imageId, "<none>", "<none>", "1 MB")], DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(Strings);
        model.SetMutationContext(inventory, Session, ResourceContext);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        if (prune)
            model.DanglingOnly = false;
        model.CanRefresh = false;

        await model.MutateAsync(
            prune ? null : Assert.Single(model.Items), Session, ResourceContext,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (plan, token) => Connection.RemoveImagesAsync(Session, plan, ResourceContext, token),
            token => Connection.RefreshAsync(Session, token),
            CancellationToken.None);

        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    public async Task<OutcomePresentation> VolumeAsync()
    {
        var inventory = new VolumeInventory(Session, [new(Volume(), 0)], DateTimeOffset.UtcNow, null);
        var model = new VolumesViewModel(Strings);
        model.SetSessionConnected(true, Session);
        model.Apply(inventory, ResourceContext);
        model.CanRefresh = false;

        var deleted = await model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => Connection.RemoveVolumeAsync(plan, consent, ResourceContext, token),
            token => Connection.ReadVolumeInventoryAsync(Session, ResourceContext, token),
            ResourceContext, CancellationToken.None);

        Assert.False(deleted);
        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    public async Task<OutcomePresentation> NetworkAsync()
    {
        var inventory = new NetworkMutationInventory(Session, [new(Network(), 0)]);
        var model = ConnectedNetworks(inventory, ResourceContext);

        var deleted = await model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => Connection.RemoveNetworkAsync(plan, consent, ResourceContext, token),
            token => Connection.ReadNetworkInventoryAsync(Session, ResourceContext, token),
            ResourceContext, CancellationToken.None);

        Assert.False(deleted);
        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    public async Task<OutcomePresentation> VolumeCreateAsync()
    {
        var inventory = new VolumeInventory(Session, [new(Volume(), 0)], DateTimeOffset.UtcNow, null);
        var model = new VolumesViewModel(Strings);
        model.SetSessionConnected(true, Session);
        model.IsOwnedSession = true;
        model.Apply(inventory, CreateContext);
        model.CanRefresh = false;

        var created = await model.CreateAsync(
            new("fresh"),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => Connection.CreateVolumeAsync(plan, consent, CreateContext, token),
            token => Connection.ReadVolumeInventoryAsync(Session, CreateContext, token),
            CreateContext, CancellationToken.None);

        Assert.False(created);
        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    public async Task<OutcomePresentation> NetworkCreateAsync()
    {
        var model = ConnectedNetworks(new NetworkMutationInventory(Session, [new(Network(), 0)]), CreateContext);

        var created = await model.CreateAsync(
            new("fresh-net"),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => Connection.CreateNetworkAsync(plan, consent, CreateContext, token),
            token => Connection.ReadNetworkInventoryAsync(Session, CreateContext, token),
            CreateContext, CancellationToken.None);

        Assert.False(created);
        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    /// <summary>Connect or disconnect one container and one network: the container is on the network only to leave it.</summary>
    public async Task<OutcomePresentation> NetworkAttachmentAsync(NetworkAttachmentAction action)
    {
        var connecting = action == NetworkAttachmentAction.Connect;
        var inventory = new NetworkMutationInventory(
            Session, [new(Network(), 0)],
            [new NetworkContainerFact(containerId, "web", "running", "bridge", connecting ? ["bridge"] : ["prod-net"], [])]);
        var model = ConnectedNetworks(inventory, CreateContext);
        var request = new NetworkAttachmentRequest(action, networkId, containerId);
        Func<ConsentContent, CancellationToken, Task<bool>> confirm = (_, _) => Task.FromResult(true);
        Func<CancellationToken, Task<NetworkMutationInventory>> read =
            token => Connection.ReadNetworkInventoryAsync(Session, CreateContext, token);

        var changed = connecting
            ? await model.ConnectAsync(
                request, confirm,
                (plan, consent, token) => Connection.ConnectNetworkAsync(plan, consent, CreateContext, token),
                read, CreateContext, CancellationToken.None)
            : await model.DisconnectAsync(
                request, confirm,
                (plan, consent, token) => Connection.DisconnectNetworkAsync(plan, consent, CreateContext, token),
                read, CreateContext, CancellationToken.None);

        Assert.False(changed);
        return Assert.IsType<OutcomePresentation>(model.Outcome.Current);
    }

    private NetworksViewModel ConnectedNetworks(NetworkMutationInventory inventory, RuntimeCapabilityContext context)
    {
        var model = new NetworksViewModel(Strings, new ConnectedReader(), () => true);
        model.SetSessionConnected(Session);
        model.UpdateAvailability();
        model.Apply(inventory, context);
        return model;
    }

    // ----- Dialogs and pages that read -----

    public async Task<string> NetworkReadAsync()
    {
        var model = new NetworksViewModel(Strings, new ConnectedReader(), () => true);
        model.SetSessionConnected(Session);
        model.UpdateAvailability();

        await model.RefreshAsync(
            ResourceContext, new ReadConsent(),
            (session, context, token) => Connection.ReadNetworkInventoryAsync(session, context, token),
            CancellationToken.None);

        Assert.Equal(NetworkInventoryState.Failed, model.State);
        return model.Status;
    }

    public async Task<string> ContainerDetailsAsync()
    {
        var container = new ContainerSummary(containerId, "web", "example:latest", "running", "Up", "");
        var model = new ContainerDetailsViewModel(
            Strings, token => Connection.ReadInspectJsonAsync(Session, container, token));

        await model.LoadAsync(CancellationToken.None);

        Assert.False(model.HasInspect);
        return model.Status;
    }

    public async Task<string> ImageDetailsAsync()
    {
        var image = new ImageSummary(imageId, "<none>", "<none>", "1 MB");
        var model = new ImageDetailsViewModel(
            Strings, token => Connection.ReadImageInspectAsync(Session, image, token), _ => [], image);

        await model.LoadAsync(CancellationToken.None);

        Assert.Null(model.Inspect);
        return model.Status;
    }

    public async Task<string> VolumeDetailsAsync()
    {
        var volume = Volume();
        var model = new VolumeDetailsViewModel(
            Strings, token => Connection.ReadVolumeInspectAsync(Session, volume, token), new VolumeListItem(volume));

        await model.LoadAsync(CancellationToken.None);

        Assert.False(model.HasInspect);
        return model.Status;
    }

    public async Task<string> LogsAsync()
    {
        var container = new ContainerSummary(containerId, "web", "example:latest", "running", "Up", "");
        var model = new ContainerLogsViewModel((_, token) => Connection.CreateLogSourceAsync(
            Session, container, () => throw new InvalidOperationException("No log process starts."), token));

        await model.StartAsync();

        Assert.Equal(ContainerLogsState.Failed, model.State);
        return Strings.GetString(ContainerLogsViewModel.StatusKey(model.State, model.Failure));
    }

    /// <summary>
    /// The resource usage read goes through the stream of WSLc and not through the check of the session, so the refusal
    /// reaches the view model as the stream reports it (<see cref="WslcProcessStreamReader"/>).
    /// </summary>
    public async Task<string> UsageAsync()
    {
        var model = new ContainerResourceUsageViewModel(Strings, (_, _) => throw new WslcJsonLineStreamException(
            WslcJsonLineStreamFailureKind.ProcessFailed, "The WSLc process exited unsuccessfully.", exitCode: 1,
            innerException: new WslcCommandException(1, Refusal)));
        model.UpdateContext(new(Session, Session, SessionState.Running, true));

        Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), CancellationToken.None));

        Assert.Equal(ContainerResourceUsageState.Failed, model.State);
        return model.Status;
    }

    /// <summary>
    /// Live usage repeats that read on a clock. The first reading meets the refusal, so the run ends at once, and its
    /// status says why instead of "a reading failed".
    /// </summary>
    public string LiveUsage()
    {
        var model = new ContainerResourceUsageViewModel(
            Strings,
            (_, _) => throw new WslcJsonLineStreamException(
                WslcJsonLineStreamFailureKind.ProcessFailed, "The WSLc process exited unsuccessfully.", exitCode: 1,
                innerException: new WslcCommandException(1, Refusal)),
            new LiveClock(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero)));
        model.UpdateContext(new(Session, Session, SessionState.Running, true));

        Assert.True(model.StartLive(Session));

        Assert.False(model.IsLive);
        return model.Status;
    }

    /// <summary>What a person sees after Open shell, and what the fake launcher and WSLc saw.</summary>
    public sealed record ShellRun(OutcomePresentation Banner, int Launches);

    /// <summary>
    /// Open shell reads the container before its review, reads it again just before the request goes out, and reads it a
    /// third time after a failed start. WSLc answers the first <paramref name="goodReads"/> of those reads and refuses the
    /// rest, or fails them with <paramref name="otherFailure"/> where that is given. The refused reads go through the
    /// real <see cref="ConnectionService"/>, as the shell's do.
    /// </summary>
    public async Task<ShellRun> OpenShellAsync(int goodReads, bool startFails, Exception? otherFailure = null)
    {
        var launcher = new FakeShellLauncher();
        if (startFails)
            launcher.Behavior = async (_, guard, progress, token) =>
            {
                progress.Report(ShellLaunchState.Pending);
                return await guard.IsStillValidAsync(token)
                    ? new(ShellLaunchState.StartFailed)
                    : new(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged);
            };
        var reads = 0;
        var host = new ContainerShellHost(
            new OpenShellList(), launcher, () => true, () => Session, () => Connection.Generation,
            (session, id, token) => ++reads <= goodReads
                ? Task.FromResult(ShellUiKit.InspectJson(id, "web", running: true, user: "app"))
                : otherFailure is not null
                    ? Task.FromException<string>(otherFailure)
                    : Connection.ReadInspectJsonAsync(session, id, token),
            action => action());
        var row = new ContainerSummary(containerId, "web", "example:latest", "running", "Up", "");
        var model = new ContainersViewModel(Strings) { CanRefresh = true };
        model.Apply([row], DateTimeOffset.UtcNow);
        model.SetMutationContext(Session, Session, ShellUiKit.Capable);
        model.ConfigureShells(host);

        var opened = await model.OpenShellAsync(
            Assert.Single(model.Items), (_, _, _) => Task.FromResult(true), CancellationToken.None);
        await opened.Completion;

        return new(Assert.IsType<OutcomePresentation>(model.Outcome.Current), launcher.Requests.Count);
    }

    /// <summary>
    /// "Pull &amp; run" ends in one banner. A run that WSLc refused because of the policy puts the reason in it, as a run that
    /// a person starts alone does. The pull of step 1 shows its own result, which says it in the same words.
    /// </summary>
    public static OperationReport PullAndRunBannerOfARefusedRun(IUiStrings strings)
    {
        var starter = ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.Id == "nginx-alpine");
        var refused = new OrdinaryContainerRunResult(
            OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.Unclassified, null, null,
            unchecked((int)0x8004060C));
        var result = new StarterLaunchResult(
            StarterLaunchExit.RunNotStarted, starter, Session, InventoryRefresh.NotRun,
            Run: new(ContainerRunFlowStatus.Completed, refused, null, ContainerRunPostRun.NotAttempted));

        return Assert.IsType<StarterLaunchBanner>(StarterLaunchOutcome.For(strings, result)).Report;
    }

    private static VolumeSummary Volume() => new()
    {
        Availability = "N/A", Driver = "local", Group = "N/A", Labels = "", Links = "N/A", Mountpoint = "/data",
        Name = "data", Scope = "local", Size = "1 GB", Status = "N/A"
    };

    private static NetworkInspect Network()
    {
        var root = JsonNode.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "network-inspect.json")))!;
        var network = (root as JsonArray)?[0] ?? root;
        network["Id"] = networkId;
        network["Name"] = "prod-net";
        return WslcJson.ParseNetworkInspect($"[{network.ToJsonString()}]");
    }

    private sealed class WslcAfterThePolicy : ICommandRunner
    {
        private bool refusing;

        public List<string[]> Calls { get; } = [];

        public void TurnOffContainers()
        {
            refusing = true;
            Calls.Clear();
        }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add([.. arguments]);
            return Task.FromResult(
                refusing ? new CommandResult(1, "", Refusal)
                : arguments[0] == "info" ? new CommandResult(0, discovery, "")
                : new CommandResult(0, "", ""));
        }
    }

    private sealed class Accepting : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class ConnectedReader : INetworkReader
    {
        public RuntimeSession? Target => Session;

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The reader is not used by a deletion.");
    }

    private sealed class ReadConsent : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession exactTarget, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
