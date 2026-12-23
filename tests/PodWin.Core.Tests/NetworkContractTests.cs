using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class NetworkContractTests
{
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static string Fixture(bool inspect) => File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", inspect ? "network-inspect.json" : "network-list.json"));
    private static string Wrap(bool inspect, string row) => inspect ? $"[{row}]" : row;
    private static object Parse(bool inspect, string output) =>
        inspect ? WslcJson.ParseNetworkInspect(output) : WslcJson.ParseNetworks(output);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactSessionCommandsReturnTypedSyntheticData(bool inspect)
    {
        var runner = new FakeRunner(new(0, Fixture(inspect), "nonfatal diagnostic"));
        var client = new WslcClient(runner);
        using var cancellation = new CancellationTokenSource();
        if (inspect)
        {
            var network = await client.InspectNetworkAsync(new(4, "Dev & Test"), "synthetic-network", Known, cancellation.Token);
            Assert.Equal(["--session", "Dev & Test", "network", "inspect", "--format", "json", "synthetic-network"], runner.Arguments!);
            Assert.Equal("synthetic-network-id", network.Id);
            Assert.Equal("synthetic-network", network.Name);
            Assert.Equal("bridge", network.Driver);
            Assert.Equal("local", network.Scope);
            Assert.Equal("2026-01-01T00:00:00Z", network.Created);
            Assert.True(network.EnableIPv4);
            Assert.All(new[] { network.EnableIPv6, network.Internal, network.Attachable, network.Ingress, network.ConfigOnly }, value => Assert.False(value));
            Assert.Equal("", network.ConfigFrom.Network);
            Assert.Equal("default", network.IPAM.Driver);
            var config = Assert.Single(network.IPAM.Config!);
            Assert.Equal("192.0.2.0/24", config.Subnet);
            Assert.Equal("192.0.2.1", config.Gateway);
            Assert.Equal("", config.IPRange);
            var endpoint = Assert.Single(network.Containers).Value;
            Assert.Equal(("fixture-container", "synthetic-endpoint", "02:00:00:00:00:01", "192.0.2.2/24", ""),
                (endpoint.Name, endpoint.EndpointID, endpoint.MacAddress, endpoint.IPv4Address, endpoint.IPv6Address));
            Assert.Empty(network.Options);
            Assert.Empty(network.IPAM.Options);
            Assert.Equal("synthetic", network.Labels["fixture"]);
            Assert.True(network.Status.GetProperty("synthetic").GetBoolean());
            Assert.All(new[] { network.AdditionalFields, network.ConfigFrom.AdditionalFields,
                network.IPAM.AdditionalFields, config.AdditionalFields, endpoint.AdditionalFields },
                fields => Assert.True(fields["FutureNetwork"].GetBoolean()));
        }
        else
        {
            var network = Assert.Single(await client.ReadNetworksAsync(new(4, "Dev & Test"), Known, cancellation.Token));
            Assert.Equal(["--session", "Dev & Test", "network", "list", "--no-trunc", "--format", "json"], runner.Arguments!);
            Assert.Equal(("synthetic-network-id", "synthetic-network", "bridge", "local"),
                (network.ID, network.Name, network.Driver, network.Scope));
            Assert.Equal(("true", "false", "false", "fixture=synthetic"),
                (network.IPv4, network.IPv6, network.Internal, network.Labels));
            Assert.Equal("2026-01-01 00:00:00 +0000 UTC", network.CreatedAt);
            Assert.True(network.AdditionalFields["FutureNetwork"].GetBoolean());
            Assert.Equal(2, WslcJson.ParseNetworks(Fixture(false).Trim() + "\n\n" + Fixture(false)).Count);
        }
        Assert.Equal(cancellation.Token, runner.Token);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("null")]
    [InlineData("{\"sensitive-payload\":")]
    public void EmptyAndMalformedFramingCannotBecomeInspectSuccess(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) Assert.Empty(WslcJson.ParseNetworks(output));
        else
        {
            var listError = Assert.Throws<FormatException>(() => WslcJson.ParseNetworks(output));
            Assert.DoesNotContain("sensitive-payload", listError.ToString());
        }
        var error = Assert.Throws<FormatException>(() => WslcJson.ParseNetworkInspect(output));
        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.Throws<FormatException>(() => WslcJson.ParseNetworks(Fixture(false) + "\n" + "{}"));
        var row = JsonNode.Parse(Fixture(true))![0]!;
        Assert.Throws<FormatException>(() => WslcJson.ParseNetworkInspect($"[{row},{row}]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RequiredFieldsAtEveryTypedLevelRejectMissingNullWrongTypesAndDuplicates(bool inspect)
    {
        var row = inspect ? JsonNode.Parse(Fixture(true))![0]!.AsObject() : JsonNode.Parse(Fixture(false))!.AsObject();
        string[][] paths = inspect ? [[], ["ConfigFrom"], ["IPAM"], ["IPAM", "Config", "0"], ["Containers", "synthetic-container"]] : [[]];
        foreach (var path in paths)
        {
            foreach (var field in At(row, path).Select(pair => pair.Key).Where(key =>
                key is not ("FutureNetwork" or "Status" or "Config" or "Gateway" or "IPRange")).ToArray())
            {
                foreach (var replacement in new[] { "null", "42", "missing" })
                {
                    var changed = row.DeepClone().AsObject();
                    if (replacement == "missing") At(changed, path).Remove(field);
                    else At(changed, path)[field] = JsonNode.Parse(replacement);
                    Assert.Throws<FormatException>(() => Parse(inspect, Wrap(inspect, changed.ToJsonString())));
                }
            }
        }
        foreach (var field in inspect ? new[] { "Id", "Name", "Driver", "Scope" } : new[] { "ID", "Name", "Driver", "Scope", "IPv4", "IPv6", "Internal" })
        {
            var changed = row.DeepClone().AsObject();
            changed[field] = " ";
            Assert.Throws<FormatException>(() => Parse(inspect, Wrap(inspect, changed.ToJsonString())));
        }
        Assert.Throws<FormatException>(() => Parse(inspect, Fixture(inspect).Replace(
            "\"Name\":", "\"Name\":\"duplicate\",\"Name\":", StringComparison.Ordinal)));
    }

    [Fact]
    public void OptionalIpamAndMapEntriesRemainStrict()
    {
        var row = JsonNode.Parse(Fixture(true))![0]!.AsObject();
        string[][] paths = [["Options"], ["Labels"], ["IPAM", "Options"], ["Containers"]];
        foreach (var path in paths)
        {
            var changed = row.DeepClone().AsObject();
            var parent = At(changed, path[..^1]);
            parent[path[^1]] = JsonNode.Parse("{\"key\":null}");
            Assert.Throws<FormatException>(() => WslcJson.ParseNetworkInspect(Wrap(true, changed.ToJsonString())));
        }
        foreach (var value in new[] { "[null]", "42", "[{}]", "[{\"Subnet\":\"test\",\"Gateway\":null}]" })
        {
            row["IPAM"]!["Config"] = JsonNode.Parse(value);
            Assert.Throws<FormatException>(() => WslcJson.ParseNetworkInspect(Wrap(true, row.ToJsonString())));
        }
        foreach (var value in new[] { "null", "[]", "[{\"Subnet\":\"192.0.2.0/24\"}]" })
        {
            row["IPAM"]!["Config"] = JsonNode.Parse(value);
            _ = WslcJson.ParseNetworkInspect(Wrap(true, row.ToJsonString()));
        }
        row["IPAM"]!.AsObject().Remove("Config");
        _ = WslcJson.ParseNetworkInspect(Wrap(true, row.ToJsonString()));
        row.Remove("Status");
        Assert.Throws<FormatException>(() => WslcJson.ParseNetworkInspect(Wrap(true, row.ToJsonString())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailuresDiscardMissingAndPartialResultsWithoutLeakingDiagnostics(bool inspect)
    {
        foreach (var output in new[] { "", "[]", Fixture(inspect) })
        {
            var client = new WslcClient(new FakeRunner(new(1, output, "sensitive-payload")));
            var error = await Assert.ThrowsAsync<WslcCommandException>(() => Read(client, inspect, new(1, "test")));
            Assert.Equal(1, error.ExitCode);
            Assert.DoesNotContain("sensitive-payload", error.ToString());
        }
        var runner = new FakeRunner(new(0, Fixture(inspect), ""));
        var validClient = new WslcClient(runner);
        foreach (var session in new[] { new RuntimeSession(-1, "test"), new(1, " "), new(1, "--default") })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => Read(validClient, inspect, session));
        foreach (var target in new[] { "", " ", "--all" })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => validClient.InspectNetworkAsync(new(1, "test"), target, Known, CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Read(validClient, inspect, new(1, "test"), canceled.Token));
        Assert.Null(runner.Arguments);
        runner.Failure = new TimeoutException("bounded fake timeout");
        await Assert.ThrowsAsync<TimeoutException>(() => Read(validClient, inspect, new(1, "test")));
    }

    private static async Task Read(WslcClient client, bool inspect, RuntimeSession session, CancellationToken token = default)
    {
        if (inspect) await client.InspectNetworkAsync(session, "synthetic-network", Known, token);
        else await client.ReadNetworksAsync(session, Known, token);
    }

    [Fact]
    public async Task InspectRejectsDifferentTargetAndAcceptsExactListId()
    {
        var client = new WslcClient(new FakeRunner(new(0, Fixture(true), "")));
        await Assert.ThrowsAsync<FormatException>(() =>
            client.InspectNetworkAsync(new(1, "test"), "replacement", Known, default));
        Assert.Equal("synthetic-network", (await client.InspectNetworkAsync(
            new(1, "test"), "synthetic-network-id", Known, default)).Name);
    }
    private static JsonObject At(JsonObject row, string[] path)
    {
        JsonNode node = row;
        foreach (var key in path) node = node is JsonArray array ? array[int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)]! : node[key]!;
        return node.AsObject();
    }
    private sealed class FakeRunner(CommandResult result) : ICommandRunner
    {
        public string[]? Arguments { get; private set; }
        public CancellationToken Token { get; private set; }
        public Exception? Failure { get; set; }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments = arguments.ToArray();
            Token = cancellationToken;
            return Failure is { } failure ? Task.FromException<CommandResult>(failure) : Task.FromResult(result);
        }
    }
}
