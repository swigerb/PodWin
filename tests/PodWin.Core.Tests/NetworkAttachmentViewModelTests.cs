using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NetworkAttachmentViewModelTests
{
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeCapabilityContext older = new(
        "3.0.5", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string dataId = new('a', 64);
    private static readonly string otherId = new('b', 64);
    private static readonly string webId = new('1', 64);
    private static readonly string dbId = new('2', 64);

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
                Name = endpoint == dbId ? "db" : endpoint == webId ? "web" : "endpoint",
                EndpointID = "", MacAddress = "", IPv4Address = "", IPv6Address = ""
            }),
            Status = JsonSerializer.SerializeToElement(new { })
        }, endpoints.Length);

    private static NetworkContainerFact Ctr(
        string id, string name, string state = "running", string mode = "bridge", string[]? networks = null,
        NetworkPublishedPort[]? ports = null) =>
        new(id, name, state, mode, networks ?? ["bridge"], ports ?? []);

    private static NetworkMutationInventory Inv(NetworkMutationInventoryItem[] networks, params NetworkContainerFact[] containers) =>
        new(session, networks, containers);

    // The network "data" has the container "db" and not the container "web".
    private static NetworkMutationInventory Base(bool webOnData = false) => Inv(
        [Net("data", dataId, webOnData ? [dbId, webId] : [dbId])],
        Ctr(webId, "web", mode: webOnData ? "data" : "bridge", networks: webOnData ? ["data"] : ["bridge"]),
        Ctr(dbId, "db", mode: "data", networks: ["data"]));

    private sealed class Clock
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        public void Advance() => Now = Now.AddMinutes(5);
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target { get; set; } = session;

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken token) =>
            throw new InvalidOperationException("The attach flow reads through the mutation inventory.");
    }

    private sealed class Consent : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession exactTarget, CancellationToken token) => Task.FromResult(true);
    }

    private static NetworksViewModel Model(
        NetworkMutationInventory inventory, Clock? clock = null, RuntimeCapabilityContext? context = null, Reader? reader = null)
    {
        clock ??= new();
        var model = new NetworksViewModel(LocalizationTests.English, reader ?? new Reader(), () => true, () => clock.Now);
        model.SetSessionConnected(session);
        model.UpdateAvailability();
        model.Apply(inventory, context ?? capable);
        return model;
    }

    private static NetworkListItem Row(NetworksViewModel model, string name) => model.Items.Single(item => item.Name == name);

    private static NetworkAttachmentRequest Connect(string container = "", string alias = "") =>
        new(NetworkAttachmentAction.Connect, dataId, container.Length == 0 ? webId : container, alias);

    private static NetworkAttachmentRequest Disconnect(string container = "") =>
        new(NetworkAttachmentAction.Disconnect, dataId, container.Length == 0 ? dbId : container);

    private static async Task<T> Run<T>(NetworksViewModel model, Func<Task<T>> operation)
    {
        model.IsOperationRunning = true;
        try
        {
            return await operation();
        }
        finally
        {
            model.IsOperationRunning = false;
        }
    }

    private sealed class Flow
    {
        public List<string> Events { get; } = [];
        public ConsentContent? Review { get; private set; }
        public NetworkAttachmentPlan? Plan { get; private set; }
        public NetworkAttachmentConsent? Consent { get; private set; }
        public bool Accept { get; init; } = true;
        public NetworkMutationStatus Status { get; init; } = NetworkMutationStatus.Succeeded;
        public Exception? ExecuteError { get; init; }
        public Func<NetworkMutationInventory>? Fresh { get; init; }
        public Action? OnReview { get; init; }

        public Task<bool> Confirm(ConsentContent content, CancellationToken token)
        {
            Events.Add("confirm");
            Review = content;
            OnReview?.Invoke();
            return Task.FromResult(Accept);
        }

        public Task<NetworkMutationExecutionResult> Execute(
            NetworkAttachmentPlan plan, NetworkAttachmentConsent consent, CancellationToken token)
        {
            Events.Add("execute");
            Plan = plan;
            Consent = consent;
            return ExecuteError is { } error
                ? Task.FromException<NetworkMutationExecutionResult>(error)
                : Task.FromResult(new NetworkMutationExecutionResult(Status, false, ""));
        }

        public Task<NetworkMutationInventory> Read(CancellationToken token)
        {
            Events.Add("read");
            return Fresh is { } fresh ? Task.FromResult(fresh()) : Task.FromException<NetworkMutationInventory>(new IOException("private"));
        }
    }

    private static Task<bool> Change(NetworksViewModel model, NetworkAttachmentRequest request, Flow flow, CancellationToken token = default) =>
        Run(model, () => request.Action == NetworkAttachmentAction.Connect
            ? model.ConnectAsync(request, flow.Confirm, flow.Execute, flow.Read, capable, token)
            : model.DisconnectAsync(request, flow.Confirm, flow.Execute, flow.Read, capable, token));

    // ---- what the rows offer ----

    [Fact]
    public void AnOrdinaryNetworkOffersBothActionsWithAnIdOfItsOwnForEachControl()
    {
        var model = Model(Inv([Net("data", dataId, dbId), Net("other", otherId)], Ctr(webId, "web"), Ctr(dbId, "db", mode: "data", networks: ["data"])));

        var data = Row(model, "data");
        var other = Row(model, "other");

        Assert.True(data.CanConnect);
        Assert.True(data.CanDisconnect);
        Assert.Equal("", data.ConnectUnavailableReason + data.DisconnectUnavailableReason);
        Assert.True(other.CanConnect);
        Assert.False(other.CanDisconnect);
        Assert.Equal("No container is connected to this network.", other.DisconnectUnavailableReason);
        var ids = new[] { data, other }.SelectMany(row => new[]
            { row.ActionsAutomationId, row.DeleteAutomationId, row.ConnectAutomationId, row.ConnectReasonAutomationId,
              row.DisconnectAutomationId, row.DisconnectReasonAutomationId }).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.StartsWith("NetworkConnect_", data.ConnectAutomationId, StringComparison.Ordinal);
        Assert.StartsWith("NetworkDisconnect_", data.DisconnectAutomationId, StringComparison.Ordinal);
        var endpoint = Assert.Single(data.Endpoints);
        Assert.True(endpoint.CanDisconnect);
        Assert.StartsWith("NetworkEndpointDisconnect_", endpoint.DisconnectAutomationId, StringComparison.Ordinal);
        Assert.Contains("db", endpoint.DisconnectAccessibleName, StringComparison.Ordinal);
        Assert.Contains("data", endpoint.DisconnectAccessibleName, StringComparison.Ordinal);
        Assert.Contains(dbId, endpoint.DisconnectAccessibleName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("host")]
    [InlineData("none")]
    public void TheHostAndNoneNetworksNeverOfferEitherAction(string name)
    {
        var model = Model(Inv([Net(name, dataId)], Ctr(webId, "web")));
        var row = Row(model, name);

        Assert.False(row.CanConnect);
        Assert.False(row.CanDisconnect);
        const string reason = "WSLc keeps the host and none networks for its own use.";
        Assert.Equal(reason, row.ConnectUnavailableReason);
        Assert.Equal(reason, row.DisconnectUnavailableReason);
        Assert.Null(model.AttachmentPicker(row, NetworkAttachmentAction.Connect));
    }

    [Fact]
    public void ARuntimeOlderThan310ClosesBothActionsAndNamesTheVersion()
    {
        var model = Model(Base(), context: older);
        var row = Row(model, "data");

        Assert.False(row.CanConnect);
        Assert.False(row.CanDisconnect);
        Assert.Equal("Connecting and disconnecting need WSLc 3.1.0 or later.", row.ConnectUnavailableReason);
        Assert.Equal(row.ConnectUnavailableReason, row.DisconnectUnavailableReason);
        Assert.False(Assert.Single(row.Endpoints).CanDisconnect);
        Assert.Equal(row.ConnectUnavailableReason, Assert.Single(row.Endpoints).DisconnectUnavailableReason);
    }

    [Fact]
    public void ContainersThatCouldNotBeReadClosesBothActionsAndSaysSoInsteadOfOfferingAnEmptyList()
    {
        var model = Model(Base() with { Containers = null });
        var row = Row(model, "data");

        Assert.False(row.CanConnect);
        Assert.False(row.CanDisconnect);
        Assert.Equal("PodWin couldn't read the containers of this session. Refresh to try again.", row.ConnectUnavailableReason);
        Assert.Equal(row.ConnectUnavailableReason, row.DisconnectUnavailableReason);
    }

    [Fact]
    public void WhenNoContainerCanJoinOrLeaveTheRowSaysWhy()
    {
        var model = Model(Inv([Net("data", dataId)],
            Ctr(webId, "web", mode: "host", networks: ["host"]),
            Ctr(dbId, "db", mode: "data", networks: ["data"])));
        var row = Row(model, "data");

        Assert.False(row.CanConnect);
        Assert.Equal("Every container is already on this network, or has a network mode that can't join another network.",
            row.ConnectUnavailableReason);
        Assert.True(row.CanDisconnect);
    }

    [Fact]
    public void AnEndpointWhoseContainerIsNotInTheListCannotBeDisconnectedAndSaysWhy()
    {
        var model = Model(Inv([Net("data", dataId, dbId, new string('9', 64))], Ctr(dbId, "db", mode: "data", networks: ["data"])));

        var endpoints = Row(model, "data").Endpoints;

        Assert.True(endpoints.Single(item => item.Id == dbId).CanDisconnect);
        var unknown = endpoints.Single(item => item.Id != dbId);
        Assert.False(unknown.CanDisconnect);
        Assert.Equal("PodWin can't find this container in the session's list, so it can't disconnect it. Refresh to read the list again.",
            unknown.DisconnectUnavailableReason);
        Assert.False(model.CanStartDisconnect(unknown));
    }

    [Fact]
    public void ARowWhoseEndpointsAreAllMissingFromTheContainerListDoesNotClaimThatNoContainerIsConnected()
    {
        var model = Model(Inv([Net("data", dataId, dbId)]));
        var row = Row(model, "data");

        Assert.False(row.CanDisconnect);
        Assert.Equal(
            "The containers of this network aren't in the list. Refresh the list.",
            row.DisconnectUnavailableReason);
        Assert.Equal("No container is connected to this network.", Row(Model(Inv([Net("data", dataId)])), "data").DisconnectUnavailableReason);
    }

    [Fact]
    public void EveryActionWaitsForAnotherOperationOfTheWindowAndAnOpenEndpointListFollowsIt()
    {
        var model = Model(Base(webOnData: true));
        var row = Row(model, "data");
        var endpoint = row.Endpoints[0];

        Assert.True(model.CanStartConnect(row) || row.CanConnect is false);
        Assert.True(model.CanStartDisconnect(row));
        Assert.True(model.CanStartDisconnect(endpoint));
        Assert.True(endpoint.Gate.IsClear);
        Assert.NotNull(model.AttachmentPicker(row, NetworkAttachmentAction.Disconnect));

        model.IsOperationRunning = true;

        Assert.False(model.CanStartConnect(row));
        Assert.False(model.CanStartDisconnect(row));
        Assert.False(model.CanStartDisconnect(endpoint));
        Assert.False(endpoint.Gate.IsClear);
        Assert.Null(model.AttachmentPicker(row, NetworkAttachmentAction.Disconnect));
        Assert.Null(model.AttachmentPicker(row, NetworkAttachmentAction.Connect));
        Assert.Same(endpoint.Gate, Row(model, "data").Endpoints[0].Gate);

        model.IsOperationRunning = false;

        Assert.True(endpoint.Gate.IsClear);
        Assert.True(model.CanStartDisconnect(row));
    }

    [Fact]
    public void ARowOfAListThatIsNoLongerCurrentIsNotOfferedAnActionAndSaysWhy()
    {
        var reader = new Reader();
        var model = Model(Base(), reader: reader);
        var row = Row(model, "data");
        Assert.True(model.CanStartConnect(row));

        model.SetSessionConnected(null);

        Assert.False(model.CanStartConnect(row));
        Assert.Null(model.AttachmentPicker(row, NetworkAttachmentAction.Connect));
        var rebuilt = Row(model, "data");
        const string reason = "Connect to the exact session before changing the containers of this network.";
        Assert.False(rebuilt.CanConnect);
        Assert.False(rebuilt.CanDisconnect);
        Assert.Equal(reason, rebuilt.ConnectUnavailableReason);
        Assert.Equal(reason, rebuilt.DisconnectUnavailableReason);
        Assert.False(Assert.Single(rebuilt.Endpoints).CanDisconnect);
        Assert.Equal(reason, Assert.Single(rebuilt.Endpoints).DisconnectUnavailableReason);
    }

    [Fact]
    public async Task AReadWithoutTheConnectionOffersNoActionAndSaysWhyForEveryControl()
    {
        var reader = new ListReader(Net("data", dataId, dbId).Network);
        var model = new NetworksViewModel(LocalizationTests.English, reader, () => true, () => DateTimeOffset.UnixEpoch);
        model.UpdateAvailability();

        await model.RefreshAsync(capable, new Consent(), null, default);

        Assert.Equal(NetworkInventoryState.Ready, model.State);
        AssertEveryClosedControlSaysWhy(model);
        Assert.Equal("Connect to the exact session before changing the containers of this network.",
            Row(model, "data").ConnectUnavailableReason);
    }

    [Fact]
    public async Task ARowWhoseListIsNotTheListOfTheConnectedSessionSaysSoInsteadOfStayingSilent()
    {
        var model = Model(Base());
        model.Apply(Base() with { Session = new RuntimeSession(71, "Other") }, capable);

        AssertEveryClosedControlSaysWhy(model);
        Assert.Equal("The network list isn't current. Refresh it, then try again.", Row(model, "data").ConnectUnavailableReason);
    }

    [Fact]
    public void NoControlThatIsOffIsOffWithoutAReasonInAnyStateTheListCanBeIn()
    {
        NetworksViewModel[] models =
        [
            Model(Base()),
            Model(Base(webOnData: true)),
            Model(Inv([Net("host", dataId, dbId), Net("none", otherId)], Ctr(webId, "web"), Ctr(dbId, "db", mode: "host", networks: ["host"]))),
            Model(Base(), context: older),
            Model(Base() with { Containers = null }),
            Model(Inv([Net("data", dataId, dbId, new string('9', 64))], Ctr(dbId, "db", mode: "data", networks: ["data"]))),
            Model(Inv([Net("data", dataId)], Ctr(webId, "web", mode: "container:abc", networks: []))),
            Model(Inv([Net("data", dataId, dbId)], Ctr(dbId, "db", mode: "data", networks: ["data"]))),
            Model(Inv([Net("data", dataId, dbId), Net("none", otherId)])),
        ];
        var disconnected = Model(Base());
        disconnected.SetSessionConnected(null);

        foreach (var model in models.Append(disconnected))
            AssertEveryClosedControlSaysWhy(model);
    }

    private static void AssertEveryClosedControlSaysWhy(NetworksViewModel model)
    {
        Assert.NotEmpty(model.Items);
        foreach (var row in model.Items)
        {
            Assert.True(row.CanConnect || row.ConnectUnavailableReason.Length > 0, $"{row.Name}: Connect is off without a reason.");
            Assert.True(row.CanDisconnect || row.DisconnectUnavailableReason.Length > 0, $"{row.Name}: Disconnect is off without a reason.");
            foreach (var endpoint in row.Endpoints)
                Assert.True(endpoint.CanDisconnect || endpoint.DisconnectUnavailableReason.Length > 0,
                    $"{row.Name}/{endpoint.Name}: the endpoint's Disconnect is off without a reason.");
        }
    }

    private sealed class ListReader(params NetworkInspect[] networks) : INetworkReader
    {
        public RuntimeSession? Target { get; } = session;

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<NetworkInspect>>(networks);
    }

    // ---- the dialog ----

    [Fact]
    public void TheConnectDialogListsTheContainersThatAreNotOnTheNetworkAndSaysWhyOnesCannotBeChosen()
    {
        var model = Model(Inv([Net("data", dataId, dbId)],
            Ctr(webId, "web"), Ctr(dbId, "db", mode: "data", networks: ["data"]),
            Ctr(new string('3', 64), "shared", mode: "container:abc", networks: []),
            Ctr(new string('4', 64), "isolated", mode: "none", networks: ["none"]),
            Ctr(new string('5', 64), "hosted", mode: "host", networks: ["host"]),
            Ctr(new string('1', 12) + new string('7', 52), "web-twin")));

        var picker = model.AttachmentPicker(Row(model, "data"), NetworkAttachmentAction.Connect)!;

        Assert.Equal(["hosted", "isolated", "shared", "web", "web-twin"], picker.Candidates.Select(candidate => candidate.Name));
        Assert.Equal("Connect container", picker.Title);
        Assert.Equal("Connect a container to data", picker.AccessibleName);
        Assert.Equal("Network: data", picker.NetworkLine);
        Assert.Equal(["Uses the host network, so it can't join another network.",
            "Uses no network, so it can't join another network.",
            "Shares the network of another container, so it can't join another network.", "", ""],
            picker.Candidates.Select(candidate => candidate.Reason));
        Assert.Equal([false, false, false, true, true], picker.Candidates.Select(candidate => candidate.CanChoose));
        // Two containers whose IDs share their first 12 characters still get their own automation IDs.
        var web = picker.Candidates.Single(candidate => candidate.Name == "web");
        var twin = picker.Candidates.Single(candidate => candidate.Name == "web-twin");
        Assert.Equal("NetworkAttachCandidate_111111111111", web.AutomationId);
        Assert.Equal("NetworkAttachCandidate_111111111111_2", twin.AutomationId);
        Assert.Equal("web, ID 111111111111, running", web.AccessibleName);
        Assert.Equal("hosted, ID 555555555555, running. Can't be chosen: Uses the host network, so it can't join another network.",
            picker.Candidates[0].AccessibleName);
        Assert.Equal(dataId, picker.Request.NetworkId);
    }

    [Fact]
    public void TheDisconnectDialogListsOnlyTheContainersThatAreOnTheNetwork()
    {
        var model = Model(Base(webOnData: true));

        var picker = model.AttachmentPicker(Row(model, "data"), NetworkAttachmentAction.Disconnect)!;

        Assert.Equal(["db", "web"], picker.Candidates.Select(candidate => candidate.Name));
        Assert.All(picker.Candidates, candidate => Assert.True(candidate.CanChoose));
        Assert.Equal("Disconnect container", picker.Title);
        Assert.Equal("Disconnect a container from data", picker.AccessibleName);
        Assert.Equal("Network: data", picker.NetworkLine);
        Assert.False(picker.IsAliasVisible);
        Assert.False(picker.IsAliasNoteVisible);
    }

    // A title with the name of the network wraps, and the template keeps two lines of it, so a name of 255 characters
    // pushed the buttons and the reason that Review is off out of the window and was cut off itself. The title is the same
    // for every network. The name is in the first line of the scrolling body and in the accessible name.
    [Theory]
    [InlineData(NetworkAttachmentAction.Connect, "Connect container", "Connect a container to ")]
    [InlineData(NetworkAttachmentAction.Disconnect, "Disconnect container", "Disconnect a container from ")]
    public void ALongNetworkNameIsInTheBodyAndTheAccessibleNameAndNeverInTheTitle(
        NetworkAttachmentAction action, string title, string namePrefix)
    {
        var longName = new string('n', 255);
        var model = Model(Inv([Net(longName, dataId, dbId)],
            Ctr(webId, "web"), Ctr(dbId, "db", mode: longName, networks: [longName])));

        var picker = model.AttachmentPicker(Row(model, longName), action)!;

        Assert.Equal(title, picker.Title);
        Assert.Equal(namePrefix + longName, picker.AccessibleName);
        Assert.Equal("Network: " + longName, picker.NetworkLine);
    }

    [Fact]
    public void EachStateOfTheDialogSaysWhyReviewIsOffAndOnlyAChosenContainerWithAValidAliasEnablesIt()
    {
        var model = Model(Inv([Net("data", dataId)], Ctr(webId, "web"), Ctr(dbId, "db", mode: "host", networks: ["host"])));
        var picker = model.AttachmentPicker(Row(model, "data"), NetworkAttachmentAction.Connect)!;

        Assert.False(picker.IsReviewEnabled);
        Assert.Equal("Choose a container to continue.", picker.ReviewHint);
        Assert.False(picker.Review.HasLink);
        Assert.Null(picker.ReviewContent);

        picker.SelectedCandidate = picker.Candidates.Single(candidate => candidate.Name == "db");
        Assert.False(picker.IsReviewEnabled);
        Assert.Equal("Uses the host network, so it can't join another network.", picker.ReviewHint);

        picker.SelectedCandidate = picker.Candidates.Single(candidate => candidate.Name == "web");
        Assert.True(picker.IsReviewEnabled);
        Assert.Equal("", picker.ReviewHint);
        Assert.Equal(new NetworkAttachmentRequest(NetworkAttachmentAction.Connect, dataId, webId), picker.Request);

        const string invalid = "Use 1 to 63 letters (a to z and A to Z), digits and hyphens (-). Start and end with a letter or digit.";
        foreach (var alias in new[] { "-a", "a-", "a b", "a_b", "ä", "a.b", "a;b", "a=b" })
        {
            picker.Alias = alias;
            Assert.False(picker.IsReviewEnabled);
            Assert.Equal(invalid, picker.Messages.Alias);
            Assert.Equal(FormField.Alias, picker.Review.Field);
            Assert.Equal(["To continue, check this field: Network alias", invalid], picker.CurrentMessages);
        }

        picker.Alias = new string('a', 64);
        Assert.Equal("Use at most 63 characters.", picker.Messages.Alias);
        picker.Alias = "  web-1  ";
        Assert.True(picker.IsReviewEnabled);
        Assert.Equal("web-1", picker.Request.Alias);
        picker.SelectedCandidate = null;
        Assert.False(picker.IsReviewEnabled);
        Assert.Equal("", picker.Request.ContainerId);
    }

    [Fact]
    public void TheDefaultBridgeTakesNoAliasSoTheFieldIsHiddenAndWhatWasTypedIsNeverSent()
    {
        var model = Model(Inv([Net("bridge", dataId)], Ctr(webId, "web", mode: "other", networks: ["other"])));
        var picker = model.AttachmentPicker(Row(model, "bridge"), NetworkAttachmentAction.Connect)!;

        Assert.False(picker.IsAliasVisible);
        Assert.True(picker.IsAliasNoteVisible);
        picker.SelectedCandidate = Assert.Single(picker.Candidates);
        picker.Alias = "typed-before";

        Assert.True(picker.IsReviewEnabled);
        Assert.Equal("", picker.Request.Alias);
    }

    [Fact]
    public void TheReviewOfAConnectNamesBothFullIdsTheStateAndTheAlias()
    {
        var model = Model(Base());
        var picker = model.AttachmentPicker(Row(model, "data"), NetworkAttachmentAction.Connect)!;
        picker.SelectedCandidate = picker.Candidates.Single(candidate => candidate.Name == "web");
        picker.Alias = "front";

        var review = picker.ReviewContent!;

        Assert.Equal("Connect container web to network data?", review.Title);
        Assert.Equal([("Session", "PodWin", false), ("Network", "data", false), ("Network ID", dataId, true),
            ("Container", "web", false), ("Container ID", webId, true), ("State", "running", false), ("Alias", "front", false)],
            review.Fields.Select(field => (field.Label, field.Value, field.Monospace)));
        Assert.Equal("The container can reach the other containers on this network, and they can reach it.\n" +
            "Containers on this network can reach your network and the internet.", review.Explanation);
        Assert.Equal("Connect container", review.PrimaryButton);
        Assert.Equal("Cancel", review.CloseButton);
        Assert.Equal(ConsentTone.Informational, review.Tone);
        Assert.False(ConsentConsequence.ShowsLine(review));
        picker.Alias = "";
        Assert.Equal("None", picker.ReviewContent!.Fields[^1].Value);
    }

    // A container that is only on an internal network reaches your network and the internet once it joins an open one, so
    // the review of a connect says which of the two the network is. A disconnect says neither.
    [Fact]
    public void TheReviewOfAConnectSaysWhatTheNetworkOpensUpAndADisconnectSaysNothingOfIt()
    {
        var model = Model(Inv([InternalNet("data", dataId), Net("other", otherId, dbId)],
            Ctr(webId, "web"), Ctr(dbId, "db", mode: "other", networks: ["other"])));
        string Explanation(string network, NetworkAttachmentAction action, string container)
        {
            var picker = model.AttachmentPicker(Row(model, network), action)!;
            picker.SelectedCandidate = picker.Candidates.Single(candidate => candidate.Name == container);
            return picker.ReviewContent!.Explanation;
        }

        const string connectSentence = "The container can reach the other containers on this network, and they can reach it.";
        Assert.Equal(connectSentence + "\nInternal only is on. Containers on this network can't reach other networks.",
            Explanation("data", NetworkAttachmentAction.Connect, "web"));
        Assert.Equal(connectSentence + "\nContainers on this network can reach your network and the internet.",
            Explanation("other", NetworkAttachmentAction.Connect, "web"));
        var leaving = Explanation("other", NetworkAttachmentAction.Disconnect, "db");
        Assert.DoesNotContain("your network and the internet", leaving, StringComparison.Ordinal);
        Assert.DoesNotContain("Internal only", leaving, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewOfADisconnectNamesTheLastNetworkAndEveryPublishedPort()
    {
        NetworkPublishedPort[] ports = [new("127.0.0.1", "8081", "80/tcp"), new("::1", "8443", "443/tcp"), new("", "5000", "5000/udp")];
        var model = Model(Inv([Net("data", dataId, webId)], Ctr(webId, "web", mode: "data", networks: ["data"], ports: ports)));
        var picker = model.AttachmentPicker(Row(model, "data"), NetworkAttachmentAction.Disconnect)!;
        picker.SelectedCandidate = Assert.Single(picker.Candidates);

        var review = picker.ReviewContent!;

        Assert.Equal("Disconnect container web from network data?", review.Title);
        Assert.Equal("127.0.0.1:8081 → 80/tcp\n[::1]:8443 → 443/tcp\n5000 → 5000/udp", review.Fields[^1].Value);
        Assert.Equal("Published ports", review.Fields[^1].Label);
        Assert.Equal("The container can no longer reach the other containers on this network, and they can no longer reach it.\n" +
            "These published ports may stop answering: 127.0.0.1:8081 → 80/tcp, [::1]:8443 → 443/tcp, 5000 → 5000/udp.",
            review.Explanation);
        // The consent view draws this line above the fields, so the two full IDs never push it out of view.
        Assert.Equal("This is the only network of the container. It loses all network access.", review.Consequence);
        Assert.True(ConsentConsequence.ShowsLine(review));
        Assert.Contains(new ConsentField("Network ID", dataId, true), review.Fields);
        Assert.Contains(new ConsentField("Container ID", webId, true), review.Fields);
        Assert.Equal(ConsentTone.Caution, review.Tone);
        Assert.Equal("Disconnect container", review.PrimaryButton);

        // A container on another network too is not at its last one, and a container without ports names none.
        var model2 = Model(Inv([Net("data", dataId, webId)], Ctr(webId, "web", mode: "data", networks: ["data", "elsewhere"])));
        var picker2 = model2.AttachmentPicker(Row(model2, "data"), NetworkAttachmentAction.Disconnect)!;
        picker2.SelectedCandidate = Assert.Single(picker2.Candidates);
        Assert.Equal("The container can no longer reach the other containers on this network, and they can no longer reach it.",
            picker2.ReviewContent!.Explanation);
        Assert.False(ConsentConsequence.ShowsLine(picker2.ReviewContent));
        Assert.Equal("None", picker2.ReviewContent.Fields[^1].Value);
    }

    // ---- the flows ----

    [Theory]
    [InlineData(NetworkAttachmentAction.Connect)]
    [InlineData(NetworkAttachmentAction.Disconnect)]
    public async Task CancelInTheReviewChangesNothingAndLeavesNoResult(NetworkAttachmentAction action)
    {
        var model = Model(Base(webOnData: action == NetworkAttachmentAction.Disconnect));
        var flow = new Flow { Accept = false };

        var done = await Change(model, action == NetworkAttachmentAction.Connect ? Connect() : Disconnect(), flow);

        Assert.False(done);
        Assert.Equal(["confirm"], flow.Events);
        Assert.False(model.Outcome.IsOpen);
        Assert.NotNull(flow.Review);
    }

    [Theory]
    [InlineData(NetworkAttachmentAction.Connect)]
    [InlineData(NetworkAttachmentAction.Disconnect)]
    public async Task TheReviewThenTheCommandThenOneReadRunInThatOrderWithTheExactRequest(NetworkAttachmentAction action)
    {
        var connect = action == NetworkAttachmentAction.Connect;
        var request = connect ? Connect(alias: "front") : Disconnect(webId);
        var model = Model(Base(webOnData: !connect));
        var flow = new Flow { Fresh = () => Base(webOnData: connect) };

        var done = await Change(model, request, flow);

        Assert.True(done);
        Assert.Equal(["confirm", "execute", "read"], flow.Events);
        Assert.Equal(request, flow.Plan!.Request);
        Assert.Equal(request, flow.Consent!.Request);
        Assert.Equal(session, flow.Consent.Session);
        Assert.Equal(session, flow.Plan.Session);
        Assert.Equal("web", flow.Plan.ContainerName);
        Assert.Equal("data", flow.Plan.NetworkName);
        var verb = connect ? "connected to" : "disconnected from";
        Assert.Equal(new(OutcomeSeverity.Success, $"Container web {verb} data", "Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task ARequestOfTheOtherActionIsRefusedBeforeAnythingRuns()
    {
        var model = Model(Base());
        var flow = new Flow();

        await Assert.ThrowsAsync<ArgumentException>(() => model.ConnectAsync(
            Disconnect(), flow.Confirm, flow.Execute, flow.Read, capable, default));
        await Assert.ThrowsAsync<ArgumentException>(() => model.DisconnectAsync(
            Connect(), flow.Confirm, flow.Execute, flow.Read, capable, default));

        Assert.Empty(flow.Events);
    }

    [Fact]
    public async Task AConnectThatTheListDoesNotShowYetSaysSoOffersARefreshAndAnotherReadSettlesIt()
    {
        var clock = new Clock();
        var model = Model(Base(), clock);
        var flow = new Flow { Fresh = () => Base() };

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Equal(new(OutcomeSeverity.Warning, "Container web connected to data. The list doesn't show it yet.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(), (_, _, _) => Task.FromResult(Base(webOnData: true)), default);
        Assert.Equal(new(OutcomeSeverity.Success, "Container web connected to data", "Inventory refreshed.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task ADisconnectThatTheListStillShowsSaysSoAndAnotherReadSettlesIt()
    {
        var clock = new Clock();
        var model = Model(Base(webOnData: true), clock);
        var flow = new Flow { Fresh = () => Base(webOnData: true) };

        var done = await Change(model, Disconnect(webId), flow);

        Assert.False(done);
        Assert.Equal(new(OutcomeSeverity.Warning, "Container web disconnected from data. The list still shows it.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(), (_, _, _) => Task.FromResult(Base()), default);
        Assert.Equal(new(OutcomeSeverity.Success, "Container web disconnected from data", "Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task ASuccessWhoseListReadFailedNamesBothResultsAndALaterReadSettlesIt()
    {
        var clock = new Clock();
        var model = Model(Base(), clock);
        var flow = new Flow();

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Equal(["confirm", "execute", "read"], flow.Events);
        Assert.Equal(new(OutcomeSeverity.Warning, "Container web connected to data. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.Equal(NetworkInventoryState.Failed, model.State);
        Assert.Empty(model.Items);
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(), (_, _, _) => Task.FromResult(Base(webOnData: true)), default);
        Assert.Equal(new(OutcomeSeverity.Success, "Container web connected to data", "Inventory refreshed.", false), model.Outcome.Current);
    }

    [Theory]
    [InlineData(NetworkAttachmentAction.Connect, "Container not connected")]
    [InlineData(NetworkAttachmentAction.Disconnect, "Container not disconnected")]
    public async Task AFailedCommandIsNeverReportedAsASuccess(NetworkAttachmentAction action, string title)
    {
        var connect = action == NetworkAttachmentAction.Connect;
        var model = Model(Base(webOnData: !connect));
        var flow = new Flow { Status = NetworkMutationStatus.Failed, Fresh = () => Base(webOnData: !connect) };

        var done = await Change(model, connect ? Connect() : Disconnect(webId), flow);

        Assert.False(done);
        Assert.Equal(new(OutcomeSeverity.Error, title,
            $"WSLc reported a failure for {(connect ? "web" : "web")}. Its state may have changed. Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task ACommandThatNeverRanSaysNothingWasChangedAndNeverBlamesWslc()
    {
        var model = Model(Base());
        var flow = new Flow { Status = NetworkMutationStatus.NotAttempted, Fresh = () => Base() };

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Equal("Container not connected", model.Outcome.Title);
        Assert.Equal("PodWin ran no command, because the network or the container changed or couldn't be checked again. Nothing was changed.",
            model.Outcome.Message);
        Assert.DoesNotContain("WSLc reported", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NetworkAttachmentAction.Connect, true, "PodWin couldn't confirm whether WSLc connected web to data. The list shows it on the network. Inventory refreshed.")]
    [InlineData(NetworkAttachmentAction.Connect, false, "PodWin couldn't confirm whether WSLc connected web to data. The list doesn't show it on the network. Inventory refreshed.")]
    [InlineData(NetworkAttachmentAction.Disconnect, true, "PodWin couldn't confirm whether WSLc disconnected web from data. The list doesn't show it on the network. Inventory refreshed.")]
    [InlineData(NetworkAttachmentAction.Disconnect, false, "PodWin couldn't confirm whether WSLc disconnected web from data. The list still shows it on the network. Inventory refreshed.")]
    public async Task AnUnknownResultSaysWhatTheListFoundAndNeverAsksToRepeat(
        NetworkAttachmentAction action, bool listShowsTheAskedState, string message)
    {
        var connect = action == NetworkAttachmentAction.Connect;
        var model = Model(Base(webOnData: !connect));
        // The state that was asked for: on the network after a connect, off it after a disconnect.
        var flow = new Flow
        {
            Status = NetworkMutationStatus.Unknown,
            Fresh = () => Base(webOnData: listShowsTheAskedState == connect)
        };

        var done = await Change(model, connect ? Connect() : Disconnect(webId), flow);

        Assert.False(done);
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown", message, false), model.Outcome.Current);
        Assert.Equal(1, flow.Events.Count(value => value == "execute"));
    }

    [Theory]
    [InlineData(NetworkAttachmentAction.Connect, "Container not connected", CommandNotStartedReason.Session,
        "PodWin ran no command, because the session changed or is gone. Nothing was changed. Choose Discover and connect to the exact session again.")]
    [InlineData(NetworkAttachmentAction.Disconnect, "Container not disconnected", CommandNotStartedReason.Unchecked,
        "PodWin ran no command, because it couldn't check the session first. Nothing was changed.")]
    public async Task ACheckThatStopsTheChangeBeforeItsCommandSaysThatNothingRanAndWhyAndReadsNothing(
        NetworkAttachmentAction action, string title, CommandNotStartedReason reason, string message)
    {
        var connect = action == NetworkAttachmentAction.Connect;
        var model = Model(Base(webOnData: !connect));
        var flow = new Flow { ExecuteError = new CommandNotStartedException(reason, new IOException()), Fresh = () => Base() };

        var done = await Change(model, connect ? Connect() : Disconnect(webId), flow);

        Assert.False(done);
        Assert.Equal(["confirm", "execute"], flow.Events);
        Assert.Equal(new(OutcomeSeverity.Informational, title, message, false), model.Outcome.Current);
    }

    [Fact]
    public async Task AnExecutorThatThrowsLeavesTheResultUnknownAndTheListIsReadOnce()
    {
        var model = Model(Base());
        var flow = new Flow { ExecuteError = new InvalidOperationException("private"), Fresh = () => Base() };

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Equal(["confirm", "execute", "read"], flow.Events);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.DoesNotContain("private", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownResultWhoseListReadFailedIsSettledByTheNextRead()
    {
        var clock = new Clock();
        var model = Model(Base(), clock);
        var flow = new Flow { Status = NetworkMutationStatus.Unknown };

        await Change(model, Connect(), flow);

        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.True(model.Outcome.OffersRefresh);
        clock.Advance();
        await model.RefreshAsync(capable, new Consent(), (_, _, _) => Task.FromResult(Base(webOnData: true)), default);
        Assert.Equal("PodWin couldn't confirm whether WSLc connected web to data. The list shows it on the network. Inventory refreshed.",
            model.Outcome.Message);
    }

    [Fact]
    public async Task ACanceledRunIsNotReportedAsAResult()
    {
        var model = Model(Base());
        using var source = new CancellationTokenSource();
        var flow = new Flow { OnReview = source.Cancel, Fresh = () => Base() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Change(model, Connect(), flow, source.Token));

        Assert.False(model.Outcome.IsOpen);
        Assert.Equal(["confirm"], flow.Events);
    }

    [Fact]
    public async Task AListThatIsNotCurrentEndsBeforeTheReviewWithNothingChanged()
    {
        var reader = new Reader();
        var model = Model(Base(), reader: reader);
        var flow = new Flow();
        model.SetSessionConnected(null);

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Empty(flow.Events);
        Assert.Equal("Container not connected", model.Outcome.Title);
        Assert.Equal("The network list isn't current, or the network or the container is no longer in it. Nothing was changed.",
            model.Outcome.Message);
    }

    [Fact]
    public async Task AContainerThatIsGoneEndsBeforeTheReview()
    {
        var model = Model(Base());
        var flow = new Flow();

        var done = await Change(model, Connect(new string('9', 64)), flow);

        Assert.False(done);
        Assert.Empty(flow.Events);
        Assert.Equal("The network list isn't current, or the network or the container is no longer in it. Nothing was changed.",
            model.Outcome.Message);
    }

    [Fact]
    public async Task ARuntimeOlderThan310EndsBeforeTheReviewAndNamesTheVersion()
    {
        var model = Model(Base(), context: older);
        var flow = new Flow();

        var done = await Run(model, () => model.ConnectAsync(
            Connect(), flow.Confirm, flow.Execute, flow.Read, older, default));

        Assert.False(done);
        Assert.Empty(flow.Events);
        Assert.Equal("Connecting and disconnecting need WSLc 3.1.0 or later.", model.Outcome.Message);
    }

    [Fact]
    public async Task AnOwnerThatWentAwayAfterTheReviewStopsTheCommand()
    {
        var reader = new Reader();
        var model = Model(Base(), reader: reader);
        var flow = new Flow { OnReview = () => reader.Target = null, Fresh = () => Base() };

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Equal(["confirm"], flow.Events);
        Assert.Equal("Container not connected", model.Outcome.Title);
    }

    [Fact]
    public async Task AReadOfAnotherSessionIsNeverApplied()
    {
        var model = Model(Base());
        var flow = new Flow { Fresh = () => Base() with { Session = new RuntimeSession(71, "Other") } };

        var done = await Change(model, Connect(), flow);

        Assert.False(done);
        Assert.Equal(NetworkInventoryState.Failed, model.State);
        Assert.Empty(model.Items);
        Assert.Equal("Container web connected to data. Inventory refresh failed.", model.Outcome.Title);
    }

    [Fact]
    public async Task ADeleteStartedAfterAnUnsettledAttachNeverReportsItAgain()
    {
        var clock = new Clock();
        NetworkMutationInventory Initial() => Inv([Net("data", dataId, dbId), Net("spare", otherId)],
            Ctr(webId, "web"), Ctr(dbId, "db", mode: "data", networks: ["data"]));
        var model = Model(Initial(), clock);
        await Change(model, Connect(), new Flow { Fresh = Initial });
        Assert.True(model.Outcome.OffersRefresh);

        clock.Advance();
        await Run(model, () => model.DeleteAsync(
            Row(model, "spare"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(NetworkMutationStatus.Succeeded, false, "")),
            _ => throw new IOException("The list could not be read."),
            capable, default));
        Assert.Equal("Network deleted. Inventory refresh failed.", model.Outcome.Title);

        clock.Advance();
        await model.RefreshAsync(capable, new Consent(), (_, _, _) => Task.FromResult(Base(webOnData: true)), default);

        Assert.Equal(new(OutcomeSeverity.Success, "Network deleted", "Inventory refreshed.", false), model.Outcome.Current);
    }
}
