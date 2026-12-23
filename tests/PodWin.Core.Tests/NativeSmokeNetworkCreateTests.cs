using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// The owned-session harness compares the trace of a Create network journey with what the running app did. The same
/// services drive the same fake here, in the same order, so a wrong expectation, or a fake that is kinder than WSLc, is
/// found without a window. The fake has to answer exactly the argument lists that PodWin sends.
/// </summary>
public sealed class NativeSmokeNetworkCreateTests
{
    private static readonly RuntimeSession owned = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string rawHarness = HarnessSource.ReadSource().ReplaceLineEndings("\n");
    private static readonly string harness = Enumerable.Range(1, 4).Aggregate(rawHarness, (text, count) =>
        text.Replace($"$networkRead{count}", Read(count), StringComparison.Ordinal));

    // A read of the networks lists them, inspects each one, and then reads the containers once.
    private static string Read(int networks) =>
        "owned:networks," + string.Join(',', Enumerable.Repeat("owned:network-inspect", networks)) +
        ",owned:containers,owned:container-inspect";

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
        if (!harness.Contains(line, StringComparison.Ordinal))
            missing.Add(line);
    }

    // The app turns every action of the page off for the length of an operation, and the flows run inside it.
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

    private static Task<bool> CreateAsync(ConnectionService connection, NetworksViewModel model, NetworkCreateRequest request) =>
        Run(model, () => model.CreateAsync(
            request,
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => connection.CreateNetworkAsync(plan, consent, capabilities, token),
            token => connection.ReadNetworkInventoryAsync(owned, capabilities, token),
            capabilities, default));

    private static Task ReadAsync(ConnectionService connection, NetworksViewModel model) =>
        model.RefreshAsync(capabilities, new Accept(), connection.ReadNetworkInventoryAsync, default);

    [Fact]
    public async Task EveryCreateScenarioOfTheHarnessMatchesWhatTheServicesDoOnTheFake()
    {
        var (fake, lease, owner) = StartOwned();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var connection = new ConnectionService(new WslcClient(fake), new Accept(), fake);
        _ = await connection.ConnectAsync(owned, default);
        var clock = new Clock();
        var model = new NetworksViewModel(LocalizationTests.English, new OwnedReader(), () => true, () => clock.Now);
        model.SetSessionConnected(owned);
        model.UpdateAvailability();
        await ReadAsync(connection, model);

        // The Delete journey comes first: one network goes, and its failed list read is settled by the next one.
        clock.Advance();
        await Run(model, () => model.DeleteAsync(
            Assert.Single(model.Items, item => item.Id == NativeSmokeRuntime.OwnedDeletableNetworkId),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => connection.RemoveNetworkAsync(plan, consent, capabilities, token),
            token => connection.ReadNetworkInventoryAsync(owned, capabilities, token), capabilities, default));
        clock.Advance();
        await ReadAsync(connection, model);
        Assert.Equal(NativeSmokeRuntime.OwnedNetworkId, Assert.Single(model.Items).Id);
        Assert.True(model.CanCreate);
        var trace = fake.Trace;

        // The four reads of a growing list are the ones that the script names.
        AssertRawHarnessDefines(1);
        AssertRawHarnessDefines(2);
        AssertRawHarnessDefines(3);
        AssertRawHarnessDefines(4);

        // One network with every option: a new row that is in the list and can be deleted.
        var every = new NetworkCreateRequest(
            "zz-net", "10.20.0.0/24", "10.20.0.1", true, false, ["com.docker.network.driver.mtu=1400"]);
        Assert.Equal(["--session", "PodWin", "network", "create", "--subnet", "10.20.0.0/24", "--gateway", "10.20.0.1",
            "--internal", "--opt", "com.docker.network.driver.mtu=1400", "zz-net"],
            NetworkMutationCommandBuilder.BuildCreate(owned, every, capabilities));
        clock.Advance();
        Assert.True(await CreateAsync(connection, model, every));
        var net = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(1)},owned:network-create:zz-net,gate:NetworkInspect,info,{Read(2)}", net);
        AssertHarnessHas($"$createdNetTrace = \"$TraceAfterDelete,{net}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Network zz-net created", "Inventory refreshed.", false), model.Outcome.Current);
        var row = Assert.Single(model.Items, item => item.Name == "zz-net");
        Assert.Equal("bridge / local", row.Kind);
        Assert.Equal(0, row.EndpointCount);
        Assert.True(model.CanDelete(row));
        Assert.Equal(2, model.Items.Count);
        AssertHarnessHas("Assert-Calls 0 $createdNetTrace");

        // The name is taken after PodWin read the list: WSLc's error is "already exists", never "failed".
        clock.Advance();
        Assert.False(await CreateAsync(connection, model, new("zz-race")));
        var race = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(2)},owned:network-create:zz-race,gate:NetworkInspect,info,{Read(2)}", race);
        AssertHarnessHas($"$createdRaceTrace = \"$createdNetTrace,{race}\"");
        Assert.Equal(new(OutcomeSeverity.Error, "Network not created",
            "A network named zz-race already exists. PodWin changed nothing.", false), model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $createdRaceTrace");

        // The answer is lost. PodWin reads the list once, says what it found, and never asks again.
        clock.Advance();
        Assert.False(await CreateAsync(connection, model, new("zz-unknown")));
        var unknown = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(2)},owned:network-create:zz-unknown,gate:NetworkInspect,info,{Read(2)}", unknown);
        AssertHarnessHas($"$createdUnknownTrace = \"$createdRaceTrace,{unknown}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm whether WSLc created zz-unknown. The list doesn't show it. Inventory refreshed.", false),
            model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $createdUnknownTrace");

        // The list lags: the first read leaves the new network out, and the next read shows it.
        clock.Advance();
        Assert.False(await CreateAsync(connection, model, new("zz-lag")));
        var lag = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(2)},owned:network-create:zz-lag,gate:NetworkInspect,info,{Read(2)}", lag);
        AssertHarnessHas($"$createdLagTrace = \"$createdUnknownTrace,{lag}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Network zz-lag created. The list doesn't show it yet.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.DoesNotContain(model.Items, item => item.Name == "zz-lag");
        AssertHarnessHas("Assert-Calls 0 $createdLagTrace");
        clock.Advance();
        await ReadAsync(connection, model);
        var lagRead = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkInspect,info,{Read(3)}", lagRead);
        AssertHarnessHas($"$createdLagReadTrace = \"$createdLagTrace,{lagRead}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Network zz-lag created", "Inventory refreshed.", false), model.Outcome.Current);
        Assert.Contains(model.Items, item => item.Name == "zz-lag");
        AssertHarnessHas("Assert-Calls 0 $createdLagReadTrace");

        // The list read after the create fails once: the result says both, and one read settles it.
        clock.Advance();
        Assert.False(await CreateAsync(connection, model, new("zz-refresh-fails")));
        var failedRefresh = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkRemove,info,{Read(3)},owned:network-create:zz-refresh-fails,gate:NetworkInspect,info,owned:networks-fail",
            failedRefresh);
        AssertHarnessHas($"$createdFailedRefreshTrace = \"$createdLagReadTrace,{failedRefresh}\"");
        Assert.Equal(new(OutcomeSeverity.Warning, "Network zz-refresh-fails created. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.Empty(model.Items);
        AssertHarnessHas("Assert-Calls 0 $createdFailedRefreshTrace");
        clock.Advance();
        await ReadAsync(connection, model);
        var recovered = Delta(fake, ref trace);
        Assert.Equal($"gate:NetworkInspect,info,{Read(4)}", recovered);
        AssertHarnessHas($"$createdRecoveredTrace = \"$createdFailedRefreshTrace,{recovered}\"");
        Assert.Equal(new(OutcomeSeverity.Success, "Network zz-refresh-fails created", "Inventory refreshed.", false),
            model.Outcome.Current);
        AssertHarnessHas("Assert-Calls 0 $createdRecoveredTrace");
        Assert.Equal(["zz-net", "zz-race", "zz-unknown", "zz-lag", "zz-refresh-fails"],
            fake.Trace.Split(',').Where(entry => entry.StartsWith("owned:network-create:", StringComparison.Ordinal))
                .Select(entry => entry["owned:network-create:".Length..]));

        // One delete and five creates were dispatched, once for every name, and no container list was read.
        Assert.Equal(6, fake.NetworkMutations);
        Assert.Equal(0, fake.InventoryReads);
        Assert.True(missing.Count == 0, "The owned-session harness lacks:\n" + string.Join("\n", missing));
    }

    private static void AssertRawHarnessDefines(int networks) =>
        Assert.Contains($"$networkRead{networks} = '{Read(networks)}'", rawHarness, StringComparison.Ordinal);

    [Fact]
    public async Task TheFakeAnswersOnlyTheArgumentListsThatPodWinSendsAndTellsTheStatusLikeWslc()
    {
        var (fake, lease, owner) = StartOwned();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var client = new WslcClient(fake);

        Assert.Equal(ResourceCreatePortStatus.Succeeded,
            await client.CreateNetworkAsync(owned, new("zz-plain"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.Succeeded, await client.CreateNetworkAsync(
            owned, new("zz-all", "fd00:1::/64", "fd00:1::1", true, true, ["a=1", "b=2"]), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateNetworkAsync(owned, new("zz-race"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateNetworkAsync(owned, new("zz-plain"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateNetworkAsync(owned, new("podwin-smoke"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.AlreadyExists,
            await client.CreateNetworkAsync(owned, new("podwin-empty"), capabilities, default));
        Assert.Equal(ResourceCreatePortStatus.Unknown,
            await client.CreateNetworkAsync(owned, new("zz-unknown"), capabilities, default));
        // Names differ by their capitals in WSLc.
        Assert.Equal(ResourceCreatePortStatus.Succeeded,
            await client.CreateNetworkAsync(owned, new("ZZ-PLAIN"), capabilities, default));

        string[][] refused =
        [
            ["--session", "PodWin", "network", "create"],
            ["--session", "PodWin", "network", "create", "--driver", "bridge", "zz-x"],
            ["--session", "PodWin", "network", "create", "--label", "a=b", "zz-x"],
            ["--session", "PodWin", "network", "create", "--ip-range", "10.0.0.0/25", "--subnet", "10.0.0.0/24", "zz-x"],
            ["--session", "PodWin", "network", "create", "--gateway", "10.0.0.1", "zz-x"],
            ["--session", "PodWin", "network", "create", "--internal", "--subnet", "10.0.0.0/24", "zz-x"],
            ["--session", "PodWin", "network", "create", "zz-x", "--internal"],
            ["--session", "PodWin", "network", "create", "zz-x", "zz-y"],
            ["--session", "PodWin", "network", "create", "--opt", "a=1"],
            ["--session", "PodWin", "network", "create", "-bad"],
            ["--session", "PodWin", "network", "create", "bridge"],
            ["--session", "PodWin", "network", "create", "host"],
            ["--session", "PodWin", "network", "create", "none"],
            ["--session", "PodWin", "network", "create", "default"],
            ["--session", "other", "network", "create", "zz-x"],
            ["network", "create", "zz-x"],
            ["--session", "UI smoke", "network", "create", "zz-x"]
        ];
        foreach (var other in refused)
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(other, default));
        Assert.Equal(8, fake.NetworkMutations);
        Assert.Equal(3, fake.CreatedNetworkCount);
    }

    [Fact]
    public async Task ACreatedNetworkIsListedAndInspectedWithItsOptionsAndAnotherSessionNeverSeesIt()
    {
        var (fake, lease, owner) = StartOwned();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var client = new WslcClient(fake);
        await client.CreateNetworkAsync(owned, new("zz-all", "10.9.0.0/24", "10.9.0.1", true, true, ["a=1"]), capabilities, default);
        await client.CreateNetworkAsync(owned, new("zz-two"), capabilities, default);

        var inventory = await client.ReadNetworkInventoryAsync(owned, capabilities, default);

        Assert.Equal(["podwin-smoke", "podwin-empty", "zz-all", "zz-two"], inventory.Items.Select(item => item.Network.Name));
        var all = inventory.Items.Single(item => item.Network.Name == "zz-all");
        Assert.Equal(64, all.Network.Id.Length);
        Assert.NotEqual(inventory.Items.Single(item => item.Network.Name == "zz-two").Network.Id[..12], all.Network.Id[..12]);
        Assert.True(all.Network.Internal);
        Assert.True(all.Network.EnableIPv6);
        Assert.Equal("10.9.0.0/24", Assert.Single(all.Network.IPAM.Config!).Subnet);
        Assert.Equal("1", all.Network.Options["a"]);
        Assert.Equal(0, all.AttachedContainerCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
            ["--session", "UI smoke", "network", "list", "--no-trunc", "--format", "json"], default));
    }

    [Fact]
    public async Task OnlyTheOwnedSessionLaunchCreatesNetworksAndOnlyItReportsWslc310()
    {
        foreach (var other in new[] { NativeSmokeRuntime.ContainerActionsArgument, NativeSmokeRuntime.ImagePruneArgument, NativeSmokeRuntime.EventsArgument })
        {
            var fake = NativeSmokeRuntime.FromArguments([other]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
                ["--session", "PodWin", "network", "create", "zz-net"], default));
            Assert.Contains("\"Version\":\"3.0.4\"",
                (await fake.RunAsync(["info", "--format", "json"], default)).StandardOutput, StringComparison.Ordinal);
        }

        var launch = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        Assert.Contains("\"Version\":\"3.1.0\"",
            (await launch.RunAsync(["info", "--format", "json"], default)).StandardOutput, StringComparison.Ordinal);
        // The synthetic owner has to be registered before it answers anything.
        await Assert.ThrowsAsync<InvalidOperationException>(() => launch.RunAsync(
            ["--session", "PodWin", "network", "create", "zz-net"], default));
    }
}
