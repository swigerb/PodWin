using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class WslcResourceCommandContractTests
{
    private static readonly RuntimeSession session = new(4, "Dev & Test");
    private static readonly RuntimeCapabilityContext networkCapabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    public enum ResourceOperation
    {
        VolumeList,
        VolumeInspect,
        NetworkList,
        NetworkInspect
    }

    [Theory]
    [InlineData(ResourceOperation.VolumeList)]
    [InlineData(ResourceOperation.VolumeInspect)]
    [InlineData(ResourceOperation.NetworkList)]
    [InlineData(ResourceOperation.NetworkInspect)]
    public async Task SuccessfulCommandsUseExactArgvAndReturnTypedFixture(ResourceOperation operation)
    {
        var runner = new FakeRunner(new(0, Fixture(operation), "synthetic diagnostic"));
        var result = await Invoke(new WslcClient(runner), operation);

        Assert.Equal(ExpectedArguments(operation), Assert.Single(runner.Calls));
        switch (operation)
        {
            case ResourceOperation.VolumeList:
                Assert.Equal("synthetic-volume",
                    Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<VolumeSummary>>(result)).Name);
                break;
            case ResourceOperation.VolumeInspect:
                Assert.Equal("synthetic-volume", Assert.IsType<VolumeInspect>(result).Name);
                break;
            case ResourceOperation.NetworkList:
                Assert.Equal("synthetic-network",
                    Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<NetworkSummary>>(result)).Name);
                break;
            case ResourceOperation.NetworkInspect:
                Assert.Equal("synthetic-network", Assert.IsType<NetworkInspect>(result).Name);
                break;
        }
    }

    [Theory]
    [InlineData(ResourceOperation.VolumeList)]
    [InlineData(ResourceOperation.VolumeInspect)]
    [InlineData(ResourceOperation.NetworkList)]
    [InlineData(ResourceOperation.NetworkInspect)]
    public async Task EmptyOutputIsAnEmptyListButNotAValidInspect(ResourceOperation operation)
    {
        var runner = new FakeRunner(new(0, "", ""));
        var client = new WslcClient(runner);

        if (operation is ResourceOperation.VolumeList or ResourceOperation.NetworkList)
            Assert.Empty(Assert.IsAssignableFrom<System.Collections.IEnumerable>(await Invoke(client, operation)));
        else
            await Assert.ThrowsAsync<FormatException>(() => Invoke(client, operation));

        Assert.Equal(ExpectedArguments(operation), Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(ResourceOperation.VolumeList)]
    [InlineData(ResourceOperation.VolumeInspect)]
    [InlineData(ResourceOperation.NetworkList)]
    [InlineData(ResourceOperation.NetworkInspect)]
    public async Task NonzeroExitRejectsEvenValidOutput(ResourceOperation operation)
    {
        var runner = new FakeRunner(new(7, Fixture(operation), "synthetic failure detail"));
        var error = await Assert.ThrowsAsync<WslcCommandException>(
            () => Invoke(new WslcClient(runner), operation));

        Assert.Equal(7, error.ExitCode);
        Assert.DoesNotContain("synthetic failure detail", error.ToString());
        Assert.Equal(ExpectedArguments(operation), Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(ResourceOperation.VolumeList)]
    [InlineData(ResourceOperation.VolumeInspect)]
    [InlineData(ResourceOperation.NetworkList)]
    [InlineData(ResourceOperation.NetworkInspect)]
    public async Task MalformedSuccessfulOutputFailsParsing(ResourceOperation operation)
    {
        var runner = new FakeRunner(new(0, "{\"sensitive-payload\":", ""));

        var error = await Assert.ThrowsAsync<FormatException>(
            () => Invoke(new WslcClient(runner), operation));

        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.Equal(ExpectedArguments(operation), Assert.Single(runner.Calls));
    }

    private static async Task<object> Invoke(WslcClient client, ResourceOperation operation)
    {
        return operation switch
        {
            ResourceOperation.VolumeList => await client.ReadVolumesAsync(session, CancellationToken.None),
            ResourceOperation.VolumeInspect => await client.InspectVolumeAsync(session, "synthetic-volume", CancellationToken.None),
            ResourceOperation.NetworkList => await client.ReadNetworksAsync(session, networkCapabilities, CancellationToken.None),
            ResourceOperation.NetworkInspect => await client.InspectNetworkAsync(
                session, "synthetic-network", networkCapabilities, CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    private static string[] ExpectedArguments(ResourceOperation operation) => operation switch
    {
        ResourceOperation.VolumeList =>
            ["--session", session.Name, "volume", "list", "--format", "json"],
        ResourceOperation.VolumeInspect =>
            ["--session", session.Name, "volume", "inspect", "--format", "json", "synthetic-volume"],
        ResourceOperation.NetworkList =>
            ["--session", session.Name, "network", "list", "--no-trunc", "--format", "json"],
        ResourceOperation.NetworkInspect =>
            ["--session", session.Name, "network", "inspect", "--format", "json", "synthetic-network"],
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static string Fixture(ResourceOperation operation)
    {
        var name = operation switch
        {
            ResourceOperation.VolumeList => "volume-list.json",
            ResourceOperation.VolumeInspect => "volume-inspect.json",
            ResourceOperation.NetworkList => "network-list.json",
            ResourceOperation.NetworkInspect => "network-inspect.json",
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    }

    private sealed class FakeRunner(CommandResult result) : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(arguments.ToArray());
            return Task.FromResult(result);
        }
    }
}
