using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class Wslc305FixtureTests
{
    private static readonly RuntimeSession session = new(4, "synthetic-session");
    private static readonly RuntimeCapabilityContext storeContext = new(
        "3.0.5", "3.0.5", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

    [Theory]
    [InlineData(RuntimeChannel.Direct, 26100)]
    [InlineData(RuntimeChannel.Store, 26100)]
    [InlineData(RuntimeChannel.Direct, 26200)]
    [InlineData(RuntimeChannel.Store, 26200)]
    [InlineData(RuntimeChannel.Direct, 26300)]
    [InlineData(RuntimeChannel.Store, 26300)]
    public void QualifiedHostAdmitsReviewedReadsAndClientMutations(
        RuntimeChannel channel, int build)
    {
        var context = storeContext with { Channel = channel, WindowsBuild = build };
        foreach (var operation in new[] { RuntimeOperation.Discover, RuntimeOperation.Inventory,
                     RuntimeOperation.Inspect, RuntimeOperation.Logs, RuntimeOperation.JsonStats,
                     RuntimeOperation.JsonEvents, RuntimeOperation.NetworkInventory, RuntimeOperation.NetworkInspect })
            Assert.True(RuntimeCapabilities.Evaluate(context, operation).IsAvailable);

        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.VolumeRemove).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkRemove).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.ImageRemove).IsAvailable);
        Assert.Equal(
            ["--session", session.Name, "container", "start",
                "dd33caa20186d24694124111f51d37f9954d965a3954635d6572bc5678d63286"],
            ContainerLifecycleCommandBuilder.BuildStart(
                session,
                "dd33caa20186d24694124111f51d37f9954d965a3954635d6572bc5678d63286",
                context));
        Assert.True(RuntimeCapabilities.Evaluate(
            context, RuntimeOperation.CreateStartEnvironment).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.PullImage).IsAvailable);
    }

    [Fact]
    public async Task TaggedListFixturesUseTheReviewedInventoryArguments()
    {
        var environment = WslcJson.ParseEnvironment(Fixture("info-3.0.5.json"));
        Assert.Equal("3.0.5", environment.ClientVersion);
        Assert.Equal(session, Assert.Single(environment.Sessions));

        var runner = new QueueRunner(
            new CommandResult(0, Fixture("container-list-3.0.5.json"), ""),
            new CommandResult(0, Fixture("image-list-3.0.5.json"), ""));
        var inventory = await new WslcClient(runner).ReadInventoryAsync(session, CancellationToken.None);

        Assert.Equal("fixture", Assert.Single(inventory.Containers).Name);
        Assert.Equal(4, inventory.Images.Count);
        Assert.Equal(
            ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            runner.Calls[0]);
        Assert.Equal(
            ["--session", session.Name, "image", "list", "--all", "--no-trunc", "--format", "json"],
            runner.Calls[1]);

        Assert.Equal("synthetic-volume", Assert.Single(
            WslcJson.ParseVolumes(Fixture("volume-list-3.0.5.json"))).Name);
        Assert.Equal("1111111111111111111111111111111111111111111111111111111111111111", Assert.Single(
            WslcJson.ParseNetworks(Fixture("network-list-3.0.5.json"))).ID);
    }

    [Fact]
    public void TaggedInspectFixturesRetainThe305Shape()
    {
        var container = WslcJson.ParseContainerInspect(Fixture("container-inspect-3.0.5.json"));
        Assert.Equal("no", container.HostConfig.RestartPolicy!.Name);
        Assert.Empty(container.HostConfig.CapAdd!);
        Assert.Empty(container.HostConfig.CapDrop!);
        Assert.Equal("", container.NetworkSettings.Networks["synthetic"].IPAMConfig!.IPv6Address);

        var image = WslcJson.ParseImageInspect(Fixture("image-inspect-3.0.5.json"));
        Assert.Equal("sha256:synthetic-image", image.Id);
        var volume = WslcJson.ParseVolumeInspect(Fixture("volume-inspect-3.0.5.json"));
        Assert.Equal("synthetic-volume", volume.Name);
        var network = WslcJson.ParseNetworkInspect(Fixture("network-inspect-3.0.5.json"));
        Assert.Equal("synthetic-network", network.Name);
    }

    [Fact]
    public async Task Windows26300InspectFlowsPublishedLoopbackPortIntoBrowserLaunch()
    {
        var json = Fixture("container-inspect-3.0.5-26300.json");
        var container = WslcJson.ParseContainerInspect(json);
        var parsedCandidate = Assert.Single(PublishedPortLinkBuilder.Build(container, null));

        Assert.Equal("80", parsedCandidate.ContainerPort);
        Assert.Equal("tcp", parsedCandidate.Protocol);
        Assert.Equal("127.0.0.1", parsedCandidate.HostAddress);
        Assert.Equal(18123, parsedCandidate.HostPort);
        Assert.Equal(PortLinkDisabledReason.SchemeRequired, parsedCandidate.DisabledReason);
        Assert.Null(parsedCandidate.Url);

        var launcher = new BrowserLauncher();
        var details = new ContainerDetailsViewModel(
            LocalizationTests.English, _ => Task.FromResult(json));
        var portLinks = new PublishedPortLinksViewModel(LocalizationTests.English, launcher);

        await details.LoadAsync(CancellationToken.None);
        details.LoadPublishedPortLinks(portLinks);
        portLinks.SelectedScheme = PortLinkScheme.Http;

        var displayedCandidate = Assert.Single(portLinks.Candidates);
        Assert.True(details.HasInspect);
        Assert.True(displayedCandidate.CanOpen);
        Assert.True(portLinks.CanOpenInBrowser);
        Assert.Equal("http://127.0.0.1:18123", portLinks.SelectedUrl);

        await portLinks.OpenInBrowserAsync(CancellationToken.None);

        Assert.Equal("http://127.0.0.1:18123", launcher.LastUri);
    }

    [Fact]
    public void TaggedTelemetryFixturesCoverExecActionsAndInt64Nanoseconds()
    {
        Assert.Equal(2, WslcJson.ParseStats(Fixture("stats-samples-3.0.5.json")).Count);
        var events = Fixture("events-3.0.5.json")
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(WslcJson.ParseEvent)
            .ToArray();

        Assert.Equal(["exec_create", "exec_start", "exec_die"], events.Select(value => value.Action));
        Assert.All(events, value => Assert.True(value.TimeNano > uint.MaxValue));
    }

    [Theory]
    [InlineData("1111111111111111111111111111111111111111111111111111111111111111")]
    [InlineData("synthetic-network")]
    public async Task TaggedNetworkInspectAcceptsFullIdOrNameInStore(string target)
    {
        var runner = new QueueRunner(new CommandResult(0, Fixture("network-inspect-3.0.5.json"), ""));
        var result = await new WslcClient(runner).InspectNetworkAsync(
            session, target, storeContext, CancellationToken.None);

        Assert.Equal("1111111111111111111111111111111111111111111111111111111111111111", result.Id);
        Assert.Equal(
            ["--session", session.Name, "network", "inspect", "--format", "json", target],
            Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task TaggedNetworkInspectRejectsIdPrefixInStore()
    {
        const string prefix = "111111111111";
        var runner = new QueueRunner(new CommandResult(0, Fixture("network-inspect-3.0.5.json"), ""));
        NetworkInspect? result = null;

        var error = await Assert.ThrowsAsync<FormatException>(async () =>
        {
            result = await new WslcClient(runner).InspectNetworkAsync(
                session, prefix, storeContext, CancellationToken.None);
        });

        Assert.Null(result);
        Assert.Contains("different network inspect target", error.Message);
        Assert.Equal(
            ["--session", session.Name, "network", "inspect", "--format", "json", prefix],
            Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData("3.1.0")]
    [InlineData("3.1.0.0")]
    public void Info310ParsesWithAdditiveFieldsAndMeetsBaseline(string version)
    {
        var json = Fixture("info-3.1.0.json").Replace(
            "\"Version\":\"3.1.0\"", $"\"Version\":\"{version}\"", StringComparison.Ordinal);
        var environment = WslcJson.ParseEnvironment(json);

        Assert.Equal(version, environment.ClientVersion);
        Assert.True(environment.MeetsBaseline);
        Assert.NotEqual("WSLc version is not supported",
            DiscoveryNotice.FromEnvironment(LocalizationTests.English, environment).Title);
    }

    [Fact]
    public void ContainerInspect310ToleratesRestartCountAndStateExtras()
    {
        var container = WslcJson.ParseContainerInspect(Fixture("container-inspect-3.1.0.json"));

        Assert.Equal("synthetic-container", container.Id);
        Assert.False(container.State.Running);
        Assert.Equal(41, container.State.ExitCode);
        Assert.Contains("Paused", container.State.AdditionalFields.Keys);
        Assert.Contains("Pid", container.State.AdditionalFields.Keys);
        Assert.Equal("unless-stopped", container.HostConfig.RestartPolicy!.Name);
        Assert.Contains("RestartCount", container.AdditionalFields.Keys);
        Assert.False(RuntimeCapabilities.Evaluate(storeContext,
            RuntimeOperation.RestartPolicies).IsAvailable);
    }

    [Fact]
    public void ImageEvent310ParsesWithStatusAndId()
    {
        var value = WslcJson.ParseEvent(Fixture("events-3.1.0.json"));

        Assert.Equal("image", value.Type);
        Assert.Equal("pull", value.Action);
        Assert.Equal("sha256:synthetic", value.Actor.ID);
        Assert.Equal(1765400000000000000, value.TimeNano);
        Assert.Equal("pull", value.AdditionalFields["status"].GetString());
        Assert.Equal("synthetic:latest", value.AdditionalFields["id"].GetString());
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private sealed class QueueRunner(params CommandResult[] results) : ICommandRunner
    {
        private readonly Queue<CommandResult> results = new(results);

        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(arguments.ToArray());
            return Task.FromResult(results.Dequeue());
        }
    }

    private sealed class BrowserLauncher : IPortLinkLauncher
    {
        public string? LastUri { get; private set; }

        public Task<PortLinkLaunchResult> LaunchAsync(Uri uri, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastUri = uri.OriginalString;
            return Task.FromResult(PortLinkLaunchResult.Opened);
        }
    }
}
