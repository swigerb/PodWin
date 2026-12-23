using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class BatchedInspectTests
{
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static string[] Ids(int count) => Enumerable.Range(0, count).Select(index => $"id-{index:D3}").ToArray();

    private static async Task<string[]> Inspect(
        WslcClient client, bool network, IReadOnlyList<string> ids, CancellationToken token = default) => network
        ? (await client.InspectNetworksAsync(session, ids, Known, token)).Select(item => item.Id).ToArray()
        : (await client.InspectContainersAsync(session, ids, token)).Select(item => item.Id).ToArray();

    private static string Payload(bool network, params string[] ids) => network
        ? BatchInspectFakes.NetworkInspectArray(ids.Select(id => (id, "n-" + id)).ToArray())
        : BatchInspectFakes.ContainerInspectArray(ids);

    private static string BlankSecondName(string payload)
    {
        var array = System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsArray();
        array[1]!["Name"] = " ";
        return array.ToJsonString();
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(false, 1, 1)]
    [InlineData(false, 32, 1)]
    [InlineData(false, 33, 2)]
    [InlineData(false, 64, 2)]
    [InlineData(false, 65, 3)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 1)]
    [InlineData(true, 32, 1)]
    [InlineData(true, 33, 2)]
    [InlineData(true, 64, 2)]
    [InlineData(true, 65, 3)]
    public async Task LaunchCountIsCeilingOfCountOver32(bool network, int count, int launches)
    {
        var runner = new BatchInspectFakes.InspectRunner();
        var ids = Ids(count);

        var result = await Inspect(new WslcClient(runner), network, ids);

        Assert.Equal(ids, result);
        Assert.Equal(launches, runner.Calls.Count);
        Assert.Equal(ids, runner.Calls.SelectMany(call => call[6..]));
        Assert.All(runner.Calls, call =>
        {
            Assert.Equal(["--session", "Dev & Test", network ? "network" : "container", "inspect", "--format", "json"], call[..6]);
            Assert.InRange(call.Length - 6, 1, 32);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResultOrderFollowsTheRequestEvenWhenTheRuntimeReordersTheArray(bool network)
    {
        var runner = new BatchInspectFakes.InspectRunner { Override = argv => new(0, Payload(network, argv[6..].Reverse().ToArray()), "") };
        var ids = Ids(40);

        Assert.Equal(ids, await Inspect(new WslcClient(runner), network, ids));
        Assert.Equal(2, runner.Calls.Count);
    }

    [Fact]
    public async Task ContainerBatchAcceptsWslc304InspectShape()
    {
        var template = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "container-inspect-3.0.4.json")))!.AsArray()[0]!;
        var ids = new[] { "id-a", "id-b" };
        System.Text.Json.Nodes.JsonArray payload = [];
        foreach (var id in ids)
        {
            var item = template.DeepClone();
            item["Id"] = id;
            payload.Add(item);
        }
        var runner = new BatchInspectFakes.InspectRunner
        {
            Override = _ => new(0, payload.ToJsonString(), "")
        };

        var results = await new WslcClient(runner).InspectContainersAsync(session, ids, default);

        Assert.Equal(ids, results.Select(result => result.Id));
        Assert.All(results, result =>
        {
            Assert.Null(result.HostConfig.RestartPolicy);
            Assert.Null(result.HostConfig.CapAdd);
            Assert.Null(result.HostConfig.CapDrop);
            Assert.Null(result.NetworkSettings.Networks["synthetic-304"].IPAMConfig!.IPv6Address);
        });
    }

    [Theory]
    [InlineData(false, "omitted")]
    [InlineData(false, "extra")]
    [InlineData(false, "duplicate")]
    [InlineData(false, "unrequested")]
    [InlineData(false, "invalid")]
    [InlineData(false, "null")]
    [InlineData(false, "object")]
    [InlineData(false, "truncated")]
    [InlineData(true, "omitted")]
    [InlineData(true, "extra")]
    [InlineData(true, "duplicate")]
    [InlineData(true, "unrequested")]
    [InlineData(true, "invalid")]
    [InlineData(true, "null")]
    [InlineData(true, "object")]
    [InlineData(true, "truncated")]
    public async Task BatchFailsClosedWithoutLeakingThePayload(bool network, string shape)
    {
        var output = shape switch
        {
            "omitted" => Payload(network, "a"),
            "extra" => Payload(network, "a", "b", "c"),
            "duplicate" => Payload(network, "a", "a"),
            "unrequested" => Payload(network, "a", "c"),
            "invalid" => BlankSecondName(Payload(network, "a", "b")),
            "null" => "[null,null]",
            "object" => """{"sensitive-payload":1}""",
            _ => """[{"sensitive-payload":"""
        };
        var runner = new BatchInspectFakes.InspectRunner { Override = _ => new(0, output, "") };

        var error = await Assert.ThrowsAsync<FormatException>(() => Inspect(new WslcClient(runner), network, ["a", "b"]));

        Assert.Contains("every requested target must be returned exactly once", error.Message);
        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonzeroExitInAnyChunkThrowsRedactedErrorAndDiscardsEarlierChunks(bool network)
    {
        var launch = 0;
        var runner = new BatchInspectFakes.InspectRunner
        {
            Override = _ => ++launch == 2 ? new(5, "sensitive-payload", "sensitive-payload") : null
        };

        var error = await Assert.ThrowsAsync<WslcCommandException>(() => Inspect(new WslcClient(runner), network, Ids(33)));

        Assert.Equal(5, error.ExitCode);
        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.Equal(2, runner.Calls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidTargetsSessionsAndCancellationNeverLaunch(bool network)
    {
        var runner = new BatchInspectFakes.InspectRunner();
        var client = new WslcClient(runner);
        foreach (var ids in new[] { null!, ["-x"], [""], [" "], new[] { "a", "a" } })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => Inspect(client, network, ids));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => network
            ? client.InspectNetworksAsync(new(-1, "test"), ["a"], Known, default)
            : client.InspectContainersAsync(new(-1, "test"), ["a"], default));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Inspect(client, network, ["a"], canceled.Token));
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationBetweenChunksStopsBeforeTheNextLaunch(bool network)
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new BatchInspectFakes.InspectRunner
        {
            Override = argv =>
            {
                cancellation.Cancel();
                return BatchInspectFakes.InspectRunner.Generate(argv);
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Inspect(new WslcClient(runner), network, Ids(33), cancellation.Token));

        Assert.Single(runner.Calls);
    }

    [Fact]
    public async Task UnsupportedNetworkContextIsRejectedBeforeAnyLaunch()
    {
        var runner = new BatchInspectFakes.InspectRunner();
        var client = new WslcClient(runner);
        foreach (var ids in new[] { Array.Empty<string>(), ["a"] })
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                client.InspectNetworksAsync(session, ids, Known with { ClientVersion = "3.0.2" }, default));
        Assert.Empty(runner.Calls);
    }
}
