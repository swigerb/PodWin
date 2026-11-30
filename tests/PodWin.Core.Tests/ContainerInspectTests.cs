using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerInspectTests
{
    private static readonly string[] requiredFieldChanges = ["missing", "null", "wrong-type"];
    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));
    private static string Fixture304 => File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect-3.0.4.json"));

    [Fact]
    public async Task ContainerInspectUsesExactSessionAndReturnsTypedDataWithExtensions()
    {
        var runner = new FakeRunner(new(0, Fixture, ""));
        var container = await new WslcClient(runner).InspectContainerAsync(new(4, "Dev & Test"), "fixture & name", CancellationToken.None);
        Assert.Equal(["--session", "Dev & Test", "container", "inspect", "--format", "json", "fixture & name"], runner.Arguments!);
        Assert.Equal("synthetic-container", container.Id);
        Assert.Equal("/synthetic", container.Name);
        Assert.Equal("2026-01-01T00:00:00Z", container.Created);
        Assert.Equal("sha256:synthetic-image", container.Image);
        Assert.False(container.State.Running);
        Assert.Equal(41, container.State.ExitCode);
        Assert.Equal("REDACTED", container.State.Health!.Log[0].Output);
        Assert.Equal(-1, container.HostConfig.Ulimits[0].Soft);
        Assert.Equal("no", container.HostConfig.RestartPolicy!.Name);
        Assert.Equal(0, container.HostConfig.RestartPolicy.MaximumRetryCount);
        Assert.Empty(container.HostConfig.CapAdd!);
        Assert.Empty(container.HostConfig.CapDrop!);
        Assert.Equal(["FIXTURE=REDACTED"], container.Config.Env!);
        Assert.Equal(["fixture"], container.Config.Cmd!);
        Assert.Null(container.Config.Entrypoint);
        Assert.Equal(["NONE"], container.Config.Healthcheck!.Test!);
        Assert.Equal("8080", container.Ports["8080/tcp"][0].HostPort);
        Assert.False(container.Mounts[0].ReadWrite);
        Assert.Equal("synthetic", container.Labels["fixture"]);
        Assert.Equal(0, container.SizeRw);
        Assert.Equal(4096, container.SizeRootFs);
        var endpoint = container.NetworkSettings.Networks["synthetic"];
        Assert.Equal(24, endpoint.IPPrefixLen);
        Assert.Equal("192.0.2.2", endpoint.IPAddress);
        Assert.Empty(endpoint.IPAMConfig!.LinkLocalIPs);
        Assert.Equal("", endpoint.IPAMConfig!.IPv6Address);
        Assert.Equal(2, container.AdditionalFields["FutureContainer"].GetProperty("revision").GetInt32());
        Assert.Equal(JsonValueKind.Null, container.State.Health.Log[0].AdditionalFields["FutureResult"].ValueKind);
        foreach (var (value, field) in new (ContainerInspectObject, string)[]
        {
            (container.State, "FutureState"), (container.State.Health, "FutureHealth"),
            (container.HostConfig, "FutureHost"), (container.HostConfig.Ulimits[0], "FutureLimit"),
            (container.HostConfig.RestartPolicy!, "FuturePolicy"), (container.Config, "FutureConfig"),
            (container.Config.Healthcheck, "FutureCheck"), (container.Ports["8080/tcp"][0], "FuturePort"),
            (container.Mounts[0], "FutureMount"), (container.NetworkSettings, "FutureNetwork"),
            (endpoint, "FutureEndpoint"), (endpoint.IPAMConfig!, "FutureIPAM")
        })
            Assert.True(value.AdditionalFields[field].GetBoolean());
    }

    [Fact]
    public void Wslc304ContainerInspectAcceptsFieldsAddedIn305AsAbsent()
    {
        var container = WslcJson.ParseContainerInspect(Fixture304);

        Assert.Equal("synthetic-container-304", container.Id);
        Assert.Null(container.HostConfig.RestartPolicy);
        Assert.Null(container.HostConfig.CapAdd);
        Assert.Null(container.HostConfig.CapDrop);
        Assert.Null(container.NetworkSettings.Networks["synthetic-304"].IPAMConfig!.IPv6Address);
    }

    [Fact]
    public async Task RawContainerInspectReturnsValidatedJsonForTheExactTarget()
    {
        var runner = new FakeRunner(new(0, Fixture, ""));

        var json = await new WslcClient(runner).InspectContainerJsonAsync(
            new(4, "Dev & Test"), "synthetic-container", CancellationToken.None);

        Assert.Equal(Fixture, json);
        Assert.Equal(["--session", "Dev & Test", "container", "inspect", "--format", "json", "synthetic-container"],
            runner.Arguments!);
    }

    [Fact]
    public async Task RawContainerInspectRejectsDifferentReturnedTarget()
    {
        var error = await Assert.ThrowsAsync<FormatException>(() =>
            new WslcClient(new FakeRunner(new(0, Fixture, ""))).InspectContainerJsonAsync(
                new(4, "Dev & Test"), "another-container", CancellationToken.None));

        Assert.DoesNotContain("synthetic-container", error.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    [InlineData("[{\"Id\":\"sensitive-payload\"")]
    public async Task InvalidFramingAndMissingTargetsFailWithoutPayloadInErrors(string output)
    {
        var error = await Assert.ThrowsAsync<FormatException>(() =>
            new WslcClient(new FakeRunner(new(0, output, ""))).InspectContainerAsync(new(1, "test"), "fixture", CancellationToken.None));
        Assert.DoesNotContain("sensitive-payload", error.ToString());
    }

    public static IEnumerable<object[]> RequiredFields()
    {
        string[] paths = [
            "Id", "Name", "Created", "Image", "State", "HostConfig", "Config", "Ports", "Mounts", "Labels", "NetworkSettings",
            "State.Status", "State.Running", "State.ExitCode", "State.StartedAt", "State.FinishedAt",
            "State.Health.Status", "State.Health.FailingStreak", "State.Health.Log",
            "State.Health.Log.0.Start", "State.Health.Log.0.End", "State.Health.Log.0.ExitCode", "State.Health.Log.0.Output",
            "HostConfig.NetworkMode", "HostConfig.Memory", "HostConfig.NanoCpus", "HostConfig.Ulimits",
            "HostConfig.Ulimits.0.Name", "HostConfig.Ulimits.0.Soft", "HostConfig.Ulimits.0.Hard",
            "HostConfig.RestartPolicy.Name", "HostConfig.RestartPolicy.MaximumRetryCount",
            "Config.Image", "Config.User", "Config.WorkingDir", "Config.Labels",
            "Ports.8080/tcp.0.HostIp", "Ports.8080/tcp.0.HostPort",
            "Mounts.0.Type", "Mounts.0.Name", "Mounts.0.Source", "Mounts.0.Destination", "Mounts.0.ReadWrite",
            "NetworkSettings.Networks", "NetworkSettings.Networks.synthetic.IPAddress", "NetworkSettings.Networks.synthetic.Gateway",
            "NetworkSettings.Networks.synthetic.MacAddress", "NetworkSettings.Networks.synthetic.IPPrefixLen",
            "NetworkSettings.Networks.synthetic.Aliases", "NetworkSettings.Networks.synthetic.Links", "NetworkSettings.Networks.synthetic.DriverOpts",
            "NetworkSettings.Networks.synthetic.IPAMConfig.IPv4Address",
            "NetworkSettings.Networks.synthetic.IPAMConfig.LinkLocalIPs"
        ];
        return paths.SelectMany(path => requiredFieldChanges.Select(change => new object[] { path, change }));
    }

    [Theory]
    [MemberData(nameof(RequiredFields))]
    public void RequiredFieldsRejectMissingNullAndWrongTypes(string path, string change)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        var segments = path.Split('.');
        var parent = segments[..^1].Aggregate(array[0]!, (node, segment) =>
            node is JsonArray values ? values[int.Parse(segment, System.Globalization.CultureInfo.InvariantCulture)]! : node[segment]!);
        var field = segments[^1];
        if (change == "missing")
            parent.AsObject().Remove(field);
        else
            parent[field] = change == "null" ? null : JsonValue.Create(1.5);
        Assert.Throws<FormatException>(() => WslcJson.ParseContainerInspect(array.ToJsonString()));
    }

    [Theory]
    [InlineData("HostConfig.RestartPolicy")]
    [InlineData("HostConfig.CapAdd")]
    [InlineData("HostConfig.CapDrop")]
    [InlineData("NetworkSettings.Networks.synthetic.IPAMConfig.IPv6Address")]
    public void FieldsAddedInWslc305AreTypedOptional(string path)
    {
        foreach (var omit in new[] { true, false })
        {
            var array = JsonNode.Parse(Fixture)!.AsArray();
            var segments = path.Split('.');
            var parent = segments[..^1].Aggregate(array[0]!, (node, segment) =>
                node is JsonArray values ? values[int.Parse(segment, System.Globalization.CultureInfo.InvariantCulture)]! : node[segment]!);
            if (omit)
                parent.AsObject().Remove(segments[^1]);
            else
                parent[segments[^1]] = null;

            var parsed = WslcJson.ParseContainerInspect(array.ToJsonString());
            object? value = path switch
            {
                "HostConfig.RestartPolicy" => parsed.HostConfig.RestartPolicy,
                "HostConfig.CapAdd" => parsed.HostConfig.CapAdd,
                "HostConfig.CapDrop" => parsed.HostConfig.CapDrop,
                "NetworkSettings.Networks.synthetic.IPAMConfig.IPv6Address" =>
                    parsed.NetworkSettings.Networks["synthetic"].IPAMConfig!.IPv6Address,
                _ => throw new ArgumentOutOfRangeException(nameof(path))
            };
            Assert.Null(value);
        }
    }

    [Theory]
    [InlineData("\"RestartPolicy\": {\"Name\": \"no\", \"MaximumRetryCount\": 0, \"FuturePolicy\": true}")]
    [InlineData("\"CapAdd\": []")]
    [InlineData("\"CapDrop\": []")]
    [InlineData("\"IPv6Address\": \"\"")]
    public void FieldsAddedInWslc305RejectDuplicateProperties(string field)
    {
        Assert.Throws<FormatException>(() =>
            WslcJson.ParseContainerInspect(Fixture.Replace(field, $"{field}, {field}", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("Id", "\" \"")]
    [InlineData("Name", "\" \"")]
    [InlineData("SizeRw", "-1")]
    [InlineData("SizeRootFs", "-1")]
    [InlineData("SizeRootFs", "9223372036854775808")]
    [InlineData("SizeRw", "\"0\"")]
    [InlineData("SizeRootFs", "1.5")]
    [InlineData("Mounts", "[null]")]
    [InlineData("Ports", "{\"port\":null}")]
    [InlineData("Ports", "{\"port\":[null]}")]
    [InlineData("Labels", "{\"key\":null}")]
    [InlineData("State.Health.Log", "[null]")]
    [InlineData("State.Health", "[]")]
    [InlineData("HostConfig.RestartPolicy", "[]")]
    [InlineData("HostConfig.CapAdd", "{}")]
    [InlineData("HostConfig.CapAdd", "[1.5]")]
    [InlineData("HostConfig.CapAdd", "[null]")]
    [InlineData("HostConfig.CapDrop", "{}")]
    [InlineData("HostConfig.CapDrop", "[1.5]")]
    [InlineData("HostConfig.CapDrop", "[null]")]
    [InlineData("HostConfig.Ulimits", "[null]")]
    [InlineData("Config.Env", "[null]")]
    [InlineData("Config.Env", "{}")]
    [InlineData("Config.Cmd", "[null]")]
    [InlineData("Config.Entrypoint", "[null]")]
    [InlineData("Config.StopTimeout", "2147483648")]
    [InlineData("Config.Labels", "{\"key\":null}")]
    [InlineData("Config.Healthcheck.Test", "[null]")]
    [InlineData("Config.Healthcheck", "[]")]
    [InlineData("Config.Healthcheck.Timeout", "\"0\"")]
    [InlineData("NetworkSettings.Networks", "{\"key\":null}")]
    [InlineData("NetworkSettings.Networks.synthetic.Aliases", "[null]")]
    [InlineData("NetworkSettings.Networks.synthetic.Links", "[null]")]
    [InlineData("NetworkSettings.Networks.synthetic.DriverOpts", "{\"key\":null}")]
    [InlineData("NetworkSettings.Networks.synthetic.IPAMConfig.IPv6Address", "1.5")]
    [InlineData("NetworkSettings.Networks.synthetic.IPAMConfig.LinkLocalIPs", "[null]")]
    [InlineData("NetworkSettings.Networks.synthetic.IPAMConfig", "[]")]
    public void InvalidValuesAndCollectionMembersFailClosed(string path, string replacement)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        var segments = path.Split('.');
        var parent = segments[..^1].Aggregate(array[0]!, (node, segment) => node[segment]!);
        parent[segments[^1]] = JsonNode.Parse(replacement);
        Assert.Throws<FormatException>(() => WslcJson.ParseContainerInspect(array.ToJsonString()));
    }

    [Fact]
    public void MultipleResultsAndDuplicateFieldsAreRejected()
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        array.Add(array[0]!.DeepClone());
        Assert.Throws<FormatException>(() => WslcJson.ParseContainerInspect(array.ToJsonString()));
        foreach (var field in new[] { "\"Id\": \"synthetic-container\"", "\"Running\": false", "\"FutureHost\": true", "\"revision\": 2" })
            Assert.Throws<FormatException>(() => WslcJson.ParseContainerInspect(Fixture.Replace(field, $"{field}, {field}", StringComparison.Ordinal)));
    }

    [Fact]
    public void OptionalFieldsMayBeAbsentOrNullAndEmptyCollectionsAreValid()
    {
        foreach (var omit in new[] { true, false })
        {
            var array = JsonNode.Parse(Fixture)!.AsArray();
            foreach (var (parent, fields) in new (JsonObject, string[])[]
            {
                (array[0]!.AsObject(), ["SizeRw", "SizeRootFs"]),
                (array[0]!["State"]!.AsObject(), ["Health"]),
                (array[0]!["Config"]!.AsObject(), ["Env", "Cmd", "Entrypoint", "StopTimeout", "Healthcheck"]),
                (array[0]!["NetworkSettings"]!["Networks"]!["synthetic"]!.AsObject(), ["IPAMConfig"])
            })
                foreach (var field in fields)
                    if (omit) parent.Remove(field); else parent[field] = null;
            array[0]!["Mounts"] = new JsonArray();
            array[0]!["Ports"] = new JsonObject();
            var parsed = WslcJson.ParseContainerInspect(array.ToJsonString());
            Assert.Null(parsed.SizeRw);
            Assert.Null(parsed.SizeRootFs);
            Assert.Null(parsed.State.Health);
            Assert.Null(parsed.Config.Healthcheck);
            Assert.Empty(parsed.Mounts);
            Assert.Empty(parsed.Ports);
        }
    }

    [Theory]
    [InlineData("Test")]
    [InlineData("Interval")]
    [InlineData("Timeout")]
    [InlineData("StartPeriod")]
    [InlineData("Retries")]
    public void HealthcheckOptionalMembersMayBeAbsentOrNull(string field)
    {
        var array = JsonNode.Parse(Fixture)!.AsArray();
        var healthcheck = array[0]!["Config"]!["Healthcheck"]!.AsObject();
        healthcheck.Remove(field);
        Assert.Null(JsonSerializer.SerializeToNode(WslcJson.ParseContainerInspect(array.ToJsonString()).Config.Healthcheck)![field]);
        healthcheck[field] = null;
        Assert.Null(JsonSerializer.SerializeToNode(WslcJson.ParseContainerInspect(array.ToJsonString()).Config.Healthcheck)![field]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("--all")]
    public async Task InvalidTargetNeverInvokesRunner(string? target)
    {
        var runner = new FakeRunner(new(0, Fixture, ""));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            new WslcClient(runner).InspectContainerAsync(new(1, "test"), target!, CancellationToken.None));
        Assert.Null(runner.Arguments);
    }

    [Fact]
    public async Task InvalidSessionAndCancellationPreventInvocation()
    {
        var runner = new FakeRunner(new(0, Fixture, ""));
        var client = new WslcClient(runner);
        foreach (var session in new RuntimeSession[] { new(1, "--default"), new(-1, "test"), new(1, " ") })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => client.InspectContainerAsync(session, "fixture", CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.InspectContainerAsync(new(1, "test"), "fixture", canceled.Token));
        Assert.Null(runner.Arguments);
    }

    [Theory]
    [InlineData(1, "[]")]
    [InlineData(5, null)]
    public async Task NonzeroExitRejectsEvenValidPartialOutputAndRedactsStderr(int exitCode, string? output)
    {
        var error = await Assert.ThrowsAsync<WslcCommandException>(() =>
            new WslcClient(new FakeRunner(new(exitCode, output ?? Fixture, "sensitive-payload")))
                .InspectContainerAsync(new(1, "test"), "fixture", CancellationToken.None));
        Assert.Equal(exitCode, error.ExitCode);
        Assert.DoesNotContain("sensitive-payload", error.ToString());
        Assert.DoesNotContain("synthetic-container", error.ToString());
    }

    private sealed class FakeRunner(CommandResult result) : ICommandRunner
    {
        public string[]? Arguments { get; private set; }
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Arguments = arguments.ToArray();
            return Task.FromResult(result);
        }
    }
}
