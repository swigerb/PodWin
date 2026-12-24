using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class NetworkMutationTests
{
    private const string firstId =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string secondId =
        "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Fact]
    public void BuilderUsesExactSessionOneTargetInFixedOrderAndNeverForce()
    {
        var argv = NetworkMutationCommandBuilder.BuildRemove(session, firstId, capable);

        Assert.Equal(["--session", session.Name, "network", "remove", firstId], argv);
        Assert.DoesNotContain("--force", argv);
        Assert.Equal(1, argv.Count(value => value == firstId));
    }

    [Theory]
    [InlineData("3.0.3", 26300, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.4", 22621, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.5", 26300, RuntimeArchitecture.X64, true)]
    [InlineData("3.1.0", 26300, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.4", 22620, RuntimeArchitecture.X64, false)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.Arm64, true)]
    [InlineData("3.0.4", 28000, RuntimeArchitecture.Arm64, true)]
    [InlineData("3.0.4", 28100, RuntimeArchitecture.X64, true)]
    [InlineData("3.0.4", 26300, RuntimeArchitecture.Unknown, false)]
    [InlineData("malformed", 26300, RuntimeArchitecture.X64, false)]
    public void BuilderCapabilityGateMatchesReviewedPatchAndHost(
        string version, int build, RuntimeArchitecture architecture, bool available)
    {
        var context = capable with
        {
            ClientVersion = version, WindowsBuild = build, Architecture = architecture
        };
        if (available)
            Assert.NotEmpty(NetworkMutationCommandBuilder.BuildRemove(session, firstId, context));
        else
            Assert.Throws<NotSupportedException>(() =>
                NetworkMutationCommandBuilder.BuildRemove(session, firstId, context));
    }

    [Theory]
    [InlineData("bridge")]
    [InlineData("host")]
    [InlineData("none")]
    public void PlannerRefusesBuiltInNetworks(string name)
    {
        var plan = Plan(Inventory(Item(name, firstId, 0)), name);

        Assert.False(plan.IsExecutable);
        Assert.Contains(plan.BlockedReasons, block => block.Code == NetworkMutationBlockCode.BuiltIn);
        Assert.DoesNotContain(plan.BlockedReasons,
            block => block.Code == NetworkMutationBlockCode.CapabilityUnavailable);
    }

    [Fact]
    public void PlannerRefusesAttachedAndUnverifiableNetworks()
    {
        var attached = Plan(Inventory(Item("data", firstId, 2)), "data");
        var unknown = Plan(Inventory(Item("data", firstId, null)), "data");

        Assert.Contains(attached.BlockedReasons, block => block.Code == NetworkMutationBlockCode.Attached);
        Assert.Contains(unknown.BlockedReasons, block => block.Code == NetworkMutationBlockCode.AttachmentUnknown);
    }

    [Fact]
    public void PlannerRequiresAnExactUniqueNameOrFullIdAndNeverUsesAnIdPrefix()
    {
        var inventory = Inventory(
            Item("data", firstId, 0), Item("data", secondId, 0));
        var ambiguous = Plan(inventory, "data");
        var unknown = Plan(inventory, firstId[..12]);

        Assert.Equal(NetworkMutationBlockCode.AmbiguousTarget,
            Assert.Single(ambiguous.BlockedReasons).Code);
        Assert.Equal(NetworkMutationBlockCode.UnknownTarget, Assert.Single(unknown.BlockedReasons).Code);

        var exact = Plan(inventory, firstId);
        Assert.True(exact.IsExecutable);
        Assert.Equal(firstId, exact.FullNetworkId);
    }

    [Fact]
    public async Task ExecutorRefusesWhenTheExactNameChangesIdentityBeforeDispatch()
    {
        var initial = Inventory(Item("data", firstId, 0));
        var changed = Inventory(Item("data", secondId, 0));
        var plan = Plan(initial, "data");
        var port = new FakePort(changed);

        var result = await new NetworkMutationService(port).ExecuteAsync(
            plan, new(session, "data"), capable, CancellationToken.None);

        Assert.Equal(NetworkMutationStatus.Failed, result.Status);
        Assert.Empty(port.RemovedIds);
        Assert.Equal(["read"], port.Events);
    }

    [Fact]
    public async Task ExecutorRequiresConsentForTheExactSessionAndTargetBeforeReading()
    {
        var plan = Plan(Inventory(Item("data", firstId, 0)), "data");
        var port = new FakePort();

        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() =>
            new NetworkMutationService(port).ExecuteAsync(
                plan, new(new RuntimeSession(8, "Other"), "data"), capable, CancellationToken.None));
        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() =>
            new NetworkMutationService(port).ExecuteAsync(
                plan, new(session, "other"), capable, CancellationToken.None));

        Assert.Empty(port.Events);
    }

    [Theory]
    [InlineData(NetworkMutationPortStatus.Succeeded, NetworkMutationStatus.Succeeded)]
    [InlineData(NetworkMutationPortStatus.Failed, NetworkMutationStatus.Failed)]
    [InlineData(NetworkMutationPortStatus.Unknown, NetworkMutationStatus.Unknown)]
    public async Task ExecutorMapsTheVerifiedCliOutcome(
        NetworkMutationPortStatus portStatus, NetworkMutationStatus expected)
    {
        var inventory = Inventory(Item("data", firstId, 0));
        var port = new FakePort(inventory) { RemoveStatus = portStatus };

        var result = await new NetworkMutationService(port).ExecuteAsync(
            Plan(inventory, "data"), new(session, "data"), capable, CancellationToken.None);

        Assert.Equal(expected, result.Status);
        Assert.Equal([firstId], port.RemovedIds);
        Assert.Equal(["read", "remove"], port.Events);
    }

    [Fact]
    public async Task CancellationAfterStartAndTimeoutStayUnknown()
    {
        var inventory = Inventory(Item("data", firstId, 0));
        using var cancellation = new CancellationTokenSource();
        var canceled = new FakePort(inventory)
        {
            OnRemove = () => cancellation.Cancel(),
            RemoveError = () => new OperationCanceledException(cancellation.Token)
        };

        var canceledResult = await new NetworkMutationService(canceled).ExecuteAsync(
            Plan(inventory, "data"), new(session, "data"), capable, cancellation.Token);
        Assert.Equal(NetworkMutationStatus.Unknown, canceledResult.Status);
        Assert.True(canceledResult.WasCanceled);

        var timeout = new FakePort(inventory) { RemoveError = () => new TimeoutException("private") };
        var timeoutResult = await new NetworkMutationService(timeout).ExecuteAsync(
            Plan(inventory, "data"), new(session, "data"), capable, CancellationToken.None);
        Assert.Equal(NetworkMutationStatus.Unknown, timeoutResult.Status);
        Assert.DoesNotContain("private", timeoutResult.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n",
        NetworkMutationPortStatus.Succeeded)]
    [InlineData(1, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n",
        NetworkMutationPortStatus.Failed)]
    [InlineData(0, "", NetworkMutationPortStatus.Unknown)]
    [InlineData(0, "different\n", NetworkMutationPortStatus.Unknown)]
    public async Task ClientRequiresCliSuccessEchoBeforeReportingSuccess(
        int exitCode, string output, NetworkMutationPortStatus expected)
    {
        var runner = new FakeRunner(new CommandResult(exitCode, output, ""));
        var status = await new WslcClient(runner).RemoveNetworkAsync(
            session, firstId, capable, CancellationToken.None);

        Assert.Equal(expected, status);
        Assert.Equal([["--session", session.Name, "network", "remove", firstId]],
            runner.Arguments);
        Assert.DoesNotContain("--force", Assert.Single(runner.Arguments));
    }

    private static NetworkMutationPlan Plan(
        NetworkMutationInventory inventory, string target) =>
        NetworkMutationPlanner.CreateRemovePlan(inventory, target, capable);

    private static NetworkMutationInventory Inventory(params NetworkMutationInventoryItem[] items) =>
        new(session, items);

    private static NetworkMutationInventoryItem Item(
        string name, string id, int? attached) =>
        new(new NetworkInspect
        {
            Id = id,
            Name = name,
            Created = "",
            Driver = "bridge",
            Scope = "local",
            EnableIPv4 = true,
            EnableIPv6 = false,
            Internal = false,
            Attachable = false,
            Ingress = false,
            ConfigOnly = false,
            ConfigFrom = new() { Network = "" },
            IPAM = new() { Driver = "default", Options = [] },
            Options = [],
            Labels = [],
            Containers = [],
            Status = JsonSerializer.SerializeToElement(new { })
        }, attached);

    private sealed class FakePort(params NetworkMutationInventory[] inventories) : INetworkMutationPort
    {
        private readonly Queue<NetworkMutationInventory> reads = new(inventories);
        public List<string> Events { get; } = [];
        public List<string> RemovedIds { get; } = [];
        public NetworkMutationPortStatus RemoveStatus { get; init; }
        public Action? OnRemove { get; init; }
        public Func<Exception>? RemoveError { get; init; }

        public Task<NetworkMutationInventory> ReadNetworkInventoryAsync(
            RuntimeSession target, RuntimeCapabilityContext context, CancellationToken token)
        {
            Events.Add("read");
            return Task.FromResult(reads.Dequeue());
        }

        public Task<NetworkMutationPortStatus> RemoveNetworkAsync(
            RuntimeSession target, string id, RuntimeCapabilityContext context, CancellationToken token)
        {
            Events.Add("remove");
            RemovedIds.Add(id);
            OnRemove?.Invoke();
            if (RemoveError is not null)
                return Task.FromException<NetworkMutationPortStatus>(RemoveError());
            return Task.FromResult(RemoveStatus);
        }

        public Task<ResourceCreatePortStatus> CreateNetworkAsync(
            RuntimeSession target, NetworkCreateRequest request, RuntimeCapabilityContext context,
            CancellationToken token) =>
            throw new InvalidOperationException("Removing a network must never create one.");

        public Task<NetworkMutationPortStatus> ConnectNetworkAsync(
            RuntimeSession target, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
            CancellationToken token) =>
            throw new InvalidOperationException("Removing a network must never connect a container.");

        public Task<NetworkMutationPortStatus> DisconnectNetworkAsync(
            RuntimeSession target, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
            CancellationToken token) =>
            throw new InvalidOperationException("Removing a network must never disconnect a container.");
    }

    private sealed class FakeRunner(CommandResult result) : ICommandRunner
    {
        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            return Task.FromResult(result);
        }
    }
}
