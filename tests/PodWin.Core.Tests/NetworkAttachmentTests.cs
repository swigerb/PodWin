using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class NetworkAttachmentTests
{
    private static readonly string dataId = new('a', 64);
    private static readonly string otherId = new('b', 64);
    private static readonly string hostId = new('c', 64);
    private static readonly string webId = new('1', 64);
    private static readonly string dbId = new('2', 64);
    private static readonly string sharedId = new('3', 64);
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static NetworkAttachmentRequest Connect(string container, string alias = "") =>
        new(NetworkAttachmentAction.Connect, dataId, container, alias);

    private static NetworkAttachmentRequest Disconnect(string container) =>
        new(NetworkAttachmentAction.Disconnect, dataId, container);

    // ---- the argument lists ----

    [Fact]
    public void ConnectSendsTheSessionThenTheOptionalAliasThenTheNetworkThenTheContainer()
    {
        Assert.Equal(
            ["--session", "Dev & Test", "network", "connect", dataId, webId],
            NetworkMutationCommandBuilder.BuildConnect(session, Connect(webId), capable));
        Assert.Equal(
            ["--session", "Dev & Test", "network", "connect", "--network-alias", "web-1", dataId, webId],
            NetworkMutationCommandBuilder.BuildConnect(session, Connect(webId, "web-1"), capable));
    }

    [Fact]
    public void DisconnectSendsTheSessionThenTheNetworkThenTheContainerAndNothingElse()
    {
        Assert.Equal(
            ["--session", "Dev & Test", "network", "disconnect", dataId, webId],
            NetworkMutationCommandBuilder.BuildDisconnect(session, Disconnect(webId), capable));
    }

    [Fact]
    public void EveryIdThatTheRequestHoldsIsPassedThroughAsItIs()
    {
        var network = "0123456789abcdef" + new string('f', 48);
        var container = "fedcba9876543210" + new string('0', 48);

        var arguments = NetworkMutationCommandBuilder.BuildConnect(
            new(70, "PodWin"), new(NetworkAttachmentAction.Connect, network, container, "a"), capable);

        Assert.Equal(["--session", "PodWin", "network", "connect", "--network-alias", "a", network, container], arguments);
    }

    public static TheoryData<string> NotFullIds => new()
    {
        "", "web", new string('1', 16), new string('1', 63), new string('1', 65), new string('1', 63) + "g",
        new string('1', 63) + " ", "-" + new string('1', 63), new string('1', 63) + "\n"
    };

    [Theory]
    [MemberData(nameof(NotFullIds))]
    public void ANameAPrefixOrAnythingThatIsNotAFullIdIsRefusedForBothIds(string notAFullId)
    {
        Assert.ThrowsAny<ArgumentException>(() => NetworkMutationCommandBuilder.BuildConnect(
            session, new(NetworkAttachmentAction.Connect, notAFullId, webId), capable));
        Assert.ThrowsAny<ArgumentException>(() => NetworkMutationCommandBuilder.BuildConnect(
            session, new(NetworkAttachmentAction.Connect, dataId, notAFullId), capable));
        Assert.ThrowsAny<ArgumentException>(() => NetworkMutationCommandBuilder.BuildDisconnect(
            session, new(NetworkAttachmentAction.Disconnect, notAFullId, webId), capable));
        Assert.ThrowsAny<ArgumentException>(() => NetworkMutationCommandBuilder.BuildDisconnect(
            session, new(NetworkAttachmentAction.Disconnect, dataId, notAFullId), capable));
    }

    [Theory]
    [InlineData("-")]
    [InlineData("-a")]
    [InlineData("a-")]
    [InlineData("a b")]
    [InlineData("a\tb")]
    [InlineData("a_b")]
    [InlineData("a.b")]
    [InlineData("a;b")]
    [InlineData("a&b")]
    [InlineData("a|b")]
    [InlineData("a\"b")]
    [InlineData("a'b")]
    [InlineData("a`b")]
    [InlineData("a$b")]
    [InlineData("a%b")]
    [InlineData("a=b")]
    [InlineData("ä")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123")]
    public void AnAliasThatIsNotALetterDigitHyphenLabelIsRefusedWhereverItIs(string alias)
    {
        Assert.ThrowsAny<ArgumentException>(() => NetworkMutationCommandBuilder.BuildConnect(
            session, Connect(webId, alias), capable));
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), Connect(webId, alias), capable);
        Assert.False(plan.IsExecutable);
        Assert.Contains(plan.Blocks, block => block.Code is NetworkAttachmentBlockCode.AliasInvalid or
            NetworkAttachmentBlockCode.AliasTooLong);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("A")]
    [InlineData("7")]
    [InlineData("web-1")]
    [InlineData("a--b")]
    [InlineData("012345678901234567890123456789012345678901234567890123456789012")]
    public void AnAliasThatIsADnsLabelIsAccepted(string alias)
    {
        var arguments = NetworkMutationCommandBuilder.BuildConnect(session, Connect(webId, alias), capable);

        Assert.Equal(alias, arguments[5]);
        Assert.True(NetworkAttachmentPlanner.Plan(Inventory(), Connect(webId, alias), capable).IsExecutable);
    }

    [Fact]
    public void ADisconnectNeverCarriesAnAliasAndEachBuilderTakesOnlyItsOwnAction()
    {
        Assert.Throws<ArgumentException>(() => NetworkMutationCommandBuilder.BuildDisconnect(
            session, new(NetworkAttachmentAction.Disconnect, dataId, webId, "web"), capable));
        Assert.Throws<ArgumentException>(() => NetworkMutationCommandBuilder.BuildDisconnect(
            session, Connect(webId), capable));
        Assert.Throws<ArgumentException>(() => NetworkMutationCommandBuilder.BuildConnect(
            session, Disconnect(webId), capable));
        Assert.Throws<ArgumentException>(() => NetworkMutationCommandBuilder.BuildConnect(
            session, new((NetworkAttachmentAction)7, dataId, webId), capable));
    }

    [Theory]
    [InlineData("3.0.5")]
    [InlineData("3.0.3")]
    [InlineData("")]
    [InlineData("not a version")]
    public void ARuntimeOlderThanTheFirstVersionThatWasCheckedHasNoCommand(string version)
    {
        var old = capable with { ClientVersion = version };

        Assert.Throws<NotSupportedException>(() => NetworkMutationCommandBuilder.BuildConnect(session, Connect(webId), old));
        Assert.Throws<NotSupportedException>(() => NetworkMutationCommandBuilder.BuildDisconnect(session, Disconnect(webId), old));
    }

    [Fact]
    public void ASessionNameThatCouldBeAnOptionIsRefused()
    {
        Assert.Throws<ArgumentException>(() => NetworkMutationCommandBuilder.BuildConnect(
            new(7, "--all"), Connect(webId), capable));
        Assert.Throws<ArgumentException>(() => NetworkMutationCommandBuilder.BuildDisconnect(
            new(7, "bad\nname"), Disconnect(webId), capable));
    }

    // ---- what the plan decides ----

    [Fact]
    public void AContainerThatIsNotOnTheNetworkCanBeConnectedAndThePlanKeepsWhatTheReviewShows()
    {
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), Connect(webId, "web"), capable);

        Assert.True(plan.IsExecutable);
        Assert.Equal(session, plan.Session);
        Assert.Equal("data", plan.NetworkName);
        Assert.Equal("web", plan.ContainerName);
        Assert.Equal("running", plan.ContainerState);
        Assert.Equal(Connect(webId, "web"), plan.Request);
        Assert.Empty(plan.PublishedPorts);
        Assert.False(plan.IsLastNetwork);
    }

    [Theory]
    [InlineData("endpoint")]
    [InlineData("networks-name")]
    [InlineData("networks-id")]
    public void EveryWayThatAContainerIsOnANetworkCountsAndBlocksAConnectAndAllowsADisconnect(string way)
    {
        var inventory = OnNetwork(way);

        var connect = NetworkAttachmentPlanner.Plan(inventory, Connect(webId), capable);
        var disconnect = NetworkAttachmentPlanner.Plan(inventory, Disconnect(webId), capable);

        Assert.Equal([NetworkAttachmentBlockCode.AlreadyConnected], connect.Blocks.Select(block => block.Code));
        Assert.True(disconnect.IsExecutable);
    }

    // Docker removes the entry of a network for a disconnect and keeps the mode that the container was made with, so a
    // container can have the mode of a network that it has left. Only the endpoint and the entry say that it is on one.
    [Theory]
    [InlineData("data")]
    [InlineData("id")]
    public void TheNetworkModeOfAContainerIsNotProofThatItIsOnTheNetwork(string reference)
    {
        var inventory = Inventory(Container(webId, mode: reference == "id" ? dataId : "data", networks: []));

        var connect = NetworkAttachmentPlanner.Plan(inventory, Connect(webId), capable);
        var disconnect = NetworkAttachmentPlanner.Plan(inventory, Disconnect(webId), capable);

        Assert.True(connect.IsExecutable);
        Assert.Equal([NetworkAttachmentBlockCode.NotConnected], disconnect.Blocks.Select(block => block.Code));
    }

    [Fact]
    public void ADisconnectNeedsAContainerThatIsOnTheNetwork()
    {
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), Disconnect(webId), capable);

        Assert.Equal([NetworkAttachmentBlockCode.NotConnected], plan.Blocks.Select(block => block.Code));
    }

    [Theory]
    [InlineData("host")]
    [InlineData("none")]
    [InlineData("container:abc")]
    public void AContainerWithoutANetworkOfItsOwnCanNeitherJoinNorLeaveAnotherNetwork(string mode)
    {
        var inventory = Inventory(Container(webId, mode: mode));

        foreach (var request in new[] { Connect(webId), Disconnect(webId) })
            Assert.Equal([NetworkAttachmentBlockCode.ContainerNetworkMode],
                NetworkAttachmentPlanner.Plan(inventory, request, capable).Blocks.Select(block => block.Code));
    }

    [Theory]
    [InlineData("bridge")]
    [InlineData("default")]
    [InlineData("")]
    [InlineData("data2")]
    public void AContainerWithANetworkOfItsOwnMayJoinAnotherOne(string mode)
    {
        Assert.True(NetworkAttachmentPlanner.Plan(
            Inventory(Container(webId, mode: mode)), Connect(webId), capable).IsExecutable);
    }

    [Theory]
    [InlineData("host")]
    [InlineData("none")]
    public void TheHostAndNoneNetworksAreNeverTheTargetOfEitherAction(string name)
    {
        var inventory = InventoryOf([Net(name, dataId)]);

        foreach (var request in new[] { Connect(webId), Disconnect(webId) })
            Assert.Contains(NetworkAttachmentBlockCode.BuiltInNetwork,
                NetworkAttachmentPlanner.Plan(inventory, request, capable).Blocks.Select(block => block.Code));
    }

    [Fact]
    public void TheDefaultBridgeCanBeTheTargetButTakesNoAlias()
    {
        var inventory = InventoryOf([Net("bridge", dataId)], Container(webId, mode: "other", networks: ["other"]));

        Assert.True(NetworkAttachmentPlanner.Plan(inventory, Connect(webId), capable).IsExecutable);
        Assert.Equal([NetworkAttachmentBlockCode.AliasNotAllowed],
            NetworkAttachmentPlanner.Plan(inventory, Connect(webId, "web"), capable).Blocks.Select(block => block.Code));
    }

    [Fact]
    public void AnUnknownNetworkOrContainerOrAnIdThatIsNotFullIsBlockedByWhatItIs()
    {
        var inventory = Inventory();

        Assert.Contains(NetworkAttachmentBlockCode.UnknownNetwork, NetworkAttachmentPlanner.Plan(
            inventory, new(NetworkAttachmentAction.Connect, new string('9', 64), webId), capable).Blocks.Select(b => b.Code));
        Assert.Contains(NetworkAttachmentBlockCode.UnknownNetwork, NetworkAttachmentPlanner.Plan(
            inventory, new(NetworkAttachmentAction.Connect, "data", webId), capable).Blocks.Select(b => b.Code));
        Assert.Contains(NetworkAttachmentBlockCode.UnknownContainer, NetworkAttachmentPlanner.Plan(
            inventory, Connect(new string('9', 64)), capable).Blocks.Select(b => b.Code));
        Assert.Contains(NetworkAttachmentBlockCode.UnknownContainer, NetworkAttachmentPlanner.Plan(
            inventory, Connect("web"), capable).Blocks.Select(b => b.Code));
    }

    [Fact]
    public void AListWithoutContainersCannotBePlannedAndSaysThatItIsTheContainersThatAreUnknown()
    {
        var inventory = Inventory() with { Containers = null };

        var plan = NetworkAttachmentPlanner.Plan(inventory, Connect(webId), capable);

        Assert.Equal([NetworkAttachmentBlockCode.ContainersUnknown], plan.Blocks.Select(block => block.Code));
    }

    [Fact]
    public void ARuntimeOlderThanTheFirstCheckedVersionBlocksThePlan()
    {
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), Connect(webId), capable with { ClientVersion = "3.0.5" });

        Assert.Equal([NetworkAttachmentBlockCode.CapabilityUnavailable], plan.Blocks.Select(block => block.Code));
    }

    [Fact]
    public void AnAliasOnADisconnectIsBlocked()
    {
        var plan = NetworkAttachmentPlanner.Plan(
            OnNetwork("endpoint"), new(NetworkAttachmentAction.Disconnect, dataId, webId, "web"), capable);

        Assert.Equal([NetworkAttachmentBlockCode.AliasNotAllowed], plan.Blocks.Select(block => block.Code));
    }

    [Fact]
    public void AnInventoryWithTheSameIdTwiceCannotBePlanned()
    {
        Assert.Throws<ArgumentException>(() => NetworkAttachmentPlanner.Plan(
            InventoryOf([Net("data", dataId), Net("copy", dataId)]), Connect(webId), capable));
        Assert.Throws<ArgumentException>(() => NetworkAttachmentPlanner.Plan(
            Inventory(Container(webId), Container(webId, name: "again")), Connect(webId), capable));
    }

    [Fact]
    public void TheLastNetworkIsSaidOnlyWhenItIsKnownToBeTheOnlyOne()
    {
        var only = Inventory(Container(webId, mode: "data", networks: ["data"]));
        var viaEndpoint = InventoryOf([Net("data", dataId, webId)], Container(webId, mode: "", networks: []));
        var twoNetworks = InventoryOf([Net("data", dataId), Net("other", otherId)],
            Container(webId, mode: "data", networks: ["data", "other"]));
        var unplaced = Inventory(Container(webId, mode: "data", networks: ["data", "elsewhere"]));
        // The container was made on the bridge and left it, so its mode names a network that it is not on. The network
        // mode is not a network of the container, whether or not the list holds it.
        var leftTheNetworkItWasMadeOn = InventoryOf([Net("data", dataId, webId)],
            Container(webId, mode: "bridge", networks: ["data"]));
        var leftOneListedNetwork = InventoryOf([Net("data", dataId), Net("other", otherId)],
            Container(webId, mode: "other", networks: ["data"]));

        Assert.True(NetworkAttachmentPlanner.Plan(only, Disconnect(webId), capable).IsLastNetwork);
        Assert.True(NetworkAttachmentPlanner.Plan(viaEndpoint, Disconnect(webId), capable).IsLastNetwork);
        Assert.False(NetworkAttachmentPlanner.Plan(twoNetworks, Disconnect(webId), capable).IsLastNetwork);
        Assert.False(NetworkAttachmentPlanner.Plan(unplaced, Disconnect(webId), capable).IsLastNetwork);
        Assert.True(NetworkAttachmentPlanner.Plan(leftTheNetworkItWasMadeOn, Disconnect(webId), capable).IsLastNetwork);
        Assert.True(NetworkAttachmentPlanner.Plan(leftOneListedNetwork, Disconnect(webId), capable).IsLastNetwork);
        Assert.False(NetworkAttachmentPlanner.Plan(only, Connect(dbId), capable).IsLastNetwork);
    }

    [Fact]
    public void ADisconnectNamesThePortsThatTheContainerPublishesAndAConnectNamesNone()
    {
        NetworkPublishedPort[] ports = [new("127.0.0.1", "8081", "80/tcp"), new("", "9000", "9000/udp")];
        var inventory = Inventory(Container(webId, mode: "data", networks: ["data"], ports: ports));

        var disconnect = NetworkAttachmentPlanner.Plan(inventory, Disconnect(webId), capable);
        var connect = NetworkAttachmentPlanner.Plan(
            Inventory(Container(webId, ports: ports)), Connect(webId), capable);

        Assert.True(disconnect.IsExecutable);
        Assert.Equal(ports, disconnect.PublishedPorts);
        Assert.Empty(connect.PublishedPorts);
    }

    [Fact]
    public void ASecondCheckMatchesOnlyWhenTheSessionTheIdsTheNamesTheStateAndTheConsequencesAreTheSame()
    {
        NetworkPublishedPort[] ports = [new("127.0.0.1", "8081", "80/tcp")];
        NetworkAttachmentPlan Reviewed(Func<NetworkContainerFact, NetworkContainerFact>? change = null)
        {
            var container = Container(webId, mode: "data", networks: ["data"], ports: ports);
            return NetworkAttachmentPlanner.Plan(
                Inventory(change?.Invoke(container) ?? container), Disconnect(webId), capable);
        }

        var reviewed = Reviewed();

        Assert.True(reviewed.IsExecutable);
        Assert.True(reviewed.IsLastNetwork);
        Assert.True(reviewed.Matches(Reviewed()));
        Assert.False(reviewed.Matches(Reviewed(container => container with { State = "exited" })));
        Assert.False(reviewed.Matches(Reviewed(container => container with { Name = "web2" })));
        Assert.False(reviewed.Matches(Reviewed(container => container with { PublishedPorts = [] })));
        Assert.False(reviewed.Matches(Reviewed(container => container with
        {
            PublishedPorts = [new("127.0.0.1", "8082", "80/tcp")]
        })));
        Assert.False(reviewed.Matches(Reviewed(container => container with { Networks = ["data", "other"] })));
    }

    [Fact]
    public void ThePlanKeepsWhetherTheNetworkIsInternalAndAChangeOfItEndsTheSecondCheck()
    {
        var open = NetworkAttachmentPlanner.Plan(Inventory(), Connect(webId), capable);
        var internalOnly = NetworkAttachmentPlanner.Plan(
            InventoryOf([InternalNet("data", dataId)]), Connect(webId), capable);

        Assert.False(open.IsInternal);
        Assert.True(internalOnly.IsInternal);
        Assert.False(open.Matches(internalOnly));
        Assert.False(internalOnly.Matches(open));
        Assert.True(internalOnly.Matches(NetworkAttachmentPlanner.Plan(
            InventoryOf([InternalNet("data", dataId)]), Connect(webId), capable)));
    }

    // ---- the service ----

    [Fact]
    public async Task ConnectReadsAgainThenRunsExactlyOneCommandForTheExactRequest()
    {
        var request = Connect(webId, "web");
        var port = new FakePort(Inventory());

        var result = await new NetworkMutationService(port).ConnectAsync(
            NetworkAttachmentPlanner.Plan(Inventory(), request, capable), new(session, request), capable, default);

        Assert.Equal(NetworkMutationStatus.Succeeded, result.Status);
        Assert.False(result.WasCanceled);
        Assert.Equal(["read", "connect:" + dataId + ":" + webId + ":web"], port.Events);
        Assert.Equal([request], port.Requests);
        Assert.Equal([session], port.Sessions);
    }

    [Fact]
    public async Task DisconnectReadsAgainThenRunsExactlyOneCommandForTheExactRequest()
    {
        var request = Disconnect(webId);
        var inventory = OnNetwork("endpoint");
        var port = new FakePort(inventory);

        var result = await new NetworkMutationService(port).DisconnectAsync(
            NetworkAttachmentPlanner.Plan(inventory, request, capable), new(session, request), capable, default);

        Assert.Equal(NetworkMutationStatus.Succeeded, result.Status);
        Assert.Equal(["read", "disconnect:" + dataId + ":" + webId + ":"], port.Events);
    }

    [Fact]
    public async Task APlanOfTheOtherActionABlockedPlanOrAnotherConsentNeverReachesTheRuntime()
    {
        var connect = Connect(webId, "web");
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), connect, capable);
        var blocked = NetworkAttachmentPlanner.Plan(OnNetwork("endpoint"), connect, capable);
        var port = new FakePort(Inventory(), Inventory(), Inventory(), Inventory(), Inventory());
        var service = new NetworkMutationService(port);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DisconnectAsync(
            plan, new(session, connect), capable, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConnectAsync(
            blocked, new(session, connect), capable, default));
        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() => service.ConnectAsync(
            plan, null, capable, default));
        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() => service.ConnectAsync(
            plan, new(session, Connect(webId, "other")), capable, default));
        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() => service.ConnectAsync(
            plan, new(session, Connect(dbId, "web")), capable, default));
        await Assert.ThrowsAsync<NetworkMutationConsentRequiredException>(() => service.ConnectAsync(
            plan, new(new RuntimeSession(8, "Other"), connect), capable, default));

        Assert.Empty(port.Events);
    }

    [Fact]
    public async Task AChangeBetweenTheReviewAndTheCommandEndsBeforeTheCommandAndSaysThatNothingRan()
    {
        NetworkPublishedPort[] ports = [new("127.0.0.1", "8081", "80/tcp")];
        var reviewedInventory = Inventory(Container(webId, mode: "data", networks: ["data"], ports: ports));
        var request = Disconnect(webId);
        var plan = NetworkAttachmentPlanner.Plan(reviewedInventory, request, capable);
        var changes = new Dictionary<string, NetworkMutationInventory>
        {
            ["state"] = Inventory(Container(webId, mode: "data", networks: ["data"], state: "exited", ports: ports)),
            ["name"] = Inventory(Container(webId, name: "renamed", mode: "data", networks: ["data"], ports: ports)),
            ["ports"] = Inventory(Container(webId, mode: "data", networks: ["data"])),
            ["second network"] = InventoryOf([Net("data", dataId), Net("other", otherId)],
                Container(webId, mode: "data", networks: ["data", "other"], ports: ports)),
            // Someone else disconnected it: the entry is gone and the mode still names the network.
            ["no longer connected"] = Inventory(Container(webId, mode: "data", networks: [], ports: ports)),
            ["container gone"] = Inventory(Container(dbId, name: "db")),
            ["network gone"] = InventoryOf([], Container(webId, mode: "data", networks: ["data"], ports: ports)),
            ["session"] = reviewedInventory with { Session = new RuntimeSession(8, "Other") },
            ["containers unknown"] = reviewedInventory with { Containers = null }
        };

        foreach (var (label, fresh) in changes)
        {
            var port = new FakePort(fresh);

            var result = await new NetworkMutationService(port).DisconnectAsync(
                plan, new(session, request), capable, default);

            Assert.True(NetworkMutationStatus.NotAttempted == result.Status, label);
            Assert.False(result.WasCanceled, label);
            Assert.True(port.Events.SequenceEqual(["read"]), label);
        }
    }

    [Fact]
    public async Task AConnectIsStoppedWhenTheContainerJoinedTheNetworkMeanwhile()
    {
        var request = Connect(webId);
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), request, capable);
        var port = new FakePort(OnNetwork("endpoint"));

        var result = await new NetworkMutationService(port).ConnectAsync(plan, new(session, request), capable, default);

        Assert.Equal(NetworkMutationStatus.NotAttempted, result.Status);
        Assert.Equal(["read"], port.Events);
    }

    [Fact]
    public async Task AFailedReadEndsBeforeTheCommandWithoutLeakingItsMessage()
    {
        var request = Connect(webId);
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), request, capable);
        var port = new FakePort { ReadError = new IOException("private") };

        var result = await new NetworkMutationService(port).ConnectAsync(plan, new(session, request), capable, default);

        Assert.Equal(NetworkMutationStatus.NotAttempted, result.Status);
        Assert.DoesNotContain("private", result.Message, StringComparison.Ordinal);
        Assert.Equal(["read"], port.Events);
    }

    [Theory]
    [InlineData(NetworkMutationPortStatus.Failed, NetworkMutationStatus.Failed)]
    [InlineData(NetworkMutationPortStatus.Unknown, NetworkMutationStatus.Unknown)]
    [InlineData(NetworkMutationPortStatus.Succeeded, NetworkMutationStatus.Succeeded)]
    public async Task TheServiceMapsTheOutcomeOfTheOneCommand(
        NetworkMutationPortStatus portStatus, NetworkMutationStatus expected)
    {
        var request = Connect(webId);
        var port = new FakePort(Inventory()) { Status = portStatus };

        var result = await new NetworkMutationService(port).ConnectAsync(
            NetworkAttachmentPlanner.Plan(Inventory(), request, capable), new(session, request), capable, default);

        Assert.Equal(expected, result.Status);
        Assert.Equal(1, port.Events.Count(value => value.StartsWith("connect:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ATimeoutAndALostProcessAreUnknownAndNeverRunTwice()
    {
        var request = Connect(webId);
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), request, capable);
        foreach (Exception error in new Exception[] { new TimeoutException("private"), new IOException("private") })
        {
            var port = new FakePort(Inventory()) { CommandError = error };

            var result = await new NetworkMutationService(port).ConnectAsync(
                plan, new(session, request), capable, default);

            Assert.Equal(NetworkMutationStatus.Unknown, result.Status);
            Assert.DoesNotContain("private", result.Message, StringComparison.Ordinal);
            Assert.Equal(1, port.Events.Count(value => value.StartsWith("connect:", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task CancelingBeforeTheCommandChangesNothingAndCancelingDuringItStaysUnknown()
    {
        var request = Connect(webId);
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), request, capable);

        using var before = new CancellationTokenSource();
        before.Cancel();
        var idle = new FakePort(Inventory());
        var notAttempted = await new NetworkMutationService(idle).ConnectAsync(
            plan, new(session, request), capable, before.Token);

        using var during = new CancellationTokenSource();
        var running = new FakePort(Inventory()) { OnCommand = during.Cancel };
        var unknown = await new NetworkMutationService(running).ConnectAsync(
            plan, new(session, request), capable, during.Token);

        Assert.Equal(NetworkMutationStatus.NotAttempted, notAttempted.Status);
        Assert.True(notAttempted.WasCanceled);
        Assert.Empty(idle.Events);
        Assert.Equal(NetworkMutationStatus.Unknown, unknown.Status);
        Assert.True(unknown.WasCanceled);
    }

    [Fact]
    public async Task AReadThatIsCanceledEndsBeforeTheCommand()
    {
        var request = Connect(webId);
        var plan = NetworkAttachmentPlanner.Plan(Inventory(), request, capable);
        using var source = new CancellationTokenSource();
        var port = new FakePort(Inventory()) { OnRead = source.Cancel, ReadError = new OperationCanceledException() };

        var result = await new NetworkMutationService(port).ConnectAsync(
            plan, new(session, request), capable, source.Token);

        Assert.Equal(NetworkMutationStatus.NotAttempted, result.Status);
        Assert.True(result.WasCanceled);
        Assert.Equal(["read"], port.Events);
    }

    // ---- the client ----

    [Theory]
    [InlineData(0, "", "", NetworkMutationPortStatus.Succeeded)]
    [InlineData(0, "\r\n", "", NetworkMutationPortStatus.Succeeded)]
    [InlineData(0, "", "a warning", NetworkMutationPortStatus.Succeeded)]
    [InlineData(0, "something", "", NetworkMutationPortStatus.Unknown)]
    [InlineData(0, "data", "", NetworkMutationPortStatus.Unknown)]
    [InlineData(0, "x", "", NetworkMutationPortStatus.Unknown)]
    [InlineData(0, "ok", "", NetworkMutationPortStatus.Unknown)]
    [InlineData(0, "0", "", NetworkMutationPortStatus.Unknown)]
    [InlineData(0, " \t", "", NetworkMutationPortStatus.Succeeded)]
    [InlineData(1, "", "", NetworkMutationPortStatus.Failed)]
    [InlineData(1, "", "Error code: Wslc/ERROR_ALREADY_EXISTS", NetworkMutationPortStatus.Failed)]
    [InlineData(5, "data", "", NetworkMutationPortStatus.Failed)]
    public async Task TheClientTrustsOnlyAnExitCodeOfZeroWithAnEmptyOutput(
        int exitCode, string output, string error, NetworkMutationPortStatus expected)
    {
        var runner = new FakeRunner(new CommandResult(exitCode, output, error));
        var client = new WslcClient(runner);

        var connect = await client.ConnectNetworkAsync(session, Connect(webId, "web"), capable, default);
        var disconnect = await client.DisconnectNetworkAsync(session, Disconnect(webId), capable, default);

        Assert.Equal(expected, connect);
        Assert.Equal(expected, disconnect);
        Assert.Equal([
            ["--session", "Dev & Test", "network", "connect", "--network-alias", "web", dataId, webId],
            ["--session", "Dev & Test", "network", "disconnect", dataId, webId]], runner.Arguments);
    }

    [Fact]
    public async Task TheClientDoesNotRunACommandForARuntimeThatIsTooOldOrARequestThatIsNotValid()
    {
        var runner = new FakeRunner(new CommandResult(0, "", ""));
        var client = new WslcClient(runner);

        await Assert.ThrowsAsync<NotSupportedException>(() => client.ConnectNetworkAsync(
            session, Connect(webId), capable with { ClientVersion = "3.0.5" }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DisconnectNetworkAsync(
            session, Disconnect("web"), capable, default));

        Assert.Empty(runner.Arguments);
    }

    [Fact]
    public async Task TheClientDoesNotRunTheCommandAgainAfterATimeout()
    {
        var runner = new FakeRunner(new TimeoutException("WSLc did not finish within 60 seconds."));

        await Assert.ThrowsAsync<TimeoutException>(() => new WslcClient(runner).ConnectNetworkAsync(
            session, Connect(webId), capable, default));

        Assert.Single(runner.Arguments);
    }

    // ---- the fixtures ----

    private static NetworkContainerFact Container(
        string id, string name = "web", string state = "running", string mode = "bridge",
        string[]? networks = null, NetworkPublishedPort[]? ports = null) =>
        new(id, name, state, mode, networks ?? ["bridge"], ports ?? []);

    private static NetworkMutationInventoryItem Net(string name, string id, params string[] endpoints) =>
        Network(name, id, false, endpoints);

    private static NetworkMutationInventoryItem InternalNet(string name, string id, params string[] endpoints) =>
        Network(name, id, true, endpoints);

    private static NetworkMutationInventoryItem Network(string name, string id, bool internalOnly, string[] endpoints) =>
        new(new NetworkInspect
        {
            Id = id, Name = name, Created = "", Driver = "bridge", Scope = "local", EnableIPv4 = true,
            EnableIPv6 = false, Internal = internalOnly, Attachable = false, Ingress = false, ConfigOnly = false,
            ConfigFrom = new() { Network = "" }, IPAM = new() { Driver = "default", Options = [] },
            Options = [], Labels = [],
            Containers = endpoints.ToDictionary(endpoint => endpoint, endpoint => new NetworkContainer
            {
                Name = "web", EndpointID = "", MacAddress = "", IPv4Address = "", IPv6Address = ""
            }),
            Status = JsonSerializer.SerializeToElement(new { })
        }, endpoints.Length);

    // A list with the network "data" and, unless the test gives its own, the containers "web" and "db", neither on it.
    private static NetworkMutationInventory Inventory(params NetworkContainerFact[] containers) =>
        InventoryOf([Net("data", dataId)], containers);

    private static NetworkMutationInventory InventoryOf(
        NetworkMutationInventoryItem[] networks, params NetworkContainerFact[] containers) =>
        new(session, networks, containers.Length > 0 ? containers : [Container(webId), Container(dbId, name: "db")]);

    // The container "web" on the network "data", in one of the three ways that the list can show it.
    private static NetworkMutationInventory OnNetwork(string way) => way switch
    {
        "endpoint" => InventoryOf([Net("data", dataId, webId)], Container(webId, mode: "bridge", networks: ["bridge"])),
        "networks-name" => Inventory(Container(webId, networks: ["data"])),
        "networks-id" => Inventory(Container(webId, networks: [dataId])),
        _ => throw new ArgumentOutOfRangeException(nameof(way))
    };

    private sealed class FakePort : INetworkMutationPort
    {
        private readonly Queue<NetworkMutationInventory> reads;

        public FakePort(params NetworkMutationInventory[] inventories) => reads = new(inventories);

        public List<string> Events { get; } = [];
        public List<NetworkAttachmentRequest> Requests { get; } = [];
        public List<RuntimeSession> Sessions { get; } = [];
        public NetworkMutationPortStatus Status { get; init; } = NetworkMutationPortStatus.Succeeded;
        public Exception? CommandError { get; init; }
        public Exception? ReadError { get; init; }
        public Action? OnCommand { get; init; }
        public Action? OnRead { get; init; }

        public Task<NetworkMutationInventory> ReadNetworkInventoryAsync(
            RuntimeSession target, RuntimeCapabilityContext context, CancellationToken cancellationToken)
        {
            Events.Add("read");
            OnRead?.Invoke();
            return ReadError is { } error
                ? Task.FromException<NetworkMutationInventory>(error)
                : Task.FromResult(reads.Dequeue());
        }

        public Task<NetworkMutationPortStatus> ConnectNetworkAsync(
            RuntimeSession target, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) => Command("connect", target, request);

        public Task<NetworkMutationPortStatus> DisconnectNetworkAsync(
            RuntimeSession target, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) => Command("disconnect", target, request);

        private Task<NetworkMutationPortStatus> Command(
            string verb, RuntimeSession target, NetworkAttachmentRequest request)
        {
            Events.Add($"{verb}:{request.NetworkId}:{request.ContainerId}:{request.Alias}");
            Requests.Add(request);
            Sessions.Add(target);
            OnCommand?.Invoke();
            return CommandError is { } error ? Task.FromException<NetworkMutationPortStatus>(error) : Task.FromResult(Status);
        }

        public Task<NetworkMutationPortStatus> RemoveNetworkAsync(
            RuntimeSession target, string exactFullNetworkId, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Connecting a container must never remove a network.");

        public Task<ResourceCreatePortStatus> CreateNetworkAsync(
            RuntimeSession target, NetworkCreateRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Connecting a container must never create a network.");
    }

    private sealed class FakeRunner : ICommandRunner
    {
        private readonly CommandResult? result;
        private readonly Exception? error;

        public FakeRunner(CommandResult result) => this.result = result;
        public FakeRunner(Exception error) => this.error = error;

        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            return error is not null ? Task.FromException<CommandResult>(error) : Task.FromResult(result!);
        }
    }
}
