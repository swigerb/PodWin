using System.Text.Json;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private static readonly string[] healthContainerNames =
        ["smoke-web-healthy", "smoke-web-unhealthy", "smoke-web-starting", "smoke-web-unreported", "smoke-web-stopped"];

    [Fact]
    public async Task HealthScenarioListsOneContainerForEachHealthStateAfterThePrimaryOne()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerHealthArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);

        var containers = (await client.ReadInventoryAsync(session, default)).Containers;

        Assert.Equal(["smoke-web", .. healthContainerNames], containers.Select(row => row.Name));
        Assert.Equal("smoke-container", containers[0].Id);
        Assert.Equal(
            [null, ContainerHealthState.Healthy, ContainerHealthState.Unhealthy, ContainerHealthState.Starting, null, null],
            containers.Select(row => ContainerHealth.FromListStatus(row.State, row.Status)));
        Assert.Equal(["running", "running", "running", "running", "running", "exited"],
            containers.Select(row => row.State));
        Assert.All(containers.Skip(1), row => Assert.Equal(64, row.Id.Length));
        Assert.Equal(6, containers.Select(row => row.Id).Distinct().Count());
        // The page sorts rows by name, so every health container must sort after the primary one to keep it first.
        Assert.All(containers.Skip(1), row =>
            Assert.True(string.Compare("smoke-web", row.Name, StringComparison.OrdinalIgnoreCase) < 0, row.Name));
    }

    [Fact]
    public async Task EveryHealthContainerInspectsWithItsOwnHealthObjectAndNeverShowsTheCommandOutput()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerHealthArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);
        var ids = NativeSmokeRuntime.HealthContainers.ToDictionary(row => row.Name, row => row.Id);
        var firstResult = new DateTimeOffset(2026, 1, 1, 0, 2, 0, TimeSpan.Zero);

        var reports = new Dictionary<string, ContainerHealthReport>();
        foreach (var name in healthContainerNames)
        {
            var raw = await fake.RunAsync(
                ["--session", session.Name, "container", "inspect", "--format", "json", ids[name]], default);
            // The fake really carries the output of every check that has run, so that dropping it is the parser's work.
            if (name is not ("smoke-web-starting" or "smoke-web-unreported"))
                Assert.Contains(NativeSmokeRuntime.HealthOutputCanary, raw.StandardOutput, StringComparison.Ordinal);
            var inspect = await client.InspectContainerAsync(session, ids[name], default);
            Assert.Equal(ids[name], inspect.Id);
            Assert.DoesNotContain(NativeSmokeRuntime.HealthOutputCanary, JsonSerializer.Serialize(inspect), StringComparison.Ordinal);
            var json = new ContainerInspectRedactor(raw.StandardOutput);
            Assert.DoesNotContain(NativeSmokeRuntime.HealthOutputCanary, json.Json, StringComparison.Ordinal);
            Assert.DoesNotContain(NativeSmokeRuntime.HealthOutputCanary, json.RevealEnvironmentValues().Json, StringComparison.Ordinal);
            reports[name] = ContainerHealth.FromInspect(inspect);
        }

        Assert.Equal(new ContainerHealthReport(ContainerHealthState.Healthy, 0, firstResult), reports["smoke-web-healthy"]);
        Assert.Equal(new ContainerHealthReport(ContainerHealthState.Unhealthy, 3, firstResult), reports["smoke-web-unhealthy"]);
        Assert.Equal(new ContainerHealthReport(ContainerHealthState.Starting, 0, null), reports["smoke-web-starting"]);
        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NotReported), reports["smoke-web-unreported"]);
        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NotRunning, 0, firstResult), reports["smoke-web-stopped"]);

        var primary = await client.InspectContainerAsync(session, "smoke-container", default);
        Assert.Equal(new ContainerHealthReport(ContainerHealthState.NoHealthCheck), ContainerHealth.FromInspect(primary));
        Assert.Equal(11, fake.Trace.Split(',').Count(entry => entry == "inspect"));
    }

    [Fact]
    public async Task ContainerActionsAlwaysListTheHealthContainersAndOnlyTheDeletedOneLeaves()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerActionsArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);

        var containers = (await client.ReadInventoryAsync(session, default)).Containers;

        Assert.Equal(["smoke-web", .. healthContainerNames], containers.Select(row => row.Name));
        Assert.Equal(NativeSmokeRuntime.ContainerActionsId, containers[0].Id);
        Assert.Equal(
            [null, ContainerHealthState.Healthy, ContainerHealthState.Unhealthy, ContainerHealthState.Starting, null, null],
            containers.Select(row => ContainerHealth.FromListStatus(row.State, row.Status)));

        // The first list read after the delete fails once, as a real list can lag behind. Then the others stay.
        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        await fake.RunAsync(
            ContainerLifecycleCommandBuilder.BuildRemove(
                session, NativeSmokeRuntime.ContainerActionsId, context, true, true),
            default);
        await Assert.ThrowsAsync<WslcCommandException>(() => client.ReadInventoryAsync(session, default));
        Assert.Equal(healthContainerNames, (await client.ReadInventoryAsync(session, default)).Containers.Select(row => row.Name));
    }

    [Fact]
    public async Task OtherScenariosKeepTheirSingleContainerAndRefuseTheHealthContainers()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);

        Assert.Equal("smoke-web", Assert.Single((await client.ReadInventoryAsync(session, default)).Containers).Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json",
                NativeSmokeRuntime.HealthContainers[0].Id], default));
    }

    [Theory]
    [InlineData("--native-smoke-large-inventory")]
    [InlineData("--native-smoke-container-actions")]
    [InlineData("--native-smoke-owned-session")]
    public void TheHealthScenarioRunsAlone(string other) =>
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerHealthArgument, other]));

    [Theory]
    [InlineData("--native-smoke-pseudo-locale")]
    [InlineData("--native-smoke-rtl")]
    [InlineData("--native-smoke-language=de-DE")]
    public async Task TheHealthScenarioAcceptsTheTextModifiersLikeTheContainerActions(string modifier)
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerHealthArgument, modifier]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(default)).Sessions);

        Assert.Equal(6, (await client.ReadInventoryAsync(session, default)).Containers.Count);
    }
}
