using System.Text.Json;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// The listing scenario takes the pictures of the Store listing and of the user guide, so it has to look like one believable PC:
/// the session that PodWin made on WSLc 3.1.0, five containers that people know, and nothing that names a test. The services of
/// the app read it through the same fake that every other scenario uses, so a table that the parsers refuse is found here.
/// </summary>
public sealed class NativeSmokeListingTests
{
    private static readonly RuntimeSession owned = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

    private static readonly string[] namesOfATest =
        ["smoke", "synthetic", "fixture", "sandbox-a", "3.0.4", "example.invalid", "fake"];

    private static (NativeSmokeRuntime Fake, WslcClient Client, IDisposable[] Held) Start(params string[] more)
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ListingArgument, .. more]);
        var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        return (fake, new WslcClient(fake), [lease, owner]);
    }

    private static void Release(IDisposable[] held)
    {
        foreach (var item in held)
            item.Dispose();
    }

    [Fact]
    public async Task ThePodWinSessionIsTheOnlySessionAndWslcIsThreePointOneZero()
    {
        var (_, client, held) = Start();
        try
        {
            var environment = await client.DiscoverAsync(default);

            Assert.Equal("3.1.0", environment.ClientVersion);
            Assert.Equal("3.1.0", environment.ManagerVersion);
            Assert.Equal(owned, Assert.Single(environment.Sessions));
            Assert.True(environment.MeetsBaseline);
        }
        finally
        {
            Release(held);
        }
    }

    [Fact]
    public async Task TheInventoryHoldsTheContainersAndImagesThatPeopleKnowWithTheirHealthPortsAndOneThatStopped()
    {
        var (_, client, held) = Start();
        try
        {
            var inventory = await client.ReadInventoryAsync(owned, default);

            Assert.Equal(NativeSmokeRuntime.ListingContainerNames.Order(), inventory.Containers.Select(row => row.Name).Order());
            Assert.Equal(NativeSmokeRuntime.ListingImageNames.Order(),
                inventory.Images.Select(row => row.Repository + ":" + row.Tag).Order());
            var stopped = Assert.Single(inventory.Containers, row => row.State != "running");
            Assert.Equal("nightly-backup", stopped.Name);
            var web = Assert.Single(inventory.Containers, row => row.Name == "nginx-web");
            // PodWin's own Run publishes only on 127.0.0.1 and refuses 0.0.0.0, so no PC of the pictures has such a port.
            Assert.Equal("127.0.0.1:8080->80/tcp", web.Ports);
            Assert.All(inventory.Containers, row => Assert.DoesNotContain("0.0.0.0", row.Ports, StringComparison.Ordinal));
            Assert.Equal(ContainerHealthState.Healthy, ContainerHealth.FromListStatus(web.State, web.Status));
            Assert.All(inventory.Containers.Where(row => row.State == "running" && row.Name != "task-worker"),
                row => Assert.Equal(ContainerHealthState.Healthy, ContainerHealth.FromListStatus(row.State, row.Status)));
            Assert.All(inventory.Containers, row => Assert.Equal(64, row.Id.Length));

            foreach (var row in inventory.Containers)
            {
                var inspected = await client.InspectContainerAsync(owned, row.Id, default);
                Assert.Equal(row.Id, inspected.Id);
                Assert.Equal(row.State == "running", inspected.State.Running);
                Assert.All(inspected.Ports.Values.SelectMany(bindings => bindings),
                    binding => Assert.Equal("127.0.0.1", binding.HostIp));
            }
            foreach (var image in inventory.Images)
                Assert.Equal(image.Id, (await client.InspectImageAsync(owned, image.Id, default)).Id);
        }
        finally
        {
            Release(held);
        }
    }

    [Fact]
    public async Task TheNetworksAndVolumesAreRealRowsThatNameTheirMembers()
    {
        var (_, client, held) = Start();
        try
        {
            var networks = await client.ReadNetworksAsync(owned, capabilities, default);

            Assert.Equal(NativeSmokeRuntime.ListingNetworkNames.Order(), networks.Select(row => row.Name).Order());
            var app = await client.InspectNetworkAsync(
                owned, Assert.Single(networks, row => row.Name == "app-net").ID, capabilities, default);
            Assert.Equal(
                ["nginx-web", "postgres-db", "redis-cache", "task-worker"],
                app.Containers.Values.Select(member => member.Name).Order());
            var backend = await client.InspectNetworkAsync(
                owned, Assert.Single(networks, row => row.Name == "backend").ID, capabilities, default);
            Assert.True(backend.Internal);

            var volumes = await client.ReadVolumesAsync(owned, default);
            Assert.Equal(NativeSmokeRuntime.ListingVolumeNames.Order(), volumes.Select(row => row.Name).Order());
            Assert.All(volumes, row => Assert.NotEqual("N/A", row.Size));
            Assert.Equal("pgdata", (await client.InspectVolumeAsync(owned, "pgdata", default)).Name);
        }
        finally
        {
            Release(held);
        }
    }

    [Fact]
    public async Task NothingThatTheScenarioShowsNamesATest()
    {
        var (fake, client, held) = Start();
        string[] texts;
        try
        {
            var inventory = await client.ReadInventoryAsync(owned, default);
            var networks = await client.ReadNetworksAsync(owned, capabilities, default);
            var volumes = await client.ReadVolumesAsync(owned, default);
            var inspected = new List<string>();
            foreach (var row in inventory.Containers)
                inspected.Add(await client.InspectContainerJsonAsync(owned, row.Id, default));
            foreach (var network in networks)
                inspected.Add(JsonSerializer.Serialize(await client.InspectNetworkAsync(owned, network.ID, capabilities, default)));
            var usage = Enumerable.Range(1, 25).SelectMany(reading => NativeSmokeRuntime.ListingUsageRows(reading))
                .SelectMany(row => new[] { row.Name, row.CPUPerc, row.MemUsage, row.MemPerc, row.NetIO, row.BlockIO });
            var snapshot = fake.AgentSandbox;
            texts =
            [
                JsonSerializer.Serialize(inventory),
                JsonSerializer.Serialize(networks),
                JsonSerializer.Serialize(volumes),
                .. inspected,
                .. usage,
                .. NativeSmokeRuntime.ListingLogLines(),
                snapshot.Status, snapshot.ClientConfiguration
            ];
        }
        finally
        {
            Release(held);
        }

        foreach (var text in texts)
            foreach (var name in namesOfATest)
                Assert.DoesNotContain(name, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ThreeSandboxesStandForAnAgentWithoutAnAllowlistAndTheUsageMovesSoThatALiveRunDrawsCharts()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ListingArgument]);
        var snapshot = fake.AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.Equal(3, snapshot.SandboxList.Length);
        Assert.Equal(2, snapshot.SandboxList.Count(sandbox => sandbox.State == SandboxState.Running));
        Assert.Single(snapshot.SandboxList, sandbox => sandbox.State == SandboxState.Stopped);
        Assert.Equal(3, snapshot.SandboxList.Select(sandbox => sandbox.Id).Distinct().Count());
        // A card shows the hosts that a sandbox was allowed to reach only when it has a policy, and the shipped build has none.
        Assert.True(snapshot.Configurations is null or { Count: 0 });
        Assert.NotNull(snapshot.OutputBytesUsed);
        Assert.All(snapshot.SandboxList, sandbox => Assert.True(snapshot.OutputBytesUsed!.ContainsKey(sandbox.Id)));

        var rows = NativeSmokeRuntime.ListingUsageRows(12);
        Assert.Equal(["nginx-web", "postgres-db", "redis-cache", "task-worker"], rows.Select(row => row.Name).Order());
        foreach (var name in rows.Select(row => row.Name))
        {
            var cpu = Enumerable.Range(1, 25).Select(reading =>
                NativeSmokeRuntime.ListingUsageRows(reading).Single(row => row.Name == name).CPUPerc).Distinct().Count();
            Assert.True(cpu >= 10, $"{name}: a chart of {cpu} different CPU values is a line that hardly moves.");
        }
    }

    [Fact]
    public void TheScenarioRunsAloneOrWithALanguageAndNeverWithAnotherScenario()
    {
        Assert.NotNull(NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ListingArgument, "--native-smoke-language=de-DE"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ListingArgument, NativeSmokeRuntime.OwnedSessionArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ListingArgument, NativeSmokeRuntime.PullAndRunArgument]));
    }

    // The pictures of a language show the dates, times and numbers of a PC in that language: 24.12.2026 and 18.420, not 12/24/2026.
    // A journey that only picks a language for its texts keeps the culture of the PC that runs it.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void OnlyTheListingScenarioTakesTheCultureOfItsLanguage(string language)
    {
        var option = $"--native-smoke-language={language}";

        Assert.Equal(language, NativeSmokeRuntime.ResolveListingCulture([NativeSmokeRuntime.ListingArgument, option])?.Name);
        Assert.Equal(language, NativeSmokeRuntime.ResolveListingCulture([option, NativeSmokeRuntime.ListingArgument])?.Name);
        Assert.Null(NativeSmokeRuntime.ResolveListingCulture([option]));
        Assert.Null(NativeSmokeRuntime.ResolveListingCulture([NativeSmokeRuntime.OwnedSessionArgument, option]));
        Assert.Null(NativeSmokeRuntime.ResolveListingCulture([NativeSmokeRuntime.PullAndRunArgument, option]));
        Assert.Null(NativeSmokeRuntime.ResolveListingCulture([NativeSmokeRuntime.ListingArgument]));
        Assert.Null(NativeSmokeRuntime.ResolveListingCulture(
            [NativeSmokeRuntime.ListingArgument, NativeSmokeRuntime.PseudoLocaleArgument]));
    }

    // The file needs the Windows App SDK, so the tests do not run it: they read that it sets the culture that the scenario resolves,
    // for the UI thread (which starts the app) and for every thread that is made later.
    [Fact]
    public void TheCultureIsSetForTheUiThreadAndForEveryOtherThread()
    {
        var source = SourceTree.Read(@"src\PodWin.App\NativeSmokePseudoLocale.cs").ReplaceLineEndings("\n");

        Assert.Contains("NativeSmokeRuntime.ResolveListingCulture(arguments) is { } culture", source, StringComparison.Ordinal);
        Assert.Contains("CultureInfo.DefaultThreadCurrentCulture = culture;", source, StringComparison.Ordinal);
        Assert.Contains("CultureInfo.CurrentCulture = culture;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheListingFileIsLeftOutOfTheShippedBuildsLikeEveryOtherSmokeFile()
    {
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(
            AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        var exclusion = Assert.Single(project.Descendants("Compile"),
            element => (string?)element.Attribute("Remove") == "NativeSmokeRuntime.Listing.cs");
        Assert.Equal("'$(Configuration)' != 'NativeSmoke'", (string?)exclusion.Parent!.Attribute("Condition"));
    }
}
