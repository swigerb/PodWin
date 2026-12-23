using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class NetworkInventoryTests
{
    private const string networkId =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string containerId = "container-id";
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData("networks-name")]
    [InlineData("networks-id")]
    public async Task StoppedContainerReferencesBlockDelete(string reference)
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")),
            Success(NetworkInspect("data")),
            Success(ContainerList(containerId)),
            Success(ContainerInspect(reference)));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);
        var plan = NetworkMutationPlanner.CreateRemovePlan(inventory, "data", capable);

        Assert.Equal(1, Assert.Single(inventory.Items).AttachedContainerCount);
        Assert.Contains(plan.BlockedReasons, block => block.Code == NetworkMutationBlockCode.Attached);
        Assert.False(plan.IsExecutable);
    }

    // Docker keeps the mode of a container when it is disconnected, and the entry of the network goes. A stopped
    // container that is still on a network lists it, so the mode counts for nothing, here as in Connect and Disconnect.
    [Theory]
    [InlineData("mode-name")]
    [InlineData("mode-id")]
    public async Task AStoppedContainerWhoseModeNamesTheNetworkButThatLeftItDoesNotBlockDelete(string reference)
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")),
            Success(NetworkInspect("data")),
            Success(ContainerList(containerId)),
            Success(ContainerInspect(reference)));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);
        var plan = NetworkMutationPlanner.CreateRemovePlan(inventory, "data", capable);

        Assert.Equal(0, Assert.Single(inventory.Items).AttachedContainerCount);
        Assert.Empty(plan.BlockedReasons);
        Assert.True(plan.IsExecutable);
    }

    [Theory]
    [InlineData("list-failure")]
    [InlineData("list-malformed")]
    [InlineData("inspect-failure")]
    [InlineData("inspect-malformed")]
    public async Task UnverifiableContainerInventoryBlocksDelete(string failure)
    {
        var lastTwo = failure switch
        {
            "list-failure" =>
                new[] { new CommandResult(5, "private list output", "private list error") },
            "list-malformed" =>
                new[] { Success("{\"sensitive-list-payload\":") },
            "inspect-failure" =>
                new[] { Success(ContainerList(containerId)),
                    new CommandResult(5, "private inspect output", "private inspect error") },
            "inspect-malformed" =>
                new[] { Success(ContainerList(containerId)), Success("{\"sensitive-inspect-payload\":") },
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        var runner = new ScriptedRunner(
            [Success(NetworkList("data")), Success(NetworkInspect("data")), .. lastTwo]);

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);
        var plan = NetworkMutationPlanner.CreateRemovePlan(inventory, "data", capable);

        Assert.Null(Assert.Single(inventory.Items).AttachedContainerCount);
        Assert.Contains(plan.BlockedReasons,
            block => block.Code == NetworkMutationBlockCode.AttachmentUnknown);
        Assert.False(plan.IsExecutable);
    }

    [Fact]
    public async Task ContainerNetworkModeBlocksEveryNetworkAsUnknown()
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")),
            Success(NetworkInspect("data")),
            Success(ContainerList(containerId)),
            Success(ContainerInspect("container-mode")));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);
        var plan = NetworkMutationPlanner.CreateRemovePlan(inventory, "data", capable);

        Assert.Null(Assert.Single(inventory.Items).AttachedContainerCount);
        Assert.Contains(plan.BlockedReasons,
            block => block.Code == NetworkMutationBlockCode.AttachmentUnknown);
        Assert.Equal(
        [
            "--session|Dev & Test|network|list|--no-trunc|--format|json",
            "--session|Dev & Test|network|inspect|--format|json|" + networkId,
            "--session|Dev & Test|container|list|--all|--no-trunc|--format|json",
            "--session|Dev & Test|container|inspect|--format|json|" + containerId
        ], runner.Calls.Select(call => string.Join('|', call)));
    }

    [Fact]
    public async Task RealShapedNetworkWithoutManagedLabelIsPlannableWhenUnattached()
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")), Success(NetworkInspect("data")), Success(""));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);
        var item = Assert.Single(inventory.Items);
        var plan = NetworkMutationPlanner.CreateRemovePlan(inventory, "data", capable);

        Assert.DoesNotContain(
            "com.microsoft.wsl.network.managed", item.Network.Labels.Keys, StringComparer.Ordinal);
        Assert.Equal(0, item.AttachedContainerCount);
        Assert.True(plan.IsExecutable);
    }

    [Theory]
    [InlineData("bridge")]
    [InlineData("host")]
    [InlineData("none")]
    public async Task ReservedNetworkNamesAreRefusedByTheReader(string name)
    {
        var runner = new ScriptedRunner(
            Success(NetworkList(name)), Success(NetworkInspect(name)), Success(""));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);
        var plan = NetworkMutationPlanner.CreateRemovePlan(inventory, name, capable);

        Assert.False(plan.IsExecutable);
        Assert.Contains(plan.BlockedReasons, block => block.Code == NetworkMutationBlockCode.BuiltIn);
    }

    [Fact]
    public async Task EveryContainerIsListedWithOnlyWhatConnectAndDisconnectNeed()
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")),
            Success(NetworkInspect("data")),
            Success(ContainerList(containerId)),
            Success(ContainerInspect("networks-name")));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);

        var fact = Assert.Single(inventory.Containers!);
        Assert.Equal(containerId, fact.Id);
        Assert.Equal(containerId, fact.Name);
        Assert.Equal("exited", fact.State);
        Assert.Equal("data", fact.NetworkMode);
        Assert.Equal(["data"], fact.Networks);
        Assert.Equal([new NetworkPublishedPort("192.0.2.1", "8080", "8080/tcp")], fact.PublishedPorts);
        // The fixture holds an environment value and a command. Neither leaves the reader.
        var text = JsonSerializer.Serialize(inventory.Containers);
        Assert.DoesNotContain("FIXTURE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("REDACTED", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AContainerThatSharesAnotherNetworkIsListedEvenThoughTheCountsAreUnknown()
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")),
            Success(NetworkInspect("data")),
            Success(ContainerList(containerId)),
            Success(ContainerInspect("container-mode")));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);

        Assert.Null(Assert.Single(inventory.Items).AttachedContainerCount);
        Assert.Equal("container:other-container", Assert.Single(inventory.Containers!).NetworkMode);
    }

    [Fact]
    public async Task AContainerReadThatFailsLeavesTheListUnknownAndNeverEmpty()
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")), Success(NetworkInspect("data")),
            new CommandResult(5, "private output", "private error"));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);

        Assert.Null(inventory.Containers);
    }

    [Fact]
    public async Task ASessionWithoutContainersHasAnEmptyListNotAnUnknownOne()
    {
        var runner = new ScriptedRunner(
            Success(NetworkList("data")), Success(NetworkInspect("data")), Success(""));

        var inventory = await new WslcClient(runner).ReadNetworkInventoryAsync(
            session, capable, CancellationToken.None);

        Assert.Empty(inventory.Containers!);
    }

    private static CommandResult Success(string output) => new(0, output, "");

    private static string NetworkList(string name)
    {
        var row = JsonNode.Parse(Fixture("network-list"))!.AsObject();
        row["ID"] = networkId;
        row["Name"] = name;
        return row.ToJsonString();
    }

    private static string NetworkInspect(string name)
    {
        var row = JsonNode.Parse(Fixture("network-inspect"))![0]!.AsObject();
        row["Id"] = networkId;
        row["Name"] = name;
        row["Labels"] = new JsonObject();
        row["Containers"] = new JsonObject();
        return new JsonArray(row.DeepClone()).ToJsonString();
    }

    private static string ContainerList(params string[] ids) => string.Join('\n', ids.Select(id =>
        JsonSerializer.Serialize(new
        {
            ID = id, Names = id, Image = "fixture",
            State = "exited", Status = "", Ports = ""
        })));

    private static string ContainerInspect(string reference)
    {
        var row = JsonNode.Parse(Fixture("container-inspect"))![0]!.AsObject();
        row["Id"] = containerId;
        row["State"]!["Running"] = false;
        row["State"]!["Status"] = "exited";
        row["HostConfig"]!["NetworkMode"] = reference switch
        {
            "mode-name" or "networks-name" => "data",
            "mode-id" or "networks-id" => networkId,
            "container-mode" => "container:other-container",
            _ => "none"
        };
        // A container that was made on the network lists it, and keeps the mode when it leaves the network.
        var networks = new JsonObject();
        if (reference is "networks-name" or "networks-id")
        {
            var endpoint = JsonSerializer.SerializeToNode(new
            {
                IPAddress = "192.0.2.2", Gateway = "192.0.2.1", MacAddress = "",
                IPPrefixLen = 24, Aliases = Array.Empty<string>(), Links = Array.Empty<string>(),
                DriverOpts = new Dictionary<string, string>()
            });
            networks[reference == "networks-name" ? "data" : networkId] = endpoint;
        }
        row["NetworkSettings"]!["Networks"] = networks;
        return new JsonArray(row.DeepClone()).ToJsonString();
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", name + ".json"));

    private sealed class ScriptedRunner : ICommandRunner
    {
        private readonly CommandResult[] results;
        public List<string[]> Calls { get; } = [];

        public ScriptedRunner(params CommandResult[] results) => this.results = results;

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(arguments.ToArray());
            return Task.FromResult(results[Calls.Count - 1]);
        }
    }
}
