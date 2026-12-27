using System.Security.Cryptography;
using System.Text;
using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// The owned-session harness compares the trace of a Connect and Disconnect journey with what the running app did. The
/// same services drive the same fake here, in the same order, so a wrong expectation, or a fake that is kinder than
/// WSLc, is found without a window. The fake has to answer exactly the argument lists that PodWin sends.
/// </summary>
public sealed class NativeSmokeNetworkAttachTests
{
    private static readonly RuntimeSession owned = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string rawHarness = HarnessSource.ReadSource().ReplaceLineEndings("\n");
    private static readonly string netId = IdOf("zz-net");
    private static readonly string webId = NativeSmokeRuntime.SmokeAttachWebId;

    // Four networks are in the list when the journey starts: podwin-smoke, zz-net, zz-lag and zz-refresh-fails.
    private static string Read(int networks) =>
        "owned:networks," + string.Join(',', Enumerable.Repeat("owned:network-inspect", networks)) +
        ",owned:containers,owned:container-inspect";

    private static string IdOf(string name) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)));

    // The script names the read and the network by variables.
    private static string Script(string trace) =>
        trace.Replace(Read(4), "$read", StringComparison.Ordinal).Replace(":zz-net:", ":${net}:", StringComparison.Ordinal);

    private sealed class Accept : IConnectionDialogs, INetworkReadConsent
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class OwnedReader : INetworkReader
    {
        public RuntimeSession? Target => owned;
        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The journey reads through the mutation inventory.");
    }

    private sealed class Clock
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        public void Advance() => Now = Now.AddMinutes(5);
    }

    private static (NativeSmokeRuntime Fake, ISessionStorageLease Lease, ISessionOwner Owner) StartOwned()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        return (fake, lease, owner);
    }

    private static string Delta(NativeSmokeRuntime fake, ref string before)
    {
        var delta = fake.Trace[before.Length..];
        before = fake.Trace;
        return delta.TrimStart(',');
    }

    private readonly List<string> missing = [];

    private void AssertHarnessHas(string line)
    {
        if (!rawHarness.Contains(line, StringComparison.Ordinal))
            missing.Add(line);
    }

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

    private static Task ReadAsync(ConnectionService connection, NetworksViewModel model) =>
        model.RefreshAsync(capabilities, new Accept(), connection.ReadNetworkInventoryAsync, default);

    private static Task<bool> ChangeAsync(
        ConnectionService connection, NetworksViewModel model, NetworkAttachmentRequest request,
        Func<ConsentContent, bool>? onReview = null)
    {
        Task<bool> Confirm(ConsentContent content, CancellationToken token) =>
            Task.FromResult(onReview?.Invoke(content) ?? true);
        return Run(model, () => request.Action == NetworkAttachmentAction.Connect
            ? model.ConnectAsync(request, Confirm,
                (plan, consent, token) => connection.ConnectNetworkAsync(plan, consent, capabilities, token),
                token => connection.ReadNetworkInventoryAsync(owned, capabilities, token), capabilities, default)
            : model.DisconnectAsync(request, Confirm,
                (plan, consent, token) => connection.DisconnectNetworkAsync(plan, consent, capabilities, token),
                token => connection.ReadNetworkInventoryAsync(owned, capabilities, token), capabilities, default));
    }

    private static string[] Values(ConsentContent content) => [.. content.Fields.Select(field => field.Value)];

    // The state in which the harness starts the journey: the networks of the create journey are in the list.
    private static async Task<(NativeSmokeRuntime Fake, ConnectionService Connection, NetworksViewModel Model, Clock Clock,
        ISessionStorageLease Lease, ISessionOwner Owner)> StartedAsync()
    {
        var (fake, lease, owner) = StartOwned();
        var connection = new ConnectionService(new WslcClient(fake), new Accept(), fake);
        _ = await connection.ConnectAsync(owned, default);
        var clock = new Clock();
        var model = new NetworksViewModel(LocalizationTests.English, new OwnedReader(), () => true, () => clock.Now);
        model.SetSessionConnected(owned);
        model.UpdateAvailability();
        var client = new WslcClient(fake);
        await fake.RunAsync(NetworkMutationCommandBuilder.BuildRemove(owned, NativeSmokeRuntime.OwnedDeletableNetworkId, capabilities), default);
        _ = await client.CreateNetworkAsync(owned, new("zz-net", "10.20.0.0/24", "10.20.0.1", true, false,
            ["com.docker.network.driver.mtu=1400"]), capabilities, default);
        _ = await client.CreateNetworkAsync(owned, new("zz-lag"), capabilities, default);
        _ = await client.CreateNetworkAsync(owned, new("zz-refresh-fails"), capabilities, default);
        // The reads that the create journey makes settle the lag and the failed list.
        for (var attempt = 0; attempt < 5 && model.Items.Count != 4; attempt++)
        {
            clock.Advance();
            await ReadAsync(connection, model);
        }

        Assert.Equal(4, model.Items.Count);
        return (fake, connection, model, clock, lease, owner);
    }

    [Fact]
    public async Task EveryAttachScenarioOfTheHarnessMatchesWhatTheServicesDoOnTheFake()
    {
        var (fake, connection, model, clock, lease, owner) = await StartedAsync();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var trace = fake.Trace;
        var mutationsBefore = fake.NetworkMutations;
        Assert.Contains($"$read = '{Read(4)}'", rawHarness, StringComparison.Ordinal);
        Assert.Contains("$net = 'zz-net'", rawHarness, StringComparison.Ordinal);
        var net = model.Items.Single(item => item.Name == "zz-net");
        Assert.Equal(netId, net.Id);

        // The Connect dialog of zz-net lists every container, and says why smoke-host can't be chosen.
        var picker = model.AttachmentPicker(net, NetworkAttachmentAction.Connect)!;
        Assert.Equal(
            ["smoke-endpoint", "smoke-fails", "smoke-host", "smoke-lag", "smoke-refresh-fails", "smoke-stopped", "smoke-unknown", "smoke-web"],
            picker.Candidates.Select(candidate => candidate.Name));
        Assert.Equal(["smoke-host"], picker.Candidates.Where(candidate => !candidate.CanChoose).Select(candidate => candidate.Name));
        Assert.Equal("Connect container", picker.Title);
        Assert.Equal("Network: zz-net", picker.NetworkLine);
        AssertHarnessHas("$title = Get-NetworkCreateText \"Networks${Action}DialogTitle\"");
        AssertHarnessHas("$line = Get-NetworkCreateText 'NetworkAttachNetworkLine' @($Network)");
        AssertHarnessHas("$element = By-Id 'NetworkAttachNetwork'");
        Assert.False(picker.IsReviewEnabled);
        Assert.Equal("Choose a container to continue.", picker.ReviewHint);
        var host = picker.Candidates.Single(candidate => candidate.Name == "smoke-host");
        picker.SelectedCandidate = host;
        Assert.False(picker.IsReviewEnabled);
        Assert.Equal("Uses the host network, so it can't join another network.", picker.ReviewHint);
        Assert.Equal(host.AccessibleName, $"smoke-host, ID eeeeeeeeeeee, running. Can't be chosen: {picker.ReviewHint}");
        Assert.Equal("NetworkAttachCandidate_eeeeeeeeeeee", host.AutomationId);
        picker.SelectedCandidate = picker.Candidates.Single(candidate => candidate.Name == "smoke-web");
        Assert.True(picker.IsReviewEnabled);
        foreach (var bad in new[] { "-bad", "bad-", "a b" })
        {
            picker.Alias = bad;
            Assert.False(picker.IsReviewEnabled);
            Assert.Equal("Use 1 to 63 letters (a to z and A to Z), digits and hyphens (-). Start and end with a letter or digit.",
                picker.Messages.Alias);
            Assert.Equal("To continue, check this field: Network alias", picker.ReviewHint);
        }

        picker.Alias = "web-1";
        Assert.True(picker.IsReviewEnabled);
        Assert.Equal("", picker.ReviewHint);
        Assert.Equal(new(NetworkAttachmentAction.Connect, netId, webId, "web-1"), picker.Request);
        AssertHarnessHas("foreach ($bad in '-bad', 'bad-', 'a b')");
        AssertHarnessHas("Set-NetworkCreateField 'NetworkAttachAlias' 'web-1'");

        // The review names every value that is sent, and Cancel in it dispatches nothing.
        string[] connectValues = ["PodWin", "zz-net", netId, "smoke-web", webId, "running", "web-1"];
        var review = picker.ReviewContent!;
        Assert.Equal("Connect container smoke-web to network zz-net?", review.Title);
        Assert.Equal(connectValues, Values(review));
        Assert.Equal("The container can reach the other containers on this network, and they can reach it.\n" +
            "Internal only is on. Containers on this network can't reach other networks.", review.Explanation);
        Assert.Equal(ConsentTone.Informational, review.Tone);
        Assert.Equal("Cancel", review.CloseButton);
        Assert.False(await ChangeAsync(connection, model, picker.Request, _ => false));
        Assert.Equal("", Delta(fake, ref trace));
        Assert.False(model.Outcome.IsOpen);
        AssertHarnessHas("@($session, $net, $netId, 'smoke-web', $webId, $stateRunning, 'web-1')");

        // Confirm: one command, then one list read, and the container is on the network.
        clock.Advance();
        Assert.Equal(["--session", "PodWin", "network", "connect", "--network-alias", "web-1", netId, webId],
            NetworkMutationCommandBuilder.BuildConnect(owned, picker.Request, capabilities));
        Assert.True(await ChangeAsync(connection, model, picker.Request));
        var connected = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-connect:zz-net:smoke-web,gate:NetworkInspect,info,{Read(4)}", connected);
        AssertHarnessHas($"$connectedTrace = \"$TraceAfterCreate,{Script(connected)}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-web connected to zz-net", "Inventory refreshed.", false),
            model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $connectedTrace");
        net = model.Items.Single(item => item.Name == "zz-net");
        Assert.Equal(1, net.EndpointCount);
        var endpoint = Assert.Single(net.Endpoints);
        Assert.Equal(("smoke-web", webId), (endpoint.Name, endpoint.Id));
        Assert.True(endpoint.CanDisconnect);
        Assert.Equal("NetworkEndpoints_" + net.ShortId, net.EndpointsAutomationId);
        Assert.Equal("NetworkEndpointDisconnect_" + net.ShortId + "_" + webId[..12], endpoint.DisconnectAutomationId);
        AssertHarnessHas("\"NetworkEndpointDisconnect_${suffix}_$($webId.Substring(0, 12))\"");

        // Disconnect starts from the endpoint list. smoke-web is on the bridge too, so this is not its last network,
        // but its published port may stop answering.
        Assert.True(model.CanStartDisconnect(endpoint));
        var disconnect = new NetworkAttachmentRequest(NetworkAttachmentAction.Disconnect, netId, webId);
        ConsentContent? disconnectReview = null;
        clock.Advance();
        Assert.False(await ChangeAsync(connection, model, disconnect, content =>
        {
            disconnectReview = content;
            return false;
        }));
        Assert.Equal("", Delta(fake, ref trace));
        Assert.Equal("Disconnect container smoke-web from network zz-net?", disconnectReview!.Title);
        Assert.Equal(["PodWin", "zz-net", netId, "smoke-web", webId, "running", "127.0.0.1:8081 → 80/tcp"], Values(disconnectReview));
        Assert.Equal("The container can no longer reach the other containers on this network, and they can no longer reach it.\n" +
            "These published ports may stop answering: 127.0.0.1:8081 → 80/tcp.", disconnectReview.Explanation);
        Assert.Equal(ConsentTone.Caution, disconnectReview.Tone);
        AssertHarnessHas("@($session, $net, $netId, 'smoke-web', $webId, $stateRunning, $port) 'disconnect'");
        AssertHarnessHas("Assert-NetworkAttachExplanation @($disconnectExplanation, $portsSentence) @($lastNetwork) 'disconnect'");

        // A container that has no other network loses all network access. It starts from the dialog of the row.
        var smoke = model.Items.Single(item => item.Name == "podwin-smoke");
        var smokePicker = model.AttachmentPicker(smoke, NetworkAttachmentAction.Disconnect)!;
        Assert.Equal(["smoke-endpoint"], smokePicker.Candidates.Select(candidate => candidate.Name));
        smokePicker.SelectedCandidate = Assert.Single(smokePicker.Candidates);
        Assert.True(smokePicker.IsReviewEnabled);
        var lastReview = smokePicker.ReviewContent!;
        Assert.Equal(["PodWin", "podwin-smoke", NativeSmokeRuntime.OwnedNetworkId, "smoke-endpoint",
            NativeSmokeRuntime.OwnedNetworkEndpointContainerId, "running", "None"], Values(lastReview));
        Assert.Equal("The container can no longer reach the other containers on this network, and they can no longer reach it.",
            lastReview.Explanation);
        Assert.Equal("This is the only network of the container. It loses all network access.", lastReview.Consequence);
        AssertHarnessHas("'0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef', 'smoke-endpoint'");
        AssertHarnessHas("@($disconnectExplanation) @($portsSentence, $lastNetwork) $connectedTrace 'last-network' $lastNetwork");
        Assert.Equal("", Delta(fake, ref trace));

        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, disconnect));
        var disconnected = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-disconnect:zz-net:smoke-web,gate:NetworkInspect,info,{Read(4)}", disconnected);
        AssertHarnessHas($"$disconnectedTrace = \"$connectedTrace,{Script(disconnected)}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-web disconnected from zz-net", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Equal(0, model.Items.Single(item => item.Name == "zz-net").EndpointCount);
        AssertHarnessHas("Assert-Calls 0 $disconnectedTrace");

        // WSLc refuses: the result says that it reported a failure, and the container is not on the network.
        clock.Advance();
        Assert.False(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Connect, netId, new string('1', 64))));
        var failed = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-connect:zz-net:smoke-fails,gate:NetworkInspect,info,{Read(4)}", failed);
        AssertHarnessHas($"$failedTrace = \"$disconnectedTrace,{Script(failed)}\"");
        Assert.Equal(new(OutcomeSeverity.Error, "Container not connected",
            "WSLc reported a failure for smoke-fails. Its state may have changed. Inventory refreshed.", false), model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $failedTrace");

        // The answer is not the one that WSLc gives: PodWin reads the list once, says what it found, and never asks again.
        clock.Advance();
        Assert.False(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Connect, netId, new string('2', 64))));
        var unknown = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-connect:zz-net:smoke-unknown,gate:NetworkInspect,info,{Read(4)}", unknown);
        AssertHarnessHas($"$unknownTrace = \"$failedTrace,{Script(unknown)}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm whether WSLc connected smoke-unknown to zz-net. The list doesn't show it on the network. Inventory refreshed.",
            false), model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $unknownTrace");

        // The list lags: the first read leaves the container out, and the next read shows it.
        clock.Advance();
        Assert.False(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Connect, netId, new string('3', 64))));
        var lag = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-connect:zz-net:smoke-lag,gate:NetworkInspect,info,{Read(4)}", lag);
        AssertHarnessHas($"$lagTrace = \"$unknownTrace,{Script(lag)}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Container smoke-lag connected to zz-net. The list doesn't show it yet.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.Equal(0, model.Items.Single(item => item.Name == "zz-net").EndpointCount);
        AssertHarnessHas("Assert-Calls 0 $lagTrace");
        clock.Advance();
        await ReadAsync(connection, model);
        var lagRead = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkInspect,info,{Read(4)}", lagRead);
        AssertHarnessHas($"$lagReadTrace = \"$lagTrace,{Script(lagRead)}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-lag connected to zz-net", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Equal(1, model.Items.Single(item => item.Name == "zz-net").EndpointCount);
        AssertHarnessHas("Assert-Calls 0 $lagReadTrace");

        // The list read after the connect fails once: the result says both, and one read settles it.
        clock.Advance();
        Assert.False(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Connect, netId, new string('4', 64))));
        var failedRefresh = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-connect:zz-net:smoke-refresh-fails,gate:NetworkInspect,info,owned:networks-fail",
            failedRefresh);
        AssertHarnessHas($"$failedRefreshTrace = \"$lagReadTrace,{Script(failedRefresh)}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Container smoke-refresh-fails connected to zz-net. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.Empty(model.Items);
        AssertHarnessHas("Assert-Calls 0 $failedRefreshTrace");
        clock.Advance();
        await ReadAsync(connection, model);
        var recovered = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkInspect,info,{Read(4)}", recovered);
        AssertHarnessHas($"$recoveredTrace = \"$failedRefreshTrace,{Script(recovered)}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-refresh-fails connected to zz-net", "Inventory refreshed.", false),
            model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $recoveredTrace");

        // The network that smoke-endpoint was made on: it leaves, the list shows it off the network, and it joins again.
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Disconnect, NativeSmokeRuntime.OwnedNetworkId,
            NativeSmokeRuntime.OwnedNetworkEndpointContainerId)));
        var left = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-disconnect:podwin-smoke:smoke-endpoint,gate:NetworkInspect,info,{Read(4)}", left);
        AssertHarnessHas($"$leftTrace = \"$recoveredTrace,{Script(left)}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-endpoint disconnected from podwin-smoke", "Inventory refreshed.", false),
            model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $leftTrace");
        // podwin-smoke is not internal only, so the review says what it opens up, and Cancel dispatches nothing.
        var rejoin = model.AttachmentPicker(model.Items.Single(item => item.Name == "podwin-smoke"), NetworkAttachmentAction.Connect)!;
        rejoin.SelectedCandidate = rejoin.Candidates.Single(candidate => candidate.Name == "smoke-endpoint");
        var openReview = rejoin.ReviewContent!;
        Assert.Equal(["PodWin", "podwin-smoke", NativeSmokeRuntime.OwnedNetworkId, "smoke-endpoint",
            NativeSmokeRuntime.OwnedNetworkEndpointContainerId, "running", "None"], Values(openReview));
        Assert.Equal("The container can reach the other containers on this network, and they can reach it.\n" +
            "Containers on this network can reach your network and the internet.", openReview.Explanation);
        Assert.False(await ChangeAsync(connection, model, rejoin.Request, _ => false));
        Assert.Equal("", Delta(fake, ref trace));
        AssertHarnessHas("@($connectExplanation, $openSentence) @($internalSentence) $leftTrace 'connect-open'");
        AssertHarnessHas("@($connectExplanation, $internalSentence) @($openSentence) $TraceAfterCreate 'connect'");
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, rejoin.Request));
        var back = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(4)},owned:network-connect:podwin-smoke:smoke-endpoint,gate:NetworkInspect,info,{Read(4)}", back);
        AssertHarnessHas($"$backTrace = \"$leftTrace,{Script(back)}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-endpoint connected to podwin-smoke", "Inventory refreshed.", false),
            model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $backTrace");
        // The journey ends with one more read, which the check of the row that keeps its place asks for.
        clock.Advance();
        await ReadAsync(connection, model);
        var placeRead = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkInspect,info,{Read(4)}", placeRead);
        AssertHarnessHas($"$placeTrace = \"$backTrace,{Script(placeRead)}\"");
        AssertHarnessHas("$script:networkAttachFinalTrace = $placeTrace");

        // Eight commands were dispatched, once for every change, and no container list of the other pages was read.
        Assert.Equal(mutationsBefore + 8, fake.NetworkMutations);
        Assert.Equal(0, fake.InventoryReads);
        Assert.True(missing.Count == 0, "The owned-session harness lacks:\n" + string.Join("\n", missing));
    }

    [Fact]
    public async Task AContainerThatIsStoppedIsOnTheNetworkForItsOwnInspectOnlyAndCanLeaveAgain()
    {
        var (fake, connection, model, clock, lease, owner) = await StartedAsync();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var stopped = new string('7', 64);
        static string[] Names(IEnumerable<NetworkAttachCandidate> candidates) => [.. candidates.Select(candidate => candidate.Name)];
        NetworkListItem Net() => model.Items.Single(item => item.Name == "zz-net");

        Assert.Contains("smoke-stopped", Names(model.AttachmentPicker(Net(), NetworkAttachmentAction.Connect)!.Candidates));
        Assert.True(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Connect, netId, stopped)));

        // Docker lists only running containers as endpoints, so the endpoint list is empty and the dialogs still know.
        Assert.Empty(Net().Endpoints);
        var leaving = model.AttachmentPicker(Net(), NetworkAttachmentAction.Disconnect)!;
        Assert.Equal(["smoke-stopped"], Names(leaving.Candidates));
        Assert.Equal("exited", Assert.Single(leaving.Candidates).State);
        Assert.DoesNotContain("smoke-stopped", Names(model.AttachmentPicker(Net(), NetworkAttachmentAction.Connect)!.Candidates));
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, new(NetworkAttachmentAction.Disconnect, netId, stopped)));
        Assert.Contains("smoke-stopped", Names(model.AttachmentPicker(Net(), NetworkAttachmentAction.Connect)!.Candidates));
        Assert.Null(model.AttachmentPicker(Net(), NetworkAttachmentAction.Disconnect));
        Assert.Equal("No container is connected to this network.", Net().DisconnectUnavailableReason);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task AContainerMadeOnANetworkLeavesItComesBackAndLeavesAgainAsItsLastNetwork()
    {
        var (fake, connection, model, clock, lease, owner) = await StartedAsync();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var smokeId = NativeSmokeRuntime.OwnedNetworkId;
        var endpointId = NativeSmokeRuntime.OwnedNetworkEndpointContainerId;
        var mutationsBefore = fake.NetworkMutations;
        NetworkListItem Row(string name) => model.Items.Single(item => item.Name == name);
        static string[] Names(IEnumerable<NetworkAttachCandidate> candidates) => [.. candidates.Select(candidate => candidate.Name)];
        NetworkAttachmentRequest Request(NetworkAttachmentAction action, string network) => new(action, network, endpointId);

        // What Docker keeps for the container: the mode that it was made with, and the entry of each network that it is on.
        async Task<(string Mode, string[] Networks)> InspectAsync()
        {
            var inspected = await fake.RunAsync(
                ["--session", "PodWin", "container", "inspect", "--format", "json", endpointId], default);
            var container = Assert.Single(WslcJson.ParseContainerInspectBatch(inspected.StandardOutput, [endpointId]));
            return (container.HostConfig.NetworkMode, [.. container.NetworkSettings.Networks.Keys]);
        }

        // The number of containers that Delete counts on a network.
        async Task<int?> CountAsync(string network) => (await connection.ReadNetworkInventoryAsync(owned, capabilities, default))
            .Items.Single(item => item.Network.Name == network).AttachedContainerCount;

        // smoke-endpoint was made on podwin-smoke: its mode, its entry and the endpoint of the network agree.
        var (mode, networks) = await InspectAsync();
        Assert.Equal("podwin-smoke", mode);
        Assert.Equal(["podwin-smoke"], networks);
        Assert.Equal(2, await CountAsync("podwin-smoke"));

        // It leaves that network. It is the only network of the container, and the review says so.
        var leaving = model.AttachmentPicker(Row("podwin-smoke"), NetworkAttachmentAction.Disconnect)!;
        Assert.Equal(["smoke-endpoint"], Names(leaving.Candidates));
        leaving.SelectedCandidate = Assert.Single(leaving.Candidates);
        Assert.Contains("It loses all network access.", leaving.ReviewContent!.Consequence, StringComparison.Ordinal);
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, leaving.Request));
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-endpoint disconnected from podwin-smoke", "Inventory refreshed.", false),
            model.Outcome.Current);

        // Docker took the entry away and kept the mode. The list that was read again shows the container off the network
        // in every place: the endpoint list, the count of Delete, the Disconnect button and the Connect dialog.
        (mode, networks) = await InspectAsync();
        Assert.Equal("podwin-smoke", mode);
        Assert.Empty(networks);
        Assert.Equal(1, await CountAsync("podwin-smoke"));
        Assert.Equal(1, Row("podwin-smoke").EndpointCount);
        Assert.False(Row("podwin-smoke").CanDisconnect);
        Assert.Contains("smoke-endpoint", Names(model.AttachmentPicker(Row("podwin-smoke"), NetworkAttachmentAction.Connect)!.Candidates));

        // It joins another network, and then connects back to the first one. Nothing says that it is on podwin-smoke.
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, Request(NetworkAttachmentAction.Connect, netId)));
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, Request(NetworkAttachmentAction.Connect, smokeId)));
        Assert.Equal(new(OutcomeSeverity.Success, "Container smoke-endpoint connected to podwin-smoke", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Equal(["podwin-smoke", "zz-net"], (await InspectAsync()).Networks);
        Assert.Equal(2, await CountAsync("podwin-smoke"));

        // It is on two networks, so leaving the one that it was made on is not its last network.
        var again = model.AttachmentPicker(Row("podwin-smoke"), NetworkAttachmentAction.Disconnect)!;
        again.SelectedCandidate = Assert.Single(again.Candidates);
        Assert.DoesNotContain("loses all network access", again.ReviewContent!.Explanation, StringComparison.Ordinal);
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, again.Request));
        Assert.Equal(["zz-net"], (await InspectAsync()).Networks);

        // zz-net is the only network that is left, although the mode still names podwin-smoke. The review says so.
        var last = model.AttachmentPicker(Row("zz-net"), NetworkAttachmentAction.Disconnect)!;
        Assert.Equal(["smoke-endpoint"], Names(last.Candidates));
        last.SelectedCandidate = Assert.Single(last.Candidates);
        Assert.Equal("The container can no longer reach the other containers on this network, and they can no longer reach it.",
            last.ReviewContent!.Explanation);
        Assert.Equal("This is the only network of the container. It loses all network access.", last.ReviewContent.Consequence);
        clock.Advance();
        Assert.True(await ChangeAsync(connection, model, last.Request));
        (mode, networks) = await InspectAsync();
        Assert.Equal("podwin-smoke", mode);
        Assert.Empty(networks);
        Assert.Equal(5, fake.NetworkMutations - mutationsBefore);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task TheFakeAnswersOnlyTheAttachArgumentListsThatPodWinSendsAndTellsTheStatusLikeWslc()
    {
        var (fake, _, _, _, lease, owner) = await StartedAsync();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var client = new WslcClient(fake);
        var before = fake.NetworkMutations;

        NetworkAttachmentRequest Connect(string container, string alias = "") => new(NetworkAttachmentAction.Connect, netId, container, alias);
        NetworkAttachmentRequest Disconnect(string container) => new(NetworkAttachmentAction.Disconnect, netId, container);

        Assert.Equal(NetworkMutationPortStatus.Succeeded, await client.ConnectNetworkAsync(owned, Connect(webId, "a1"), capabilities, default));
        // Docker refuses a second connect and a disconnect of a container that isn't on the network.
        Assert.Equal(NetworkMutationPortStatus.Failed, await client.ConnectNetworkAsync(owned, Connect(webId), capabilities, default));
        Assert.Equal(NetworkMutationPortStatus.Succeeded, await client.DisconnectNetworkAsync(owned, Disconnect(webId), capabilities, default));
        Assert.Equal(NetworkMutationPortStatus.Failed, await client.DisconnectNetworkAsync(owned, Disconnect(webId), capabilities, default));
        // WSLc refuses a container that has no network of its own.
        Assert.Equal(NetworkMutationPortStatus.Failed,
            await client.ConnectNetworkAsync(owned, Connect(new string('e', 64)), capabilities, default));
        Assert.Equal(NetworkMutationPortStatus.Failed,
            await client.ConnectNetworkAsync(owned, Connect(new string('1', 64)), capabilities, default));
        Assert.Equal(NetworkMutationPortStatus.Unknown,
            await client.ConnectNetworkAsync(owned, Connect(new string('2', 64)), capabilities, default));
        Assert.Equal(7, fake.NetworkMutations - before);

        string[][] refused =
        [
            ["--session", "PodWin", "network", "connect"],
            ["--session", "PodWin", "network", "connect", netId],
            ["--session", "PodWin", "network", "connect", webId, netId],
            ["--session", "PodWin", "network", "connect", "zz-net", webId],
            ["--session", "PodWin", "network", "connect", netId, "smoke-web"],
            ["--session", "PodWin", "network", "connect", "--network-alias", netId, webId],
            ["--session", "PodWin", "network", "connect", "--network-alias", "-bad", netId, webId],
            ["--session", "PodWin", "network", "connect", "--network-alias", "ok", "--network-alias", "two", netId, webId],
            ["--session", "PodWin", "network", "connect", "--ip", "10.20.0.9", netId, webId],
            ["--session", "PodWin", "network", "connect", "--link", "a", netId, webId],
            ["--session", "PodWin", "network", "connect", new string('9', 64), webId],
            ["--session", "PodWin", "network", "connect", netId, new string('9', 64)],
            ["--session", "PodWin", "network", "connect", NativeSmokeRuntime.OwnedDeletableNetworkId, webId],
            ["--session", "PodWin", "network", "disconnect", netId],
            ["--session", "PodWin", "network", "disconnect", "--network-alias", "a", netId, webId],
            ["--session", "PodWin", "network", "disconnect", "--force", netId, webId],
            ["--session", "other", "network", "connect", netId, webId],
            ["network", "connect", netId, webId],
            ["--session", "UI smoke", "network", "connect", netId, webId]
        ];
        foreach (var other in refused)
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(other, default));
        Assert.Equal(7, fake.NetworkMutations - before);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task OnlyTheOwnedSessionLaunchListsTheContainersOfTheJourney()
    {
        foreach (var other in new[] { NativeSmokeRuntime.ContainerActionsArgument, NativeSmokeRuntime.ImagePruneArgument })
        {
            var fake = NativeSmokeRuntime.FromArguments([other]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
                ["--session", "PodWin", "network", "connect", netId, webId], default));
        }

        var (launch, lease, owner) = StartOwned();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var list = await launch.RunAsync(
            ["--session", "PodWin", "container", "list", "--all", "--no-trunc", "--format", "json"], default);
        var containers = WslcJson.ParseContainers(list.StandardOutput);
        Assert.Equal(["smoke-endpoint", "smoke-web", "smoke-stopped", "smoke-host", "smoke-fails", "smoke-unknown", "smoke-lag", "smoke-refresh-fails"],
            containers.Select(container => container.Name));
        // The footer and the Environment page of the owned-session journey count these containers, and the session has no image.
        Assert.Contains($"'^{containers.Count} containers · 0 images · Read (?<Time>.+)$'", rawHarness, StringComparison.Ordinal);
        Assert.Contains($"'{containers.Count} containers · 0 images · Read …'", rawHarness, StringComparison.Ordinal);
        Assert.Contains($"'Connected to PodWin', '{containers.Count} containers', '0 images'", rawHarness, StringComparison.Ordinal);
        var inspected = await launch.RunAsync(
            ["--session", "PodWin", "container", "inspect", "--format", "json", .. containers.Select(container => container.Id)], default);
        var all = WslcJson.ParseContainerInspectBatch(inspected.StandardOutput, containers.Select(container => container.Id).ToArray());
        Assert.Equal(containers.Select(container => container.Id), all.Select(container => container.Id));
        var web = all.Single(container => container.Name == "/smoke-web");
        Assert.Equal("127.0.0.1", web.Ports["80/tcp"].Single().HostIp);
        Assert.Equal("8081", web.Ports["80/tcp"].Single().HostPort);
        Assert.Equal("host", all.Single(container => container.Name == "/smoke-host").HostConfig.NetworkMode);
        Assert.Equal("exited", all.Single(container => container.Name == "/smoke-stopped").State.Status);
        // An ID that the fixture doesn't know is refused like any other command.
        await Assert.ThrowsAsync<InvalidOperationException>(() => launch.RunAsync(
            ["--session", "PodWin", "container", "inspect", "--format", "json", new string('9', 64)], default));
    }
}
